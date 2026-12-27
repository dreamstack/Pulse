using Pulse.App.Controls;
using Pulse.Core;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Drawing = System.Drawing;

namespace Pulse.App.Views;

// A borderless, non-resizable window over *only* the unused part of the main
// taskbar. It has no desktop position and never changes Explorer's window tree.
internal sealed class TaskbarStrip : Window
{
    readonly Shell shell;
    readonly Button expand;
    readonly Grid layout;
    readonly FrameworkElement wave;
    readonly Metric gpuA=new("Mint"), gpuB=new("Mint"), cpu=new("Cpu"), ram=new("Ram");
    readonly DispatcherTimer poll=new(DispatcherPriority.Background) { Interval=TimeSpan.FromMilliseconds(350) };
    readonly Func<TaskbarSpace.Layout> read;
    readonly Func<TaskbarSpace.Layout,bool> exposed;
    readonly uint taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    HwndSource? source;
    TaskbarSpace.Layout placement;
    bool stopped, pending, locked;
    int generation, scans;
    long checkedAt, fallbackAfter, queryStarted;
    string? alarm;
    long alarmUntil;

    public TaskbarStrip(Shell shell) : this(shell,TaskbarSpace.Read,TaskbarSpace.Exposed) { }
    internal TaskbarStrip(Shell shell, Func<TaskbarSpace.Layout> read, Func<TaskbarSpace.Layout,bool> exposed)
    {
        this.shell=shell;
        this.read=read;
        this.exposed=exposed;
        Title="Pulse taskbar";
        WindowStyle=WindowStyle.None;
        ResizeMode=ResizeMode.NoResize;
        AllowsTransparency=true;
        Background=Brushes.Transparent;
        ShowInTaskbar=false;
        ShowActivated=false;
        Topmost=true;
        WindowStartupLocation=WindowStartupLocation.Manual;
        Width=338;Height=41;
        UseLayoutRounding=true;
        SnapsToDevicePixels=true;
        FontFamily=Ui.Font;
        expand=Ui.Button("Expand Pulse",()=>shell.OpenWidget(Anchor));
        expand.Padding=new Thickness(5,0,5,0);
        expand.MinHeight=0;
        expand.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        expand.VerticalContentAlignment=VerticalAlignment.Stretch;
        Ui.Color(expand,Control.BackgroundProperty,"Card");
        AutomationProperties.SetAutomationId(expand,"ExpandTaskbarPulse");
        layout=Ui.Grid(Ui.Auto,Ui.Star(1.32),Ui.Star(1.32),Ui.Star(),Ui.Star(),Ui.Auto);
        wave=Ui.Icon(Ui.Pulse,23,16,"Mint",2.7);
        wave.Margin=new Thickness(3,0,5,0);
        Ui.Put(layout,wave);
        Ui.Put(layout,gpuA.View,1); Ui.Put(layout,gpuB.View,2);
        Ui.Put(layout,cpu.View,3); Ui.Put(layout,ram.View,4);
        var chevron=Ui.Icon(Ui.Collapse,12,8,"Text",2);
        chevron.Margin=new Thickness(4,0,3,0);
        Ui.Put(layout,chevron,5);
        expand.Content=layout;
        Content=expand;
        var menu=new ContextMenu();
        void Add(string title,Action action)
        {
            var item=new MenuItem {Header=title};
            item.Click+=(_,_)=>Dispatcher.InvokeAsync(action);
            menu.Items.Add(item);
        }
        Add("Open dashboard",shell.ShowDashboard);
        Add("Temporary files",shell.ShowTemp);
        Add("Settings",()=>{shell.ShowDashboard();shell.Main.Navigate("Settings");});
        menu.Items.Add(new Separator());
        Add("Exit Pulse",shell.Exit);
        expand.ContextMenu=menu;
        poll.Tick+=(_,_)=>Tick();
        SourceInitialized+=(_,_)=>{
            source=HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            source?.AddHook(WindowMessage);
        };
        Closed+=(_,_)=>Stop();
    }

