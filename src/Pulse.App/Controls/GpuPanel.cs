using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Pulse.Core;
using Pulse.Integrations;
using Microsoft.Win32;
using Target=Pulse.Core.Target;

namespace Pulse.App.Controls;

internal sealed class GpuPanel : StackPanel
{
    private readonly string path=Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA") ??
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Pulse","gpu-routing-v2.json");
    private static GpuPanel? current;
    private GpuRules rules=new();
    private readonly Func<(Snapshot,bool)> latest;
    private Snapshot frame=Snapshot.Empty;
    private bool stale=true;
    private bool locked;
    private readonly Button ai, other, apps;
    private readonly TextBlock state=Ui.Label("",12,"Muted");
    private GpuRules? undo;
    private string? draft;
    private readonly Button back;
    private (int Pid,long Created,Target App,string[] Allowed,DateTimeOffset Start)? watch;
    private int outside;
    private DateTimeOffset seen;

    public GpuPanel(Func<(Snapshot,bool)> latest)
    {
        this.latest=latest;
        current=this;
        var strip=new WrapPanel{VerticalAlignment=VerticalAlignment.Center};
        Children.Add(strip);
        var intro=new StackPanel{Width=176,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,3,14,3)};
        intro.Children.Add(Ui.Label("Global defaults",20,weight:FontWeights.Bold));
        intro.Children.Add(Ui.Label("Changes save automatically",12,"Muted"));
        strip.Children.Add(intro);
        Button Choice(string caption,string accent,Action action)
        {
            var group=new StackPanel{Width=213,Margin=new Thickness(0,2,18,3)};
            var label=Ui.Label("●  "+caption,13,accent,FontWeights.SemiBold);
            label.Margin=new Thickness(0,0,0,4);
            group.Children.Add(label);
            var field=Ui.Button("",action);
            field.Template=(ControlTemplate)FindResourceFromApp("GpuSelect");
            Ui.Name(field,caption);
            group.Children.Add(field);
            strip.Children.Add(group);
            return field;
        }
        ai=Choice("AI inference","Mint",()=>Pick(null,true,ai!));
        other=Choice("All other apps","Cpu",()=>Pick(null,false,other!));
        var tools=new WrapPanel{Margin=new Thickness(0,22,0,3)};
        strip.Children.Add(tools);
        Button Add(string caption,Action action)
        {
            var b=Ui.Button(caption,action);
            b.FontSize=14;
            b.Margin=new Thickness(0,0,7,0);
            tools.Children.Add(b);
            return b;
        }
        apps=Add("Apps  ▾",()=>ShowApps(apps!));
        var plus=Add("＋  Add app",()=>Choose(null));
        Ui.Color(plus,Control.ForegroundProperty,"Mint");
        Ui.Color(plus,Control.BorderBrushProperty,"Mint");
        back=Add("Undo",()=>{if(undo!=null) Save(_=>rules=undo);});
        back.Visibility=Visibility.Collapsed;
        state.Margin=new Thickness(0,5,0,0);
        state.Visibility=Visibility.Collapsed;

