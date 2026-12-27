using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pulse.App.Controls;
using Pulse.App.Themes;
using Pulse.Core;
using Pulse.Integrations;

namespace Pulse.App;

public sealed partial class Shell
{
    readonly TextBlock diagnostics=Text("",14,"Muted");
    readonly StackPanel paths=Stack(), gpuAlerts=Stack();
    string deviceList="";
    Action? refreshWidgetSettings;
    void UpdateDiagnostics()
    {
        diagnostics.Text=$"{Current.State}   ·   {Current.Time.LocalDateTime:T}   ·   {Current.Diagnostics}\n"+
            string.Join("\n",Current.Adapters.Select(a=>$"{a.Name}   ·   {a.Source}"))+
            (profile.Recovered?"\nSettings could not be read. Safe defaults restored.":"")+
            (savingFailed?"\nUnable to save settings. Check local profile permissions.":"");
        var keys=string.Join(" ",Current.Adapters.Select(a=>a.Key));
        if(deviceList==keys) return;
        deviceList=keys;
        gpuAlerts.Children.Clear();
        foreach(var adapter in Current.Adapters)
        {
            var id=adapter.StableId??adapter.Key;
            var value=settings.VramAlerts.GetValueOrDefault(id,90);
            var box=Input("VRAM warning percent",value.ToString(),64);
            var toggle=Check(adapter.Name,settings.VramAlerts.ContainsKey(id),on=>
            {
                if(on) settings.VramAlerts[id]=value;else settings.VramAlerts.Remove(id);
                Save();
            });
            box.LostFocus+=(_,_)=>{
                if(int.TryParse(box.Text,out var n) && n is >=5 and <=100)
                { value=n; if(toggle.IsChecked==true) settings.VramAlerts[id]=n;Save(); }
                box.Text=value.ToString();
            };
            gpuAlerts.Children.Add(Row(toggle,box,Text("% VRAM")));
        }
    }
    private sealed class DialogOwner(nint handle) : System.Windows.Forms.IWin32Window
    {
        public nint Handle => handle;
    }