    public Drawing.Point? Anchor=>placement.Slot.IsEmpty ? null :
        new(placement.Slot.Left+placement.Slot.Width/2,placement.Slot.Top+placement.Slot.Height/2);

    public void Start()
    {
        shell.Updated+=Update;
        Update();
        poll.Start();
        Reconnect();
    }
    public void Stop()
    {
        if(stopped)return;
        stopped=true;
        poll.Stop();
        if(source is { IsDisposed:false }) source.RemoveHook(WindowMessage);
        source=null;
        shell.Updated-=Update;
    }
    nint WindowMessage(nint hwnd,int message,nint wParam,nint lParam,ref bool handled)
    {
        if(taskbarCreated!=0 && message==taskbarCreated)
            Dispatcher.InvokeAsync(Reconnect);
        return 0;
    }
    internal void SessionChanged(SessionSwitchReason reason)
    {
        if(stopped)return;
        switch(reason)
        {
            case SessionSwitchReason.SessionLock:
            case SessionSwitchReason.ConsoleDisconnect:
            case SessionSwitchReason.RemoteDisconnect:
                locked=true;
                shell.Floating.DismissFlyout();
                break;
            case SessionSwitchReason.SessionUnlock:
            case SessionSwitchReason.ConsoleConnect:
            case SessionSwitchReason.RemoteConnect:
            case SessionSwitchReason.SessionLogon:
                locked=false;
                break;
            default:return;
        }
        Reconnect();
    }
    internal void Reconnect()
    {
        if(stopped)return;
        // An old Explorer query may finish after the session or monitor has changed.
        generation++;
        pending=false;
        checkedAt=0;
        placement=default;
        fallbackAfter=Environment.TickCount64+8000;
        if(IsVisible) Hide();
        Tick();
    }
    public void Warn(string device)
    {
        alarm=device+" VRAM warning";
        alarmUntil=Environment.TickCount64+12000;
        Update();
    }
    async void Tick()
    {
        if(stopped || locked) return;
        if(pending)
        {
            if(Environment.TickCount64-queryStarted<4000) return;
            // An unresponsive shell must not permanently block recovery or cover a new control.
            generation++;
            pending=false;
            placement=default;
            checkedAt=0;
            if(IsVisible) Hide();
        }
        if(shell.Settings.FloatingWidget)
        {
            if(IsVisible) Hide();
            placement=default;
            checkedAt=0;
            return;
        }
        if (checkedAt==0 || Environment.TickCount64-checkedAt>(placement.Slot.IsEmpty ? 600 : 1400))
        {
            // Keep one spare query for recovery if UI Automation is still waiting on old Explorer.
            if(scans>=2)
            {
                if(!shell.Settings.TrayShortcut && Environment.TickCount64>=fallbackAfter) shell.MinimizedFallback();
                return;
            }
            var request=generation;
            queryStarted=Environment.TickCount64;
            scans++;
            pending=true;
            TaskbarSpace.Layout result;
            try { result=await Task.Run(read); }
            catch(Exception) { result=default; }
            finally { scans--; }
            if(stopped || request!=generation) return;
            pending=false;
            checkedAt=Environment.TickCount64;
            placement=result;
        }
        if (placement.Slot.IsEmpty || shell.Settings.FloatingWidget)
        {
            if(IsVisible) Hide();
            if(placement.Slot.IsEmpty && !shell.Settings.FloatingWidget && !shell.Settings.TrayShortcut &&
                Environment.TickCount64>=fallbackAfter)
                shell.MinimizedFallback();
            return;
        }
        if (!exposed(placement))
        {
            if(IsVisible) Hide();
            return;
        }
        var rect=placement.Slot;
        var handle=new WindowInteropHelper(this).EnsureHandle();
        if(!IsVisible)
        {
            Update();
            SetWindowPos(handle,-1,rect.X,rect.Y,rect.Width,rect.Height,0x10);
            Show();
        }
        if(!GetWindowRect(handle,out var actual) || actual.X!=rect.X || actual.Y!=rect.Y ||
            actual.Right!=rect.Right || actual.Bottom!=rect.Bottom || WindowFromPoint(new(rect.Left+3,rect.Top+rect.Height/2))!=handle)
            SetWindowPos(handle,-1,rect.X,rect.Y,rect.Width,rect.Height,0x10);
    }