        state.TextWrapping=TextWrapping.Wrap;
        Children.Add(state);
        state.Text="Preferences apply on next supported launch. Use Apps to launch CUDA backends or set graphics preferences.";
        try
        {
            if(File.Exists(path)) rules=JsonSerializer.Deserialize<GpuRules>(File.ReadAllText(path)) ?? throw new InvalidDataException();
            if(rules.Version!=2 || rules.Ai?.Keys==null || rules.Graphics?.Keys==null || rules.Apps==null ||
               rules.Overrides==null || rules.Apps.Values.Any(t=>t?.File==null) ||
               rules.Overrides.Values.Any(r=>r?.Keys==null)) throw new InvalidDataException();
        }
        catch(Exception ex){rules=new(); locked=true;state.Visibility=Visibility.Visible; IsEnabled=false; state.Text="Cannot read GPU rules. File preserved. "+ex.Message;}
    }
    private static void Warn(string s)=>MessageBox.Show(s,"Pulse GPU preferences",MessageBoxButton.OK,MessageBoxImage.Information);
    private void Save(Action<GpuRules> edit)
    {
        if(locked)return;
        var before=JsonSerializer.Deserialize<GpuRules>(JsonSerializer.Serialize(rules))!;
        try
        {
            edit(rules);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp=path+"."+Guid.NewGuid()+".tmp";
            File.WriteAllText(tmp,JsonSerializer.Serialize(rules));
            File.Move(tmp,path,true);
            undo=before;
            watch=null;
            state.Visibility=Visibility.Visible;
            state.Text="◷ Saved for next launch. Use Apps for managed launches. Running workloads are unchanged.";
            Labels();
        }
        catch(Exception ex){rules=before; Warn(ex.Message);}
    }
    private string Names(Route r,bool aiMode,bool full=false)
    {
        if(r.Mode=="default")return aiMode?"App default":"System default";
        if(r.Mode=="all")return "All supported GPUs";
        var names=r.Keys.Select(key=>frame.Adapters.Count(x=>x.StableId==key)==1 ?
            DeviceText.Short(frame.Adapters.First(x=>x.StableId==key).Name) : "Unavailable "+key).ToArray();
        return !full && names.Length>1 && !names.Any(x=>x.StartsWith("Unavailable")) ? $"{names.Length} GPUs selected" : string.Join(", ",names);
    }
    private void Labels()
    {
        ai.Content=draft??Names(rules.Ai,true);
        ai.ToolTip=Names(rules.Ai,true,true)+" · CUDA visibility does not pool memory or guarantee simultaneous use.";
        other.Content=Names(rules.Graphics,false);
        other.ToolTip="Manual preference for graphics apps. Does not change monitor wiring.";
        back.Visibility=undo==null?Visibility.Collapsed:Visibility.Visible;
    }
    public void Update(Snapshot sample,bool expired)
    {
        frame=sample; stale=expired; Labels();
        if(watch is not {} w)return;
        if(expired || sample.Time<=w.Start){state.Text="◷ Waiting for a fresh sample";return;}
        if(sample.Time==seen)return;
        seen=sample.Time;
        var row=sample.Processes.FirstOrDefault(p=>p.Id.Pid==w.Pid &&
            p.Id.Image.Equals(w.App.File,StringComparison.OrdinalIgnoreCase) && p.Id.CreatedFileTime==w.Created);
        var active=sample.Adapters.Where(d=>Rows.ValidPercent(row?.Gpus.GetValueOrDefault(d.Key)?.Percent)>0).ToArray();
        if(active.Length==0){outside=0;state.Text="◷ Active GPU unknown · waiting for measured engine activity on PID "+w.Pid;return;}
        var names=string.Join(", ",active.Select(d=>DeviceText.Short(d.Name)));
        var comparable=active.All(d=>d.StableId!=null) && w.Allowed.Length>0;
        outside=comparable && active.Any(d=>!w.Allowed.Contains(d.StableId)) ? outside+1 : 0;
        state.Text="Active GPU · "+names+(outside>=3?" · Activity outside preference. Check backend settings.":
            comparable && outside==0?" · Process activity matches preference":" · Model placement unverified");
    }
    private static object FindResourceFromApp(string key)=>Application.Current.FindResource(key);
    internal static ContextMenu Menu(UIElement? anchor=null)
    {
        var m=new ContextMenu{Template=(ControlTemplate)FindResourceFromApp("GpuMenu"),FontSize=14,
            PlacementTarget=anchor,MaxHeight=430,MaxWidth=460};
        if(anchor is Button b)
        {
            m.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
            m.VerticalOffset=4;
            m.MinWidth=b.ActualWidth;
            m.Opened+=(_,_)=>b.Tag="open";
            m.Closed+=(_,_)=>b.Tag=null;
        }
        return m;
    }
    internal static MenuItem Option(string label)=>new(){Header=label,FontSize=14,Template=(ControlTemplate)FindResourceFromApp("GpuOption")};
    private static MenuItem Item(ItemsControl parent,string label,Action action)
    {
        var item=Option(label);
        item.Click+=(_,_)=>action();
        parent.Items.Add(item);
        return item;
    }
    private void Pick(Target? target,bool inference,UIElement anchor)
    {
        var menu=Menu(anchor);
        var old=target!=null?rules.Effective(target):inference?rules.Ai:rules.Graphics;
        var selected=new HashSet<string>(old.Keys);
        bool changed=false,cancel=false;
        void Commit(Route? choice)
        {
            cancel=true;
            Save(r=>{
                if(target!=null)
                {
                    r.Apps[target.Id]=target;
                    if(choice==null)r.Overrides.Remove(target.Id);else r.Overrides[target.Id]=choice;
                }
                else if(inference)r.Ai=choice!;else r.Graphics=choice!;
            });
        }
        var inherited=target!=null&&!rules.Overrides.ContainsKey(target.Id);
        var modes=new List<MenuItem>();
        void Mode(string label,Route? value,bool active)
        {
            var entry=Item(menu,label,()=>Commit(value));
            entry.IsCheckable=true;entry.Tag="radio";entry.IsChecked=active;modes.Add(entry);
        }
        if(target!=null)Mode("Use global default",null,inherited);
        Mode(inference?"App default":"System default",Route.Native,!inherited&&old.Mode=="default");
        if(inference)Mode("All supported GPUs",new("all",[]),!inherited&&old.Mode=="all");
        var caption=Option(inference?"Selected GPUs":"Graphics cards");
        caption.IsHitTestVisible=false;caption.Focusable=false;caption.FontWeight=FontWeights.SemiBold;
        caption.Margin=new Thickness(0,4,0,0);
        menu.Items.Add(caption);
        var count=Option("");
        count.IsHitTestVisible=false;count.Focusable=false;count.FontSize=12;
        Ui.Color(count,Control.ForegroundProperty,"Muted");
        void Summary()=>count.Header=selected.Count==0?"Choose one or more GPUs":selected.Count==1?"1 GPU selected":$"{selected.Count} GPUs selected";
        Summary();
        foreach(var d in frame.Adapters)
        {
            var key=d.StableId;
            var ok=!stale && !string.IsNullOrEmpty(key) && frame.Adapters.Count(a=>a.StableId==key)==1 &&
                (!inference || Route.Nvidia(key));
            var label=DeviceText.Short(d.Name);
            if(frame.Adapters.Count(c=>DeviceText.Short(c.Name)==label)>1)label+=" · GPU "+frame.Adapters.IndexOf(d);
            if(!ok)label+=inference&&!Route.Nvidia(key)?"   (no CUDA)":"   (unavailable)";
            var item=Item(menu,label,()=>{if(!inference)Commit(Route.Pick(key!));});
            item.IsEnabled=ok;
            item.ToolTip=ok?d.Name+" · "+key:"Requires a unique stable ID and compatible provider";
            item.IsCheckable=true;item.IsChecked=ok&&selected.Contains(key!);
            if(!inference){item.Tag="radio";continue;}
            item.Margin=new Thickness(10,0,0,0);item.StaysOpenOnClick=true;
            void OnToggle(object sender,RoutedEventArgs args){
                if(!changed)selected.RemoveWhere(k=>frame.Adapters.Count(a=>a.StableId==k)!=1);
                changed=true;foreach(var mode in modes)mode.IsChecked=false;
                if(item.IsChecked)selected.Add(key!);else selected.Remove(key!);Summary();
                if(target==null){draft=selected.Count==0?"Choose GPUs":Names(Route.Pick(selected.ToArray()),true);Labels();}
            }
            item.Checked+=OnToggle; item.Unchecked+=OnToggle;
        }
        if(inference)menu.Items.Add(count);
        menu.PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape){cancel=true;menu.IsOpen=false;e.Handled=true;}
            if(e.Key==Key.Enter && changed){menu.IsOpen=false;e.Handled=true;}
        };
        menu.Closed+=(_,_)=>{
            if(target==null && inference){draft=null;Labels();}
            if(cancel||!changed)return;
            if(selected.Count==0){Warn("Select at least one GPU. Previous selection retained.");return;}
            Commit(Route.Pick(selected.ToArray()));
        };
        menu.IsOpen=true;
    }
    public static string ActiveLabel(ProcessReading p,string key)
    {
        if(current==null||current.stale)return "Unknown";
        var card=current.frame.Adapters.FirstOrDefault(a=>a.Key==key);
        return card==null?"Unknown":DeviceText.Short(card.Name).Length<=16?DeviceText.Short(card.Name):"GPU "+current.frame.Adapters.IndexOf(card);
    }
    public static string Observed(ProcessReading p)
    {
        if(current==null||current.stale)return "Unknown";
        var values=current.frame.Adapters.Where(a=>Rows.ValidPercent(p.Gpus.GetValueOrDefault(a.Key)?.Percent)>0)
            .Select(a=>a.Name).ToArray();
        return values.Length==0?"Unknown":string.Join(", ",values);
    }
    public static void Edit(string file,UIElement anchor)
    {
        if(current==null || current.locked)return;
        (current.frame,current.stale)=current.latest();
        var matches=current.rules.Apps.Values.Where(t=>string.Equals(t.File,file,StringComparison.OrdinalIgnoreCase)).ToArray();
        if(matches.Length==1 && matches[0].Script==null) current.Pick(matches[0],matches[0].Ai,anchor);
        else current.Choose(file);
    }
    private void Choose(string? file)
    {
        if(string.IsNullOrEmpty(file))
        {
            var dlg=new OpenFileDialog{Filter="Application|*.exe"};
            if(dlg.ShowDialog()!=true)return;
            file=dlg.FileName;
        }
        var menu=Menu(apps);
        void Add(string type,string? script=null)=>Pick(new(file,type,script),type!="Graphics",apps);
        var name=Path.GetFileName(file).ToLowerInvariant();
        if(name=="ollama.exe")Item(menu,"Ollama server · serve",()=>Add("Ollama"));
        else if(name is "python.exe" or "pythonw.exe")
            Item(menu,"ComfyUI · select main.py",()=>{
                var dlg=new OpenFileDialog{Filter="ComfyUI|main.py"};
                if(dlg.ShowDialog()==true)Add("ComfyUI",dlg.FileName);
            });
        else
        {
            Item(menu,"Graphics app · manual settings",()=>Add("Graphics"));
            Item(menu,"CUDA app · direct executable",()=>Add("CUDA"));
        }
        menu.IsOpen=true;
    }
    private void ShowApps(Button button)
    {
        var menu=Menu(button);
        Item(menu,"Windows graphics settings",Settings);
        foreach(var t in rules.Apps.Values)
        {
            var rule=rules.Effective(t);
            var entry=Option(Path.GetFileName(t.File)+" · "+t.Backend+" · "+Names(rule,t.Ai)); entry.ToolTip=t.Script??t.File;
            menu.Items.Add(entry);
            Item(entry,"Change preference",()=>Pick(t,t.Ai,button));
            if(t.Ai)Item(entry,"Launch through Pulse…",()=>Launch(t));
            else Item(entry,"Set manually in Windows…",()=>{
                Warn("Choose "+t.File+" in Graphics settings. Preference: "+Names(rule,false)+". For Blender Cycles use Preferences > System. Check the renderer in Unity or Unreal separately. Restart manually after saving work.");
                Settings();
            });
            Item(entry,"Forget app",()=>Save(r=>{r.Apps.Remove(t.Id);r.Overrides.Remove(t.Id);}));
        }
        menu.IsOpen=true;
    }
    private static void Settings()
    {
        try{Process.Start(new ProcessStartInfo("ms-settings:display-advancedgraphics"){UseShellExecute=true});}
        catch(Exception ex){Warn(ex.Message);}
    }
    private void Launch(Target t)
    {
        try
        {
            (frame,stale)=latest();
            if(stale)throw new InvalidOperationException("Wait for fresh GPU readings.");
            var rule=rules.Effective(t);
            var allowed=rule.Resolve(frame.Adapters,true);
            if(MessageBox.Show($"Start {t.File}\n{t.Script}\n{Names(rule,true,true)}\nOnly launch trusted files. External launches bypass Pulse. No existing job will be restarted.",
                "Launch backend",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            var pid=GpuLaunch.Start(t,rule,frame.Adapters);
            using var child=Process.GetProcessById(pid);
            state.Visibility=Visibility.Visible;
            watch=(pid,child.StartTime.ToUniversalTime().ToFileTimeUtc(),t,allowed,DateTimeOffset.UtcNow);
            outside=0;
            state.Text="◷ Waiting for activity · "+Names(rule,true);
        }
        catch(Exception ex){Warn(ex.Message);}
    }
}