    FrameworkElement Appearance()
    {
        settings.Accent = Palette.Normalize(settings.Accent);
        var choices = Row();
        var current = Text("",14,"Mint",true);
        var effect = Text("",13,"Muted");
        var buttons = new List<(Button Button,string Accent)>();
        void Refresh()
        {
            var theme = Palette.Options.FirstOrDefault(p=>p.Accent==settings.Accent);
            current.Text = $"{theme.Name ?? "Custom"}   {settings.Accent}";
            var contrast = settings.HighContrast || SystemParameters.HighContrast;
            choices.IsEnabled = !contrast;
            effect.Text = contrast ? "High contrast uses solid system colors."
                : !settings.FrostedGlass ? "Solid background"
                : Main.GlassApplied ? "Windows controls the amount of background blur."
                : "Acrylic unavailable. Using solid colors.";
            foreach(var (button,accent) in buttons)
            {
                bool selected=settings.Accent==accent;
                Ui.Color(button,Control.BorderBrushProperty,selected ? "Mint" : "Border");
                Ui.Color(button,Control.BackgroundProperty,selected ? "Selected" : "Raised");
                button.BorderThickness=new Thickness(selected ? 2 : 1);
                System.Windows.Automation.AutomationProperties.SetHelpText(button,selected ? "Selected" : "");
            }
        }
        void Apply(string? hex=null)
        {
            if(hex!=null) settings.Accent=Palette.Normalize(hex);
            Main.ApplyAppearance();
            Refresh();
            Save();
            Notify();
        }
        foreach(var option in Palette.Options)
        {
            var button=Button(option.Name,()=>Apply(option.Accent));
            button.Width=72;
            button.Height=54;
            button.Padding=new Thickness(2);
            var chips=Row();
            chips.HorizontalAlignment=HorizontalAlignment.Center;
            foreach(var tone in new[]{option.Accent,option.Secondary,option.Tertiary})
                chips.Children.Add(new System.Windows.Shapes.Ellipse { Width=13,Height=13,Margin=new Thickness(1.5),
                    Fill=new SolidColorBrush(Palette.Parse(tone)) });
            var caption=Ui.Label(option.Name,12,weight:FontWeights.SemiBold);
            caption.HorizontalAlignment=HorizontalAlignment.Center;
            caption.Margin=new Thickness(0,3,0,0);
            button.Content=Stack(chips,caption);
            Ui.Name(button,option.Name+" palette");
            buttons.Add((button,option.Accent));
            choices.Children.Add(button);
        }
        var custom=Button("Custom color…",()=>
        {
            var color=Palette.Parse(settings.Accent);
            using var dialog=new System.Windows.Forms.ColorDialog { FullOpen=true,AnyColor=true,
                Color=System.Drawing.Color.FromArgb(color.R,color.G,color.B) };
            var owner=new DialogOwner(new System.Windows.Interop.WindowInteropHelper(Main).Handle);
            if(dialog.ShowDialog(owner)==System.Windows.Forms.DialogResult.OK)
                Apply($"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}");
        });
        custom.ToolTip="Choose any accent. Very dark colors are lightened for readability.";
        choices.Children.Add(custom);
        CheckBox Option(string text,bool initial,Action<bool> update)
        {
            var toggle=new CheckBox { Content=text, IsChecked=initial, Margin=new Thickness(5,8,12,8) };
            toggle.Checked+=(_,_)=>{update(true);Apply();};
            toggle.Unchecked+=(_,_)=>{update(false);Apply();};
            return toggle;
        }
        var glass = Option("Frosted glass",settings.FrostedGlass,on=>settings.FrostedGlass=on);
        var contrast = Option("High contrast",settings.HighContrast,on=>settings.HighContrast=on);
        var card=Card(Stack(Row(Text("Appearance",19),current),choices,Row(glass,contrast,effect)));
        card.IsVisibleChanged+=(_,_)=>{if(card.IsVisible) Refresh();};
        return card;
    }
    FrameworkElement MakeSettings()
    {
        var start=Check("Launch at sign-in",desktop.Startup,async enabled=>
        {
            var result=await Task.Run(()=>DesktopPolicy.Startup(desktop,enabled));
            if(!result.Ok) Info(result.Message);
        });
        start.Click+=(_,_)=>Main.Dispatcher.InvokeAsync(async()=>{await Task.Delay(350);start.IsChecked=desktop.Startup;});
        CheckBox? ask=null;
        ask=Check("Confirm every immediate End",settings.ConfirmStop,on=>
        {
            if(!on && !Confirm("Allow one-click End","The red × will immediately stop an eligible single process. Unsaved work can be lost. Enable one-click End?"))
            { ask!.IsChecked=true;return; }
            settings.ConfirmStop=on; Save();
        });
        var opacity=new Slider{Minimum=50,Maximum=100,Value=settings.Opacity*100,Width=156,
            VerticalAlignment=VerticalAlignment.Center,AutoToolTipPlacement=System.Windows.Controls.Primitives.AutoToolTipPlacement.TopLeft};
        Ui.Name(opacity,"Widget opacity");
        opacity.ValueChanged+=(_,_)=>{settings.Opacity=opacity.Value/100;Floating.ApplySettings();Save();};
        var widget=Check("Floating widget",settings.FloatingWidget,ApplyMode);
        // TogglePattern changes IsChecked without raising Click. Handle keyboard, pointer
        // and accessibility changes once, ignoring synchronization from the tray menu.
        void ApplyMode(bool enabled)
        {
            if (enabled != settings.FloatingWidget) SetFloating(enabled);
        }
        widget.Checked+=(_,_)=>ApplyMode(true);
        widget.Unchecked+=(_,_)=>ApplyMode(false);
        var pin=Check("Pin above windows",settings.Pinned,on=> {settings.Pinned=on;Floating.ApplySettings();Save();});
        var expanded=Check("Expanded",settings.Expanded,on=>{settings.Expanded=on;Floating.ApplySettings();Save();});
        var interval=Input("Scan interval in minutes",settings.TempMinutes.ToString(),70);
        var age=Input("Minimum age in hours",settings.AgeHours.ToString(),70);
        void Commit()
        {
            if(int.TryParse(interval.Text,out var minutes) && minutes is >=1 and <=1440 &&
                int.TryParse(age.Text,out var hours) && hours is >=1 and <=8760)
            {
                settings.TempMinutes=minutes;settings.AgeHours=hours;Save();_=ScanTemp();
            }
            else Info("Use 1–1440 whole minutes and 1–8760 whole hours.");
        }
        var examples = new Dictionary<string,string>
        {
            ["Nvidia"]="Choose a shader cache such as DXCache or GLCache.",
            ["Unreal"]="Choose the DerivedDataCache folder used by Unreal Engine.",
            ["Unity"]="Choose a generated cache such as GI Cache or ShaderCache.",
            ["Blender"]="Choose a folder used only for temporary files, such as BlenderTemp. Keep recovery files.",
            ["AI"]="Choose a temporary output folder such as ai-temp or ComfyUI’s temp folder.",
            ["Installer"]="Only older NVIDIA DisplayDriver extraction folders are supported. Keep Windows Installer files."
        };
        var example=Text(examples["Nvidia"],13,"Muted");
        var type=Pick(examples.Keys,"Nvidia","Cache source",name=>example.Text=examples[name]);
        void Cache()
        {
            var source=Enum.Parse<Source>((string)type.SelectedItem);
            if (ChooseFolder("Choose a folder containing only temporary files") is not string path) return;
            if(!Confirm("Include this folder in Temporary files?", $"{path}\n\nPulse will scan this folder for {source} files you can review. Nothing moves until you select files and confirm.\n\nNever add projects, models or personal files. If you remove a cache later, the app may spend hours recreating it.")) return;
            settings.Sources.Add(new(path,source));RootsChanged();
        }
        var model=Pick(["Ollama","Hugging Face","ComfyUI"],"Ollama","Model library",_=>{});
        void Library()
        {
            if(ChooseFolder("Choose a read-only model library") is not string path) return;
            settings.ModelRoots[(string)model.SelectedItem]=path;RootsChanged();
        }
        void Exclude()
        {
            if(ChooseFolder("Exclude from scans and actions") is not string path) return;
            settings.Exclusions.Add(path);RootsChanged();
        }
        RenderRoots();
        var preview = Button("Open widget",() => OpenWidget());
        var floatingOptions = Row(pin,expanded,Text("Opacity"),opacity,Button("Reset widget",ResetWidget));
        var help = Text("",13,"Muted");
        refreshWidgetSettings=() =>
        {
            widget.IsChecked=settings.FloatingWidget;
            floatingOptions.Visibility=settings.FloatingWidget ? Visibility.Visible : Visibility.Collapsed;
            help.Text=settings.FloatingWidget
                ? "Turn off Floating widget to put live readings on the taskbar."
                : "Click the taskbar meters to expand. Right-click for the dashboard or Exit. If space runs out, Pulse minimizes to a taskbar button.";
            pin.IsChecked=settings.Pinned;
            expanded.IsChecked=settings.Expanded;
            opacity.Value=settings.Opacity*100;
        };
        refreshWidgetSettings();
        var page=Stack(
            Sides(Text("Settings",26),Row(Button("Installed apps",InstalledApps),Button("Exit Pulse",Exit))),
            Appearance(),
            Card(Stack(Text("Dashboard & widget",19),
                Row(widget,preview,Check("Extra tray icon",settings.TrayShortcut,on=>{
                    settings.TrayShortcut=on;
                    if(tray!=null)tray.Visible=on;
                    Save();Notify();
                })),help,floatingOptions,
                Row(Check("Keep running on close",settings.CloseToTray,on=>{settings.CloseToTray=on;Save();}),start,ask),
                Text("Launch at sign-in starts the meters quietly. Pulse restores the taskbar after unlock or sleep. A gray lock protects system and graphics components from being closed.",13,"Muted"),
                Row(Text("Refresh readings"),Pick(["500 ms","1000 ms","2000 ms","5000 ms"],settings.IntervalMs+" ms","Sample interval",s=>
                {settings.IntervalMs=int.Parse(s.Split(' ')[0]);Save();sampler?.Refresh(true);}),
                    Text("Memory in GiB   ·   Storage in decimal GB",13,"Muted")))),
            Card(Stack(Text("Warnings",19),gpuAlerts,Row(Button("Temporary files & threshold",ShowTemp),
                Text("Scan every"),interval,Text("min"),Text("Minimum age"),age,Text("h"),Button("Apply",Commit)))),
            MakeBinSettings(),
            Card(Stack(Text("Extra cleanup folders (optional)",19),
                Text("Pulse already checks app and Windows temporary files. Leave this empty unless you want to review another app’s temporary files.",13,"Muted"),
                Row(type,Button("Add folder for review",Cache)),example,
                Text("A cache saves work so an app can reuse it. Removing it can slow the app while it rebuilds, sometimes for hours. Pulse only scans here. You choose and confirm any cleanup in Temporary files.",13,"Muted"))),
            Card(Stack(Text("AI model libraries",19),
                Text("Show downloaded models in AI models. Pulse reads this folder and keeps it out of cleanup.",13,"Muted"),
                Row(model,Button("Set model library",Library)))),
            Card(Stack(Sides(Text("Monitored and excluded folders",19),Button("Exclude folder",Exclude)),
                Text("Exclude a folder to skip it in storage and cleanup scans. Removing a folder from this list only changes the setting.",13,"Muted"),paths)),
            Card(Stack(Text("Provider diagnostics",19),diagnostics)));
        page.IsVisibleChanged+=(_,_)=>{
            if(!page.IsVisible) return;
            refreshWidgetSettings();
        };
        return Scroll(page);
    }
    void RootsChanged()
    {
        Save(); RenderRoots(); catalog=[]; ShowModels(); _=ScanTemp();
    }
    void RenderRoots()
    {
        paths.Children.Clear();
        void Add(string caption,string path, Action? remove)
        {
            var title=Text(caption+"   ·   "+path,13,"Muted");
            paths.Children.Add(remove==null?title:Sides(title,Button("Remove",()=>{remove();RootsChanged();})));
        }
        foreach(var root in TempRoots()) Add(root.Source switch
        {
            Source.UserTemp=>"App temporary files", Source.WindowsTemp=>"Windows temporary files",
            _=>$"{root.Source} · Cleanup review"
        },root.Path,settings.Sources.Contains(root)?()=>settings.Sources.Remove(root):null);
        foreach(var pair in settings.ModelRoots) Add(pair.Key+" · Read-only library",pair.Value,()=>settings.ModelRoots.Remove(pair.Key));
        foreach(var exclusion in settings.Exclusions) Add("Excluded",exclusion,()=>settings.Exclusions.Remove(exclusion));
    }
    void InstalledApps()
    {
        var w=Dialog("Installed apps",850,620);
        var search=Input("Search installed apps","",250);
        var list=new ListBox();
        void FilterApps()=>list.ItemsSource=installed.Where(a=>a.Name.Contains(search.Text,StringComparison.OrdinalIgnoreCase))
            .Select(a=>$"{a.Name}   ·   {a.Publisher??"Unknown publisher"}   ·   {Units.Size(a.Estimate)} estimated\n{a.Location??"Location unavailable"}").ToArray();
        search.TextChanged+=(_,_)=>FilterApps();FilterApps();
        w.Content=Card(Frame(Row(Text("Installed apps",22),Text("Search"),search),list,
            Row(Button("Open Windows Installed apps",()=>{ var o=DesktopPolicy.Apps(desktop);if(!o.Ok)Info(o.Message); }),Button("Close",w.Close))));
        w.ShowDialog();
    }
}