    internal void Update()
    {
        var frame=shell.Current;
        bool ready=frame.State is State.Partial or State.Success && !Ui.IsStale(frame,shell.Settings.IntervalMs);
        var gpus=frame.Adapters.OrderByDescending(a=>a.Capacity).Take(2).ToArray();
        double width=ActualWidth>0?ActualWidth:Width;
        wave.Visibility=width>=210?Visibility.Visible:Visibility.Collapsed;
        void Column(int i, Metric m,bool visible,double weight)
        {
            layout.ColumnDefinitions[i].Width=visible?Ui.Star(weight):Ui.Pixels(0);
            m.View.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
        }
        Column(1,gpuA,gpus.Length>0,1.32);
        Column(2,gpuB,gpus.Length>1 && width>=182,1.32);
        Column(3,cpu,width>=245 || gpus.Length==0 || (gpus.Length==1 && width>=150),1);
        Column(4,ram,width>=298 || (gpus.Length<=1 && width>=205) || gpus.Length==0,1);
        for(int i=0;i<gpus.Length;i++)
        {
            var g=gpus[i];
            var text=ready && g.Used is long n ? n is >0 and <107374182 ? $"{n/1048576d:0} MiB" : $"{n/1073741824d:0.0} GiB" : "—";
            (i==0?gpuA:gpuB).Set(DeviceText.Short(g.Name),text,ready && g.Capacity>0 ? (double?)g.Used/g.Capacity : null);
        }
        double? memory=ready && frame.RamCapacity>0 ? (double?)frame.RamUsed/frame.RamCapacity : null;
        cpu.Set("CPU",ready && frame.Cpu!=null ? $"{frame.Cpu:0}%" : "—",ready ? frame.Cpu/100 : null);
        ram.Set("RAM",memory.HasValue?$"{memory:P0}":"—",memory);
        var warning=shell.TempWarning ?? (Environment.TickCount64<alarmUntil?alarm:null);
        Ui.Color(expand,Control.BorderBrushProperty,warning!=null?"WarningText":"Border");
        var description=ready ? string.Join("\n",frame.Adapters.Select(a=>$"{a.Name} · {Ui.Capacity(a.Used,a.Capacity)}"))+
            $"\nCPU {Ui.Percent(frame.Cpu)}   RAM {Ui.Capacity(frame.RamUsed,frame.RamCapacity)}" : "Waiting for a fresh sample";
        expand.ToolTip="Pulse · Click to expand\n"+description+(warning!=null?"\n"+warning:"");
        AutomationProperties.SetHelpText(expand,description);
    }

    sealed class Metric
    {
        public Grid View {get;}=new(){ Margin=new Thickness(5,2,5,2) };
        readonly TextBlock label=Ui.Label("",10.5,"Muted",FontWeights.SemiBold);
        readonly TextBlock value=Ui.Label("",13.5,weight:FontWeights.Bold);
        readonly Border fill=new();
        public Metric(string color)
        {
            Ui.Rows(View,Ui.Star(0.8),Ui.Star(),Ui.Pixels(3));
            Ui.Put(View,Ui.Fit(label));Ui.Put(View,Ui.Fit(value),row:1);
            var track=new Grid{ Margin=new(0,0,0,1) };
            Ui.Color(track,Panel.BackgroundProperty,"Border");
            Ui.Color(fill,Border.BackgroundProperty,color);
            track.Children.Add(fill);
            Ui.Put(View,track,row:2);
        }
        public void Set(string heading,string reading,double? fraction)
        {
            label.Text=heading;
            value.Text=reading;
            fill.RenderTransform=new ScaleTransform(Math.Clamp(fraction??0,0,1),1);
        }
    }

    [StructLayout(LayoutKind.Sequential)] struct Rect { public int X,Y,Right,Bottom; }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll")] static extern bool SetWindowPos(nint hwnd,nint z,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint hwnd,out Rect rect);
    [DllImport("user32.dll")] static extern nint WindowFromPoint(Drawing.Point pt);
}
