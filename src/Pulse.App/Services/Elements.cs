using Pulse.App.Controls;
using Pulse.Core;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Pulse.App;

static class Icons
{
    public static readonly System.Drawing.Icon Tray = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application;
}
public sealed partial class Shell
{
    static TextBlock Text(string value="", double size=14, string color="Text", bool bold=false)
    {
        var t=Ui.Label(value,size,color,bold || size>=18 ? FontWeights.SemiBold : FontWeights.Normal);
        t.TextWrapping=TextWrapping.Wrap;
        t.Margin=new Thickness(4,5,6,5);
        return t;
    }
    static Button Button(string text, Action click, string? style=null)
    {
        var b=Ui.Button(text,click,style);
        b.Margin=new Thickness(4);
        return b;
    }
    static CheckBox Check(string label, bool value, Action<bool> change)
    {
        var c=new CheckBox { Content=label, IsChecked=value, Margin=new Thickness(5,8,12,8), VerticalAlignment=VerticalAlignment.Center };
        c.Click += (_,_) => change(c.IsChecked==true);
        return c;
    }
    static ComboBox Pick(IEnumerable<string> values,string selected,string label,Action<string> change)
    {
        var c=new ComboBox { ItemsSource=values.ToArray(), SelectedItem=selected, Margin=new Thickness(4), MinWidth=90, MaxWidth=260 };
        Ui.Name(c,label);
        c.SelectionChanged+=(_,_)=>{ if(c.SelectedItem is string s) change(s); };
        return c;
    }
    static TextBox Input(string label, string value, double width)
    {
        var b=new TextBox { Width=width, Margin=new Thickness(4), Text=value, VerticalContentAlignment=VerticalAlignment.Center };
        Ui.Name(b,label);
        return b;
    }
    static T Container<T>(T panel, params UIElement[] elements) where T:Panel
    {
        foreach(var element in elements) panel.Children.Add(element);
        return panel;
    }
    static WrapPanel Row(params UIElement[] items) => Container(new WrapPanel(),items);
    static StackPanel Stack(params UIElement[] items) => Container(new StackPanel(),items);
    static DockPanel Sides(UIElement left, UIElement right)
    {
        DockPanel.SetDock(right,Dock.Right);
        return Container(new DockPanel(),right,left);
    }
    static DockPanel Frame(UIElement header,UIElement content,UIElement footer)
    {
        DockPanel.SetDock(header,Dock.Top); DockPanel.SetDock(footer,Dock.Bottom);
        return Container(new DockPanel(),header,footer,content);
    }
    static Border Card(UIElement child)
    {
        var card=Ui.Card(child,new Thickness(13));
        card.Margin=new Thickness(1,4,1,5);
        return card;
    }
    static ScrollViewer Scroll(UIElement child) => new() { Content=child,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };
    static void Enabled(Control control,bool on,string reason)
    {
        control.IsEnabled=on;
        ToolTipService.SetShowOnDisabled(control,true);
        control.ToolTip=on ? AutomationProperties.GetName(control) : reason;
    }
    string? ChooseFolder(string title)
    {
        var picker = new OpenFolderDialog {Title=title,Multiselect=false};
        if (picker.ShowDialog(Main)!=true) return null;
        if(Profile.Local(picker.FolderName)) return picker.FolderName;
        Info("Choose a folder on a fixed local drive."); return null;
    }
    void Info(string message) => MessageBox.Show(Main,message,"Pulse",MessageBoxButton.OK,MessageBoxImage.Information);
    bool Confirm(string title,string question) => MessageBox.Show(Main,question,title,MessageBoxButton.YesNo,MessageBoxImage.Warning,
        MessageBoxResult.No)==MessageBoxResult.Yes;
    Window Dialog(string title,int width=660,int height=490)
    {
        var area=SystemParameters.WorkArea;
        var w=new Window { Title=title, Owner=Main, WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=Math.Min(width,area.Width-12), Height=Math.Min(height,area.Height-12),
            MinWidth=Math.Min(420,area.Width), MinHeight=Math.Min(300,area.Height),
            FontFamily=Ui.Font,FontSize=14 };
        Ui.Color(w,Window.BackgroundProperty,"Background");
        Ui.Color(w,Window.ForegroundProperty,"Text");
        w.PreviewKeyDown+=(_,e)=>{ if(e.Key==System.Windows.Input.Key.Escape) w.Close(); };
        return w;
    }
    public async void OpenLocation(string path)
    {
        var status=await Task.Run(()=>desktop.Folder(path));
        if(!status.Ok) Info(status.Message);
    }
    bool stopping;
    public async void Stop(IReadOnlyList<ProcessReading> members,bool graceful)
    {
        if (stopping || members.Count==0) return;
        stopping=true;
        try
        {
            var selected=new List<ProcessReading>();
            if (members.Count>1)
            {
                var dialog=Dialog(graceful?"Close selected apps":"End selected processes");
                var list=Stack();
                var submit=Button(graceful?"Request close":"End selected now",()=>dialog.DialogResult=true,"DangerButton");
                submit.IsEnabled=false;
                foreach(var p in members)
                {
                    var c=Check($"{p.Name}  ·  PID {p.Id.Pid}  ·  {p.DeniedReason ?? p.Id.Image}",false,on=>
                    {
                        if(on) selected.Add(p); else selected.Remove(p);
                        submit.IsEnabled=selected.Count!=0;
                    });
                    c.IsEnabled=p.DeniedReason==null;
                    list.Children.Add(c);
                }
                dialog.Content=Card(Frame(Text("Choose individual processes. Unsaved work may be lost.",17),Scroll(list),
                    Row(Button("Cancel",dialog.Close),submit)));
                if(dialog.ShowDialog()!=true) return;
            }
            else
            {
                var p=members[0];
                if(p.DeniedReason!=null) { Info(p.DeniedReason); return; }
                if (!graceful && settings.ConfirmStop && !Confirm("End now", $"End {p.Name} (PID {p.Id.Pid}) now? Unsaved work will be lost.")) return;
                selected.Add(p);
            }
            List<string> messages=[];
            foreach(var p in selected)
            {
                var latest=Current.Processes.FirstOrDefault(x=>x.Id==p.Id);
                if (Ui.IsStale(Current,settings.IntervalMs) || latest?.DeniedReason!=null || p.DeniedReason!=null)
                {
                    messages.Add($"PID {p.Id.Pid}  ·  {latest?.DeniedReason ?? p.DeniedReason ?? "Waiting for a fresh sample."}");
                    continue;
                }
                var result=await processes.StopAsync(p.Id,graceful,lifetime.Token);
                if (!result.Ok || selected.Count>1) messages.Add($"PID {p.Id.Pid}  ·  {result.Message}");
            }
            sampler?.Refresh();
            if(messages.Count>0) Info(string.Join("\n",messages));
        }
        catch(OperationCanceledException) { }
        finally { stopping=false; }
    }
    bool sizing;
    public async void RefreshSizes()
    {
        if(sizing) return;
        sizing=true;
        var images=Current.Processes.Select(p=>p.Id.Image).Where(Profile.Local).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        try
        {
            installed=await Task.Run(()=>
            {
                var inventory=Integrations.Inventory.Read();
                var when=DateTimeOffset.Now;
                foreach(var image in images)
                {
                    if (lifetime.IsCancellationRequested) break;
                    var attributed=Integrations.Inventory.Lookup(image,inventory,when);
                    if(attributed==null)
                    try
                    {
                        var file=new FileInfo(image);
                        if(new DriveInfo(image).DriveType==DriveType.Fixed && (file.Attributes & (FileAttributes.Offline|FileAttributes.ReparsePoint))==0)
                            attributed=new(file.Length,image,"Executable only · other components unknown",when);
                    }
                    catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException) { }
                    if(attributed!=null) footprints[image]=attributed;
                }
                foreach(var k in footprints.Keys.Except(images,StringComparer.OrdinalIgnoreCase)) footprints.TryRemove(k,out _);
                return inventory;
            });
            if(images.Length>0) lastSizes=DateTimeOffset.Now;
        }
        finally { sizing=false; }
    }
}
