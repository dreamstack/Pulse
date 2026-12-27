using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Diagnostics;
using System.Collections.Immutable;
using Pulse.Core;
using Pulse.App;
using Pulse.App.Views;
using Pulse.App.ViewModels;
using Pulse.App.Controls;
using Microsoft.Win32;
using static Checks;
namespace Pulse.Ui.Tests;

public static partial class UiChecks
{
    static string Root=>Environment.GetEnvironmentVariable("PULSE_TEST_OUTPUT") ?? Directory.CreateTempSubdirectory("PulseCapture-").FullName;
    static readonly string Output=Root;
    static Shell shell=null!;
    static readonly Doubles fake=new();
    static Profile profile=null!;
    static Window Main=>shell.Main;
    static Window Widget=>shell.Floating;
    static Task Idle()=>Application.Current.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle).Task;
    static IEnumerable<T> All<T>(DependencyObject parent) where T:DependencyObject
    {
        if(parent is T t) yield return t;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
            foreach(var c in All<T>(VisualTreeHelper.GetChild(parent,i))) yield return c;
    }
    static T Find<T>(DependencyObject root,string name) where T:FrameworkElement
        =>All<T>(root).FirstOrDefault(c=>c.IsVisible && (AutomationProperties.GetAutomationId(c)==name ||
            AutomationProperties.GetName(c).StartsWith(name,StringComparison.OrdinalIgnoreCase) ||
            c is ContentControl b && b.Content is string content && content.StartsWith(name,StringComparison.OrdinalIgnoreCase))) ?? throw new InvalidOperationException("Missing control "+name);
    static void Click(DependencyObject source,string label)
    {
        var b=Find<Button>(source,label);
        That(b.IsEnabled,"Unavailable control "+label);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,b));
    }
    static void Toggle(CheckBox c)
    {
        That(c.IsEnabled); c.IsChecked=c.IsChecked!=true;
        c.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,c));
    }
    static async Task Capture(Window window,string name,bool scales=false)
    {
        await Idle();
        window.UpdateLayout();
        var content=(FrameworkElement)window.Content;
        Directory.CreateDirectory(Path.Combine(Output,"screenshots"));
        foreach(var scale in scales?new[]{1d,1.5,2}:new[]{1d})
        {
            double density=scale*(window==Main ? VisualTreeHelper.GetDpi(window).DpiScaleX : 1d);
            var bmp=new RenderTargetBitmap((int)Math.Round(window.ActualWidth*density),(int)Math.Round(window.ActualHeight*density),96*density,96*density,PixelFormats.Pbgra32);
            var host=new DrawingVisual();
            using(var dc=host.RenderOpen())
            {
                var r=new Rect(window.RenderSize);
                dc.DrawRectangle(window.Background,null,r);
                dc.DrawRectangle(new VisualBrush(window){Stretch=Stretch.Fill,ViewboxUnits=BrushMappingMode.Absolute,Viewbox=r},null,r);
            }
            bmp.Render(host);
            var enc=new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var file=File.Create(Path.Combine(Output,"screenshots",$"{name}-{scale*100:0}.png"));enc.Save(file);
            That(file.Length>2000);
        }
    }
    static Snapshot Body()=>Fixtures.Dashboard() with{Time=DateTimeOffset.Now};
    static void Fill()
    {
        var data=Body();
        var rng=new Random(123);
        var history=TrendHistory.For(shell);
        for(int i=0;i<305;i++)
        {
            var ratio=0.52+0.48*i/305+Math.Sin(i/20d)*0.05+rng.NextDouble()*.02;
            history.Record(data with {Time=data.Time.AddSeconds(i-305), Cpu=15+Math.Sin(i/7d)*4+rng.NextDouble()*3,
                RamUsed=(long)(ratio*data.RamUsed!.Value), Adapters=[..data.Adapters.Select(a=>a with {Used=(long)(ratio*a.Used!.Value)})]},1000);
        }
        shell.Accept(data);
        var series=history.Read(ChartSource.Cpu,null,TimeSpan.FromMinutes(5));
        That(series.Points.Count<=301);
        shell.ApplyModels(new([new("studio-llm.gguf","Ollama",true,null,38L<<30,null,DateTimeOffset.Now)],new(State.Success,"Running locally")));
    }
    public static async Task Test_U01_Overview()
    {
        profile=new Profile(Path.Combine(Output,"synthetic"));
        var settings=new Settings{Left=50000,Top=-20000,FloatingWidget=true};
        shell=new Shell(settings,profile,fake,fake,fake,fake,fake,()=>[new(@"D:\","Studio",2000*Units.GB,600*Units.GB)],fake,chat);
        shell.CreateWindows();
        shell.SetVolumes([new(@"D:\","Studio",2000*Units.GB,600*Units.GB)]);
        var storage=Fixtures.Storage();
        var extra=Fixture("storage").GetProperty("groups").EnumerateArray().Select(g=>
            Fixtures.File(g.S("name"),g.N("allocatedBytes")-storage.Files.Where(f=>f.Category==g.S("name")).Sum(f=>f.Length),g.S("name")));
        shell.ApplyScan(storage with {Files=[..storage.Files,..extra]});Fill();
        await Task.Delay(250);
        CheckSize(1280,720);
        await Capture(Main,"01-overview",true);
        That(shell.TempWarning==null);
        var search=Find<TextBox>(Main,"Search applications");search.Focus();search.Text="Chrome";
        await Task.Delay(220);
        shell.Accept(Body());await Idle();
        That(search.IsKeyboardFocused);
        var list=Find<ListBox>(Main,"Running applications");
        Equal(1,list.Items.Count);
        Click(Main,"Sort by On disk");Click(Main,"Reset application");await Idle();
        Equal(5,list.Items.Count);
        That(Find<Button>(Main,"End Ollama now").IsEnabled);
        var data=Body();
        shell.Settings.ConfirmStop=false;
        var end=Find<Button>(Main,"End Ollama now");
        end.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left)
            { RoutedEvent=UIElement.PreviewMouseLeftButtonDownEvent,Source=end });
        var swapped=data.Processes[0] with {Id=data.Processes[0].Id with {CreatedFileTime=567}};
        shell.Accept(data with {Processes=[swapped,..data.Processes.Skip(1)]});
        end.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,end));await Idle();
        Equal(data.Processes[0].Id,fake.Captured);shell.Settings.ConfirmStop=true;
        var member=data.Processes[0] with {Id=data.Processes[0].Id with {Pid=691}};
        shell.Accept(data with {Processes=[..data.Processes,member]});await Idle();
        Click(Main,"Expand Ollama");await Idle();Equal(7,list.Items.Count);
        search.Focus();That(search.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
        shell.Accept(Body());await Idle();
    }
    public static async Task Test_U02_Widget()
    {
        That(Widget.Topmost && Widget.Left<50000 && Widget.Top>-20000);
        await Capture(Widget,"widget-compact");
        var original=Widget;
        Click(Widget,"ExpandWidget");await Idle();
        That(Widget.Height>=288 && shell.Settings.Expanded);
        await Capture(Widget,"widget-expanded");
        Click(Widget,"Unpin widget");That(!Widget.Topmost);
        Widget.Left+=5;Widget.Top+=8;Widget.Width+=20;
        shell.Settings.Opacity=.7;shell.Floating.ApplySettings();await Task.Delay(375);shell.Save();
        await Task.Delay(150);
        var saved=profile.Load();
        That(saved.Expanded && !saved.Pinned && saved.Opacity==.7 && saved.WideWidth>350);
        Equal(.7,Widget.Opacity);

        Click(Widget,"Pin widget");Click(Widget,"CollapseWidget");await Idle();
        That(ReferenceEquals(original,Widget) && Widget.Height<=104 && Widget.Topmost);
        shell.Settings.Opacity=1;shell.Floating.ApplySettings();shell.Floating.ResetPosition();
    }
    public static async Task Test_U04_Temp()
    {
        shell.Accept(Body());
        shell.ApplyTemp(fake.Temp);
        await Capture(Main,"04-temp-alert",true);
        await Capture(Widget,"widget-compact-alert");
        Click(Widget,"CompactTempAlert");await Idle();That(shell.TempPanel.IsVisible);
        shell.Main.SetTempOpen(false);
        Click(Widget,"ExpandWidget");await Idle();
        await Capture(Widget,"widget-expanded-alert");
        Click(Widget,"ExpandedTempAlert");await Idle();That(shell.TempPanel.IsVisible);
        shell.Main.SetTempOpen(false);
        Click(Main,"TempAlert");await Idle();
        var review=Find<Button>(Main,"Review & delete");
        That(!review.IsEnabled);
        Click(Main,"+");Equal(11,shell.Settings.TempGB);
        Click(Main,"−");Equal(10,shell.Settings.TempGB);
        await Idle();
        var app=Find<CheckBox>(Main,"App temp files");
        var win=Find<CheckBox>(Main,"Windows temp files");
        That(!Find<CheckBox>(Main,"Files in use").IsEnabled);
        Toggle(app);Toggle(win);Toggle(app);Toggle(win);That(!review.IsEnabled);
        Toggle(app);Toggle(win);That(review.IsEnabled);
        await Capture(Main,"05-temp-review",true);
        void Decide(bool yes)
        {
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(100)};
            int ticks=0;
            timer.Tick+=(_,_)=>{
                foreach(var dialog in Application.Current.Windows.Cast<Window>().ToArray())
                {
                    if(dialog.Title=="Review files"){ Click(dialog,yes?"Move to Recycle Bin":"Cancel"); if(!yes)timer.Stop(); }
                    if(dialog.Title=="File operation results"){ timer.Stop();Click(dialog,"Done"); }
                }
                if(++ticks>50) {timer.Stop();foreach(var d in Main.OwnedWindows.Cast<Window>().ToList())d.Close();}
            };
            timer.Start();
            Click(Main,"Review & delete");
        }
        Decide(false);Equal(0,fake.Recycles);
        Decide(true);await Task.Delay(250);Equal(1,fake.Recycles);That(shell.TempWarning==null);
        shell.Main.SetTempOpen(false);
    }
    public static async Task Test_U05_StorageAndDevices()
    {
        shell.Accept(Body());Click(Main,"GPUTab");await Idle();
        Click(Main,"Adapter_adapter-B"); Equal("adapter-B",shell.DeviceKey);
        Click(Main,"Adapter_adapter-A"); Equal("adapter-A",shell.DeviceKey);
        await Capture(Main,"02-gpu",true);
        shell.ApplyScan(Fixtures.Storage());
        Click(Main,"StorageTab");await Idle();
        var list=Find<ListBox>(Main,"Storage results");
        Equal(5,list.Items.Count);
        Click(shell.StoragePage,"Projects");await Idle();Equal(2,list.Items.Count);
        That(Find<Button>(Main,"Review files in this view").IsEnabled);
        Click(shell.StoragePage,"All files");await Idle();
        var search=Find<TextBox>(Main,"Search files");search.Text="gguf";await Task.Delay(300);Equal(1,list.Items.Count);
        search.Text="";await Task.Delay(300);list.SelectedIndex=3;
        await Capture(Main,"03-storage",true);
        var chosen=list.SelectedItem;
        Click(shell.StoragePage,"Name");await Idle();Equal(chosen,list.SelectedItem);
        search.Text="gguf";await Task.Delay(300);Equal(0,list.SelectedItems.Count);search.Text="";await Task.Delay(250);
        Click(Main,"AImodelsTab");await Idle();
        shell.ApplyModels(new([],new(State.Unknown,"Local provider unavailable")));
        That(!Find<Button>(Main,"Unload model").IsEnabled);
        await Capture(Main,"models");
        Click(Main,"SettingsTab");await Capture(Main,"settings");
        That(Desktop.OwnsEntry($"\"{Environment.ProcessPath}\" --startup"));
        That(Desktop.OwnsEntry($"\"{Environment.ProcessPath}\""));
        That(!Desktop.OwnsEntry("\"D:\\Different\\Pulse.exe\" --startup"));
        That(!Desktop.OwnsEntry($"\"{Environment.ProcessPath}\" --other"));
        var add=Find<Button>(Main,"Add folder for review");
        add.BringIntoView();
        await Idle();
        var source=Find<ComboBox>(Main,"Cache source");
        source.SelectedItem="Blender";
        That(All<TextBlock>(Main).Any(t=>t.Text.Contains("BlenderTemp")));
        That(All<TextBlock>(Main).Any(t=>t.Text.Contains("choose and confirm any cleanup")));
        That(Find<Button>(Main,"Set model library")!=null);
        await Capture(Main,"folder-help");
    }
    public static async Task Test_U06_LayoutAndHistory()
    {
        await ResizeAndCheck(854,480);
        shell.Main.Navigate("Overview");shell.Accept(Body());
        await Capture(Main,"narrow-overview");
        var list=Find<ListBox>(Main,"Running applications");
        That(list.ActualHeight>=100,"At least two complete process rows must fit.");
        shell.ShowTemp();await Capture(Main,"narrow-temp");
        var panel=All<Border>(Main).Single(b=>ReferenceEquals(b.Child,shell.TempPanel));
        That(panel.Background is SolidColorBrush {Color.A:255} && panel.Opacity==1,"Review needs an opaque surface.");
        var review=Find<Button>(Main,"Review & delete");
        That(review.TranslatePoint(new(0,review.ActualHeight),Main).Y<=Main.ActualHeight);
        shell.Main.SetTempOpen(false);
        await ResizeAndCheck(1366,728);
        shell.Main.Navigate("Storage");await Capture(Main,"1366-storage");
        var history=TrendHistory.For(shell);var data=Body();
        history.Record(data,1000);history.Record(data with{Time=data.Time.AddSeconds(7)},1000);
        That(history.Read(ChartSource.Cpu,null,TimeSpan.FromMinutes(5)).Points.Any(p=>p.Value==null));
        Console.WriteLine($"U06 Desktop DPI {VisualTreeHelper.GetDpi(Main).PixelsPerInchX}. Render scales 100/150/200%, launch 1280×720, limits 854×480 to 1280×1280 within each work area.");
    }
    public static async Task Test_U07_TaskbarWidget()
    {
        shell.Main.Navigate("Settings");
        await Idle();
        var toggle=Find<CheckBox>(Main,"Floating widget");
        Toggle(toggle);
        That(!Widget.IsVisible && !shell.Settings.FloatingWidget);
        var initial=(shell.Settings.Left,shell.Settings.Top,shell.Settings.WideWidth);
        Fill();
        var meter=TrayMeter.Describe(shell);
        That(meter.Level==16 && !meter.Warning && meter.Text.Contains("64 / 96 GiB"));
        var bounds=Pulse.App.Controls.WindowPlacement.FlyoutBounds(new(-1920,0,1920,1040),-16,368,514,10);
        Equal(-10,bounds.Right);
        Equal(1030,bounds.Bottom);
        Click(Main,"Open widget");
        await Task.Delay(400);
        That(Widget.IsVisible && Widget.Topmost && !Widget.ShowInTaskbar && Widget.ResizeMode==ResizeMode.NoResize);
        await Capture(Widget,"taskbar-widget");
        Click(Widget,"CollapseWidget");
        That(!Widget.IsVisible);
        shell.OpenWidget();
        await Idle();
        var escape=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(Widget),0,Key.Escape)
            {RoutedEvent=Keyboard.PreviewKeyDownEvent};
        Widget.RaiseEvent(escape);
        That(escape.Handled && !Widget.IsVisible);
        shell.OpenWidget();
        await Idle();
        That(Widget.IsActive);
        Main.Activate();
        await Idle();
        That(!Widget.IsVisible && Main.IsActive);
        shell.OpenWidget();
        await Idle();
        Click(Widget,"OpenDashboard");
        That(!Widget.IsVisible && Main.IsVisible);
        shell.ApplyTemp(Fixtures.Cleanup());
        That(TrayMeter.Describe(shell).Warning);
        shell.OpenWidget();
        await Task.Delay(300);
        await Capture(Widget,"taskbar-widget-alert");
        Click(Widget,"ExpandedTempAlert");
        That(!Widget.IsVisible && shell.TempPanel.IsVisible);
        shell.Main.SetTempOpen(false);
        shell.Accept(Snapshot.Empty with{State=State.Stale});
        Equal(-1,TrayMeter.Describe(shell).Level);
        Equal(initial,(shell.Settings.Left,shell.Settings.Top,shell.Settings.WideWidth));
        shell.Accept(Body());
        shell.Main.Navigate("Settings");
        await Idle();
        Toggle(toggle);
        That(Widget.IsVisible && Widget.ResizeMode==ResizeMode.CanResize);
        Toggle(toggle);
        That(!Widget.IsVisible && !shell.Settings.FloatingWidget);
    }
    public static async Task Test_U08_TaskbarSurfaceAndProcesses()
    {
        var screen=new System.Drawing.Rectangle(0,1000,1920,48);
        var slot=Pulse.App.Controls.TaskbarSpace.Choose(screen,96,[new(0,1000,120,48),new(600,1000,1320,48)]);
        That(slot.Left>120 && slot.Right<600 && screen.Contains(slot));
        That(Pulse.App.Controls.TaskbarSpace.Choose(screen,96,[screen]).IsEmpty);
        That(Pulse.App.Controls.TaskbarSpace.Choose(screen,96,[]).IsEmpty);
        That(!new Settings().TrayShortcut && !new Settings().FloatingWidget);
        var frame=Body();
        var helper=frame.Processes[0] with {Name="llama-server-vulkan",Host="OpenWhispr",
            Gpus=frame.Processes[0].Gpus.SetItem("adapter-A",new(5L<<30,12)).SetItem("adapter-B",new(600L<<20,3))};
        shell.Accept(frame with {Processes=[helper,..frame.Processes.Skip(1)]});
        shell.ApplyTemp(new([],0,State.Success,""));
        shell.Main.Navigate("AI models");
        await Idle();
        That(All<TextBlock>(Main).Any(x=>x.Text.Contains("OpenWhispr · llama-server-vulkan")));
        That(All<TextBlock>(Main).Any(x=>x.Text.Contains("5 GiB") && x.Text.Contains("600 MiB")));
        That(!Find<Button>(Main,"Unload model").IsEnabled);
        await Capture(Main,"ai-processes");
        var strip=new TaskbarStrip(shell) { Left=Main.Left+8,Top=Main.Top+8 };
        strip.Show();
        await Idle();
        strip.Update();
        await Capture(strip,"taskbar-strip",true);
        Click(strip,"ExpandTaskbarPulse");
        await Task.Delay(250);
        That(Widget.IsVisible);
        await Capture(Widget,"taskbar-processes");
        Click(Widget,"OpenDashboard");
        That(!Widget.IsVisible && Main.IsVisible);
        strip.Close();
        shell.Accept(Body());
    }
    public static async Task Test_U08_UnlockAndRestore()
    {
        var origin=Main.PointToScreen(new Point(10,10));
        var rect=new System.Drawing.Rectangle((int)origin.X,(int)origin.Y,560,72);
        var normal=new TaskbarSpace.Layout(rect,rect,168,8);
        using var release=new ManualResetEventSlim();
        int scans=0;
        TaskbarSpace.Layout Read()
        {
            switch(Interlocked.Increment(ref scans))
            {
                case 1: release.Wait(5000); return default; // Old Explorer query completes late.
                case 2: return default; // The new taskbar has no controls yet.
                default: return normal;
            }
        }
        static async Task WaitUntil(Func<bool> predicate)
        {
            for(int i=0;i<120 && !predicate();i++)await Task.Delay(25);
            That(predicate(),"Timed out waiting for taskbar recovery.");
        }
        bool exposed=true;
        var strip=new TaskbarStrip(shell,Read,_=>exposed);
        try
        {
            That(!shell.Settings.FloatingWidget);
            strip.Start();
            await WaitUntil(()=>Volatile.Read(ref scans)==1);
            strip.SessionChanged(SessionSwitchReason.SessionLock);
            strip.SessionChanged(SessionSwitchReason.SessionUnlock);
            await WaitUntil(()=>strip.IsVisible);
            release.Set();
            await Task.Delay(150);
            That(strip.IsVisible && strip.Anchor!=null);
            var hwnd=new System.Windows.Interop.WindowInteropHelper(strip).Handle;
            for(int i=0;i<3;i++)
            {
                strip.SessionChanged(SessionSwitchReason.SessionLock);
                That(!strip.IsVisible && strip.Anchor==null);
                strip.SessionChanged(SessionSwitchReason.SessionUnlock);
                await WaitUntil(()=>strip.IsVisible);
                Equal(hwnd,new System.Windows.Interop.WindowInteropHelper(strip).Handle);
            }
            exposed=false;
            strip.Reconnect();
            await WaitUntil(()=>strip.Anchor!=null);
            That(!strip.IsVisible);
            exposed=true;
            await WaitUntil(()=>strip.IsVisible);
            strip.SessionChanged(SessionSwitchReason.RemoteDisconnect);
            That(!strip.IsVisible);
            strip.SessionChanged(SessionSwitchReason.RemoteConnect);
            await WaitUntil(()=>strip.IsVisible);
            Equal(hwnd,new System.Windows.Interop.WindowInteropHelper(strip).Handle);
            Console.WriteLine("Reused one taskbar window after delayed Explorer, four simulated unlocks, fullscreen and reconnect.");
        }
        finally { release.Set();strip.Stop();strip.Close(); }
    }
    public static async Task Test_U08_ProtectedRows()
    {
        shell.Main.Navigate("Overview");
        await ResizeAndCheck(1280,720);
        var frame=Body();
        var app=frame.Processes[0];
        const string reason="Protected graphics or hardware component. Pulse cannot close it.";
        var driver=app with { Name="NVIDIA Overlay", Id=app.Id with {Pid=9501,Image=@"D:\Apps\NVIDIA Overlay.exe"}, DeniedReason=reason };
        var system=frame.Processes[1] with {Name="explorer", Id=app.Id with {Pid=9502,Image=@"D:\Windows\explorer.exe"},
            DeniedReason="Protected Windows or security component. Pulse cannot close it."};
        shell.Accept(frame with {Processes=[driver,system,..frame.Processes.Skip(2)]});
        await Idle();
        var end=Find<Button>(Main,"End unavailable for NVIDIA Overlay");
        That(!end.IsEnabled && end.Cursor==Cursors.Arrow && ToolTipService.GetShowOnDisabled(end));
        That(!Find<Button>(Main,"End unavailable for explorer").IsEnabled);
        Equal(reason,AutomationProperties.GetHelpText(end));
        That(Equals(end.Background,end.FindResource("Pulse.Raised")));
        var row=All<ProcessCellRow>(Main).Single(r=>All<Button>(r).Contains(end));
        var menu=row.ContextMenu!;
        fake.Captured=null;
        end.RaiseEvent(new RoutedEventArgs(Button.ClickEvent,end));
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent,menu));
        var close=menu.Items.OfType<MenuItem>().Single(i=>i.Header?.ToString()=="Close gracefully…");
        That(!close.IsEnabled && Equals(close.ToolTip,reason));
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent,menu));
        That(fake.Captured==null);
        await Capture(Main,"protected-apps");
        var mixed=app with {Id=app.Id with {Pid=9503},DeniedReason=reason};
        shell.Accept(Body() with {Processes=[app,mixed]});
        await Idle();
        That(!Find<Button>(Main,"End unavailable for Ollama").IsEnabled);
        Click(Main,"Expand Ollama");await Idle();
        That(!Find<Button>(Main,"End unavailable for Ollama  ·  9503").IsEnabled);
        That(Find<Button>(Main,"End Ollama  ·  "+app.Id.Pid).IsEnabled);
        shell.Accept(Body());await Idle();
        That(Find<Button>(Main,"End Ollama now").IsEnabled);
    }
    public static async Task Test_U09_DeviceApplications()
    {
        var data=Body();
        shell.Accept(data);
        await ResizeAndCheck(1280,720);
        shell.Main.Navigate("Overview"); await Idle();
        var end=Find<Button>(Main,"End Ollama now");
        Equal(end.ActualWidth,end.ActualHeight);
        That(end.Content is System.Windows.Shapes.Path glyph && glyph.Width<=10 && glyph.StrokeThickness>=2);
        That(Find<Button>(Main,"SettingsTab").Content is TextBlock {Text:"\uE713"});
        var split=All<TextBlock>(Main).Where(b=>AutomationProperties.GetAutomationId(b)=="GpuAllocationSplit");
        That(split.Any(b=>b.Text.Contains("PRO 6000") && b.Text.Contains("RTX 3080")));
        await ScrollApps(true);
        var chrome=Find<Button>(Main,"Details for Chrome");
        Equal("PRO 6000",Find<TextBlock>(chrome,"GpuEvidence").Text);
        Equal("Active",Find<TextBlock>(chrome,"GpuEvidenceState").Text);
        That(Find<TextBlock>(chrome,"GpuEvidence").FontWeight==FontWeights.Bold);
        await ScrollApps(false);
        shell.Main.Navigate("GPU");await Idle();
        Click(Main,"Adapter_adapter-B");await Idle();
        string[] Names()=>All<TextBlock>(Main).Where(t=>AutomationProperties.GetAutomationId(t).StartsWith("GpuProcess_"))
            .Select(t=>t.Text).ToArray();
        That(Names().SequenceEqual(new[]{"Blender","Chrome"}));
        await Capture(Main,"device-apps");
        var active=Find<CheckBox>(Main,"Active engines only");
        Toggle(active);await Idle();Equal(0,Names().Length);
        var helper=data.Processes[0] with {Gpus=data.Processes[0].Gpus.SetItem("adapter-B",new(null,.01))};
        shell.Accept(data with {Processes=[helper,..data.Processes.Skip(1)],Adapters=[..data.Adapters.Reverse()]});
        await Idle();Equal("Ollama",Names().Single());
        That(All<TextBlock>(Main).Any(b=>b.Text=="<0.1%"));
        Toggle(active);shell.Accept(Body());Click(Main,"Adapter_adapter-A");await Idle();
        Equal(5,Names().Length);
        shell.Accept(Snapshot.Empty with {State=State.Stale});await Idle();Equal(0,Names().Length);
        shell.Accept(Body());
    }

    public static async Task Test_U09_EngineAndResidentMemory()
    {
        shell.Main.Navigate("Overview");
        var frame=Body();
        var third=new Adapter("C","AMD Radeon(TM) Graphics",2L<<30,1048576,null,null,null,"Synthetic");
        ProcessReading Sample(int i,Usage a,Usage b,Usage c) => frame.Processes[i] with
            {Gpus=frame.Processes[i].Gpus.SetItem("adapter-A",a).SetItem("adapter-B",b).SetItem("C",c)};
        var held=Sample(0,new(7L<<30,0),new(650L<<20,0),new(112L<<10,0)) with {Name="llama-server-vulkan",Host="OpenWhispr"};
        var tiny=Sample(3,new(256L<<10,0),new(900L<<20,0),new(112L<<10,0));
        var rendering=Sample(2,new(640L<<20,0),new(16L<<20,12.5,0,"3D"),new(16L<<10,0));
        var dual=Sample(1,new(900L<<20,23),new(600L<<20,6),new(0,0));
        var missing=Sample(4,new(40L<<20,null),new(40L<<20,null),new(0,null));
        var view=frame with {Adapters=[..frame.Adapters,third],Processes=[held,tiny,rendering,dual,missing]};
        shell.Accept(view); await Idle();
        string Evidence(string name,string id="GpuEvidence")=>Find<TextBlock>(Find<Button>(Main,"Details for "+name),id).Text;
        Equal("Most VRAM · PRO 6000",Evidence("OpenWhispr"));
        Equal("Idle",Evidence("OpenWhispr","GpuEvidenceState"));
        Equal("Most VRAM · RTX 3080",Evidence("Blender"));
        Equal("RTX 3080",Evidence("Unreal"));
        Equal("Active · 3D",Evidence("Unreal","GpuEvidenceState"));
        That(Evidence("ComfyUI").Contains("PRO 6000 23%") && Evidence("ComfyUI").Contains("RTX 3080 6%"));
        await ScrollApps(true);
        That(Evidence("Chrome").StartsWith("Equal VRAM"));
        Equal("Activity unknown",Evidence("Chrome","GpuEvidenceState"));
        await ScrollApps(false);
        await Capture(Main,"gpu-attribution",true);
        shell.Accept(view with {Time=DateTimeOffset.Now,Processes=[held with {Gpus=rendering.Gpus}]});
        await Idle();
        Equal("RTX 3080",Evidence("OpenWhispr"));
        shell.Accept(Snapshot.Empty with {State=State.Stale});await Idle();
        Equal("Stale sample",Evidence("OpenWhispr","GpuEvidenceState"));
        shell.Accept(Body());
    }

    public static async Task Test_U10_RecycleBin()
    {
        shell.Main.Navigate("Storage");
        await Idle();
        var button=Find<Button>(Main,"OpenRecycleBin");
        That(button.IsEnabled && All<Image>(button).Any(i=>i.Source!=null));
        Equal("3.62 GB",Find<TextBlock>(button,"RecycleBinSize").Text);
        That(Find<TextBlock>(button,"RecycleBinCount").Text.Contains("42 items"));
        Click(Main,"OpenRecycleBin");Equal(1,fake.BinOpens);
        fake.Bin=new(0,0);await shell.RefreshBin();Equal("0 B",Find<TextBlock>(button,"RecycleBinSize").Text);
        fake.Bin=null;await shell.RefreshBin();Equal("Unavailable",Find<TextBlock>(button,"RecycleBinSize").Text);
        fake.Bin=new(3_620_000_000,42);await shell.RefreshBin();
        shell.Main.Navigate("Settings");await Idle();
        var days=Find<TextBox>(Main,"BinTimerDays");
        var save=Find<Button>(Main,"ApplyBinTimer");
        Equal("Off",Find<TextBlock>(Main,"BinTimerState").Text);
        days.Text="0";That(!save.IsEnabled);
        days.Text="3651";That(!save.IsEnabled);
        days.Text="30";That(save.IsEnabled);
        days.BringIntoView();await Idle();
        await Capture(Main,"bin-retention");
        var now=DateTimeOffset.UtcNow;
        await shell.CheckBinTimer(now.AddHours(1));Equal(0,fake.BinChecks);
        That(shell.SaveBinRule(new(14,now,false)));
        await shell.CheckBinTimer(now);Equal(0,fake.BinChecks);
        await shell.CheckBinTimer(now.AddMinutes(2));Equal(1,fake.BinChecks);
        await shell.CheckBinTimer(now.AddMinutes(50));Equal(1,fake.BinChecks);
        await shell.CheckBinTimer(now.AddMinutes(64));Equal(2,fake.BinChecks);
        That(shell.SaveBinRule(null));
        await shell.CheckBinTimer(now.AddDays(1));Equal(2,fake.BinChecks);
    }
    public static async Task Test_U10_StorageScanButton()
    {
        shell.Main.Navigate("Storage");
        var dir=Directory.CreateTempSubdirectory("Owned-Pulse-");
        var folder=dir.CreateSubdirectory("Samples");
        await File.WriteAllBytesAsync(Path.Combine(folder.FullName,"tiny.bin"),new byte[8192]);
        await File.WriteAllBytesAsync(Path.Combine(folder.FullName,"example.bin"),new byte[16384]);
        fake.StorageScanner=new Pulse.Storage.StorageScanner(new Pulse.Windows.Files.WindowsFileSystem());
        shell.SetVolumes([new(dir.FullName,"Owned",1000000,500000)]);
        await Idle();
        Click(Main,"Start scan");
        for(int i=0;i<150 && shell.Index.Count==0;i++)await Task.Delay(20);
        await Idle();
        Equal(2,shell.Index.Count);
        That(FileQuery.Allocated(shell.Index)>0);
        Click(Main,"Samples");await Idle();
        Equal(2,Find<ListBox>(Main,"Storage results").Items.Count);
        Console.WriteLine("Storage CTA indexed two owned Windows files, mapped allocation and opened folder.");
        var tree=new GeneratedTree();
        fake.StorageScanner=new Pulse.Storage.StorageScanner(tree);
        shell.SetVolumes([new(tree.Path,"Generated",1000000,500000)]);
        await Idle();
        await Capture(Main,"storage-ready");
        Click(Main,"Start scan");
        Main.UpdateLayout();
        That(All<TextBlock>(Main).Any(b=>b.Text=="Preparing scan…"));
        await tree.Started.Task.WaitAsync(TimeSpan.FromSeconds(4));
        for(int i=0;i<60 && !All<TextBlock>(Main).Any(b=>b.Text.StartsWith("Largest so far"));i++)await Task.Delay(10);
        That(All<TextBlock>(Main).Any(b=>b.Text.StartsWith("Largest so far")));
        Click(shell.StoragePage,"Cancel");
        for(int i=0;i<100 && !All<Button>(shell.StoragePage).Any(b=>b.IsEnabled && b.Content is "Rescan");i++)await Task.Delay(20);
        That(All<TextBlock>(Main).Any(b=>b.Text.StartsWith("Scan cancelled")));
        That(shell.Index.Count is >0 and <100000);
        Click(Main,"Rescan");
        for(int i=0;i<150 && shell.Index.Count!=100000;i++)await Task.Delay(30);
        Equal(100000,shell.Index.Count);
        fake.StorageScanner=null;
        shell.SetVolumes([new(@"D:\","Studio",2000*Units.GB,600*Units.GB)]);
    }

    public static async Task Test_U11_Appearance()
    {
        shell.Main.Navigate("Settings"); await Idle();
        var glass=Find<CheckBox>(Main,"Frosted glass");
        Console.WriteLine($"Desktop Acrylic accepted {shell.Main.GlassApplied}.");
        Click(Main,"Iris palette");await Idle();
        Equal("#A39AFF",shell.Settings.Accent);
        Equal("#FFA39AFF",((SolidColorBrush)Main.FindResource("Pulse.Mint")).Color.ToString());
        await Capture(Main,"appearance-iris");
        Toggle(glass);await Task.Delay(200);
        That(!shell.Main.GlassApplied && !profile.Load().FrostedGlass);
        Equal("#A39AFF",profile.Load().Accent);
        Toggle(glass);
        var contrast=Find<CheckBox>(Main,"High contrast");Toggle(contrast);await Idle();
        That(!shell.Main.GlassApplied && !Find<Button>(Main,"Iris palette").IsEnabled);
        Toggle(contrast); Click(Main,"Mint palette");
        Equal("#69EFBA",shell.Settings.Accent);
        That(shell.Settings.FrostedGlass);
    }

    public static async Task Test_Z_P02_LargeIndex()
    {
        var generated=await Task.Run(()=>Enumerable.Range(0,100000).Select(i=>Fixtures.File("sample"+i,i*200L)).ToImmutableArray());
        shell.Main.Navigate("Storage");
        await Idle();
        var watch=Stopwatch.StartNew();
        shell.ApplyScan(new(generated,0,State.Success,"Generated"));
        var list=Find<ListBox>(Main,"Storage results");
        for(int i=0;i<100 && list.Items.Count!=100000;i++)await Task.Delay(20);
        Equal(100000,list.Items.Count);
        list.ScrollIntoView(list.Items[99999]);shell.Accept(Body());await Idle();
        var search=Find<TextBox>(Main,"Search files");search.Text="sample99999";await Task.Delay(450);
        Equal(1,list.Items.Count);
        Console.WriteLine($"P02 100000 rows, scroll, frame and debounced filter in {watch.ElapsedMilliseconds}ms.");
        var tree=new GeneratedTree();
        var scanner=new Pulse.Storage.StorageScanner(tree);
        using var cancel=new CancellationTokenSource();
        var running=scanner.ScanAsync(new([new(tree.Path,Source.Storage)],TimeSpan.Zero,[],[]),null,cancel.Token);
        await tree.Started.Task.WaitAsync(TimeSpan.FromSeconds(4));
        shell.Accept(Body());
        watch.Restart();cancel.Cancel();
        var result=await running;
        That(result.State==State.Cancelled && watch.ElapsedMilliseconds<1000 && result.Files.Length>0);
        Console.WriteLine($"P02 active cancellation {watch.ElapsedMilliseconds}ms at {result.Files.Length} of 100000, simultaneous frame accepted.");
        shell.Dispose();Main.Close();Widget.Close();
    }
}




