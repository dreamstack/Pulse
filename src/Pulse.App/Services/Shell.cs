using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Threading;
using System.Text.Json;
using System.Threading.Channels;
using Pulse.App.Views;
using Pulse.Core;
using Pulse.Integrations;
using Forms = System.Windows.Forms;

namespace Pulse.App;

public sealed partial class Shell(Settings settings, Profile profile, IStorageScanner scanner, IFileActions actions,
    IModelProvider models, IDesktop desktop, IProcessActions processes, Func<IReadOnlyList<Volume>>? volumeProvider=null,
    IRecycleBin? recycleBin=null, IAssistant? chat=null) : IShell, IDisposable
{
    public Settings Settings => settings;
    public Snapshot Current { get; private set; } = Snapshot.Empty;
    public ModelList Running { get; private set; } = new([], new(State.Unknown,"Checking local Ollama…"));
    public IReadOnlyList<Volume> Volumes { get; private set; } = [];
    public IReadOnlyList<FileEntry> Index => storageScan.Files;
    string? device;
    public string? DeviceKey
    {
        get => device;
        set
        {
            if (device == value) return;
            device = value;
            settings.AdapterId = Current.Adapters.FirstOrDefault(a=>a.Key==value)?.StableId ?? value;
            Save();
            Notify();
        }
    }
    Volume? drive;
    public Volume? Drive
    {
        get => drive;
        set
        {
            if (drive == value) return;
            var changed = drive?.Path != value?.Path;
            drive = value;
            if (changed) ChangeRoot(value?.Path);
            Notify();
        }
    }
    public string? TempWarning => temp.Warning(settings);
    public event Action? Updated;
    public Dashboard Main { get; private set; } = null!;
    public Widget Floating { get; private set; } = null!;
    public FrameworkElement StoragePage { get; private set; } = null!;
    public FrameworkElement SettingsPage { get; private set; } = null!;
    public FrameworkElement ModelsPage { get; private set; } = null!;
    public FrameworkElement TempPanel { get; private set; } = null!;
    readonly CancellationTokenSource lifetime = new();
    readonly Thresholds thresholds = new();
    readonly Channel<string> saves = Channel.CreateBounded<string>(new BoundedChannelOptions(1)
        { FullMode=BoundedChannelFullMode.DropOldest, SingleReader=true });
    readonly DispatcherTimer refresh = new() { Interval=TimeSpan.FromMilliseconds(180) };
    readonly DispatcherTimer housekeeping = new() { Interval=TimeSpan.FromSeconds(15) };
    readonly ConcurrentDictionary<string, Footprint> footprints = new(StringComparer.OrdinalIgnoreCase);

    Installation[] installed = [];
    Sampling? sampler;
    Task? worker, writer;
    Forms.NotifyIcon? tray;
    TaskbarStrip? strip;
    Forms.ToolStripMenuItem? floatItem;
    readonly TrayMeter meter = new();
    bool exiting, notifying, savingFailed;
    DateTimeOffset lastTemp, lastSizes;
    State? sampleState, modelState;
    string? lastGpu;
    public void CreateWindows(bool showDashboard=true)
    {
        writer = Task.Run(async () =>
        {
            await foreach(var json in saves.Reader.ReadAllAsync())
            {
                try { profile.Write(json); }
                catch { savingFailed = true; }
            }
        });
        StoragePage = MakeStorage();
        ModelsPage = MakeModels();
        SettingsPage = MakeSettings();
        TempPanel = MakeTemp();
        Main = new Dashboard(this,chat);
        Main.Activated+=(_,_)=>{if(StoragePage.IsVisible)_=RefreshBin();};
        Floating = new Widget(this);
        Main.Closing += (_,e) =>
        {
            if (exiting) return;
            if (settings.CloseToTray && (strip != null || tray?.Visible==true)) { e.Cancel=true; Main.Hide(); }
            else { exiting=true; Application.Current.Dispatcher.InvokeAsync(Exit); }
        };
        Floating.Closing += (_,e) =>
        {
            if (exiting) return;
            e.Cancel = true;
            SetFloating(false);
        };
        if (showDashboard) Main.Show();
        if (settings.FloatingWidget) Floating.Show();
    }
    public void Start(Func<IProcessSampler> factory)
    {
        try
        {
            var menu = new Forms.ContextMenuStrip();
            void Item(string title, Action action) => menu.Items.Add(title,null,(_,_) => Main.Dispatcher.InvokeAsync(action));
            Item("Open dashboard",ShowDashboard);
            Item("Open widget",() => OpenWidget());
            Item("Temporary files", ShowTemp);
            menu.Items.Add(new Forms.ToolStripSeparator());
            floatItem = new Forms.ToolStripMenuItem("Floating widget") { Checked=settings.FloatingWidget };
            floatItem.Click += (_,_) => Main.Dispatcher.InvokeAsync(() => SetFloating(!settings.FloatingWidget));
            menu.Items.Add(floatItem);
            Item("Reset floating widget",ResetWidget);
            menu.Items.Add(new Forms.ToolStripSeparator());
            Item("Exit Pulse",Exit);
            tray = new Forms.NotifyIcon { Icon=Icons.Tray, Text="Pulse", ContextMenuStrip=menu, Visible=settings.TrayShortcut };
            tray.MouseClick += (_,e) =>
            {
                if (e.Button != Forms.MouseButtons.Left) return;
                var position = Forms.Cursor.Position;
                Main.Dispatcher.InvokeAsync(() => OpenWidget(position));
            };
            tray.MouseDoubleClick += (_,e) =>
            {
                if (e.Button == Forms.MouseButtons.Left) Main.Dispatcher.InvokeAsync(ShowDashboard);
            };
            menu.Opening += (_,_) => Floating.DismissFlyout();
        }
        catch { tray?.Dispose(); tray=null; }
        strip=new TaskbarStrip(this);
        strip.Start();
        Microsoft.Win32.SystemEvents.PowerModeChanged += PowerMode;
        Microsoft.Win32.SystemEvents.SessionSwitch += SessionSwitch;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += DisplayChanged;
        refresh.Tick += (_,_) => ReadFrame();
        refresh.Start();
        housekeeping.Tick += (_,_) =>
        {
            if(StoragePage.IsVisible)_=RefreshBin();
            _=CheckBinTimer(DateTimeOffset.UtcNow);
            _ = RefreshModels();
            if ((DateTimeOffset.Now-lastTemp).TotalMinutes >= settings.TempMinutes) _ = ScanTemp();
            if ((DateTimeOffset.Now-lastSizes).TotalMinutes >= 2) RefreshSizes();
            _ = ReadVolumes();
        };
        housekeeping.Start();
        worker = Task.Run(async () =>
        {
            var service = new Sampling(factory(), () => settings.IntervalMs);
            sampler = service;
            await service.RunAsync(lifetime.Token);
        });
        Main.Dispatcher.InvokeAsync(() =>
        {
            _ = ReadVolumes(); _ = RefreshModels(); _ = ScanTemp(); RefreshSizes();
        }, DispatcherPriority.ApplicationIdle);
    }
    void PowerMode(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode == Microsoft.Win32.PowerModes.Resume)
            Main.Dispatcher.InvokeAsync(()=>{ if(!exiting){strip?.Reconnect();sampler?.Refresh(true);} });
    }
    void DisplayChanged(object? sender, EventArgs e) =>
        Main.Dispatcher.InvokeAsync(()=>strip?.Reconnect());
    void SessionSwitch(object sender, Microsoft.Win32.SessionSwitchEventArgs e)
    {
        Main.Dispatcher.InvokeAsync(()=>
        {
            if (exiting) return;
            strip?.SessionChanged(e.Reason);
            if(e.Reason is Microsoft.Win32.SessionSwitchReason.SessionUnlock or
                Microsoft.Win32.SessionSwitchReason.ConsoleConnect or Microsoft.Win32.SessionSwitchReason.RemoteConnect)
                sampler?.Refresh(true);
        });
    }
    void ReadFrame()
    {
        if (sampler?.Read(out var next) == true && next != null)
        {
            Accept(next with { Processes = [..next.Processes.Select(p =>
                footprints.TryGetValue(p.Id.Image, out var f) ? p with {Disk=f} : p)] });
            if (lastSizes == default) RefreshSizes();
        }
        else if (Current.State is not (State.Unknown or State.Stale) &&
            Sampling.Stale(Current,DateTimeOffset.Now,settings.IntervalMs))
            Accept(Snapshot.Empty with { Time=Current.Time,State=State.Stale,Diagnostics="Stale · waiting for fresh readings" });
    }
    internal void Accept(Snapshot frame)
    {
        Current = frame;
        if (!frame.Adapters.Any(a=>a.Key==device) || frame.Adapters.Any(a=>a.StableId!=null && a.StableId==settings.AdapterId && a.Key!=device))
            device = (frame.Adapters.FirstOrDefault(a=>(a.StableId ?? a.Key)==settings.AdapterId) ?? frame.Adapters.FirstOrDefault())?.Key;
        foreach(var gpu in frame.Adapters)
            if (frame.State is State.Success or State.Partial && !Sampling.Stale(frame,DateTimeOffset.UtcNow,settings.IntervalMs) && thresholds.Crossed(gpu, settings))
            {
                strip?.Warn(gpu.Name);
                if(tray?.Visible==true)tray.ShowBalloonTip(5000,"Pulse",gpu.Name + " reached its VRAM warning level.",Forms.ToolTipIcon.Warning);
            }
        if (sampleState != frame.State) { Log("sampler",frame.State); sampleState=frame.State; }
        var capabilities = string.Join("|",frame.Adapters.Select(a=>$"{a.Used.HasValue}/{a.Celsius.HasValue}/{a.Watts.HasValue}"));
        if (lastGpu != capabilities) { Log("gpu", frame.Adapters.Any(a=>a.Used.HasValue) ? State.Success : State.Unsupported); lastGpu=capabilities; }
        UpdateDiagnostics();
        liveRuntimes.Update(frame);
        Notify();
    }
    void Log(string provider, State state)
    {
        var directory = Path.Combine(Path.GetDirectoryName(profile.FileName)!,"logs");
        _ = Task.Run(() =>
        {
            try
            {
                lock (saves)
                {
                    Directory.CreateDirectory(directory);
                    var log=Path.Combine(directory,"providers.log");
                    if (File.Exists(log) && new FileInfo(log).Length>32768) File.Move(log,log+".old",true);
                    File.AppendAllText(log,$"{DateTimeOffset.UtcNow:O} {provider} {state}\n");
                }
            }
            catch { /* diagnostics are optional */ }
        });
    }
    void Notify()
    {
        if (notifying || exiting) return;
        notifying=true;
        try
        {
            if (tray?.Visible == true) meter.Update(tray, this);
            Updated?.Invoke();
        }
        finally { notifying=false; }
    }
    internal void ApplyModels(ModelList next) { Running=next; ShowModels(); Notify(); }
    public void Save() => saves.Writer.TryWrite(JsonSerializer.Serialize(settings));
    internal void MinimizedFallback()
    {
        if (exiting || Main.IsVisible || Floating.IsVisible) return;
        Main.WindowState=WindowState.Minimized;
        Main.Show();
    }
    public void ShowDashboard()
    {
        if (exiting) return;
        Floating.DismissFlyout();
        Main.Show();
        if (Main.WindowState == WindowState.Minimized) Main.WindowState=WindowState.Normal;
        Main.Activate();
    }
    internal void ApplyTemp(ScanResult scan) { temp.Update(scan); RenderTemp(); Notify(); }
    public void ShowTemp()
    {
        ShowDashboard(); RenderTemp(); Main.SetTempOpen(true);
    }
    internal void OpenWidget(System.Drawing.Point? anchor = null)
    {
        if (exiting || !Main.IsEnabled) return;
        if (!settings.FloatingWidget)
        {
            Floating.ToggleFlyout(anchor ?? strip?.Anchor);
            return;
        }
        settings.Expanded=true;
        Floating.ApplySettings();
        Floating.Show();
        Floating.Activate();
        Save();
    }
    void SetFloating(bool show)
    {
        Floating.Hide();
        settings.FloatingWidget=show;
        if (floatItem!=null) floatItem.Checked=show;
        Floating.ApplySettings();
        if (show) Floating.Show();
        refreshWidgetSettings?.Invoke();
        Save();
    }
    void ResetWidget() { SetFloating(true); Floating.ResetPosition(); Save(); }
    public void Exit()
    {
        if (fileBusy) { actionToken?.Cancel(); Info("Waiting for the current file operation. Please exit after the report."); exiting=false; return; }
        exiting=true;
        strip?.Stop();
        Save();
        Application.Current.Shutdown();
    }
    public void Dispose()
    {
        exiting=true;
        strip?.Stop();
        Microsoft.Win32.SystemEvents.PowerModeChanged -= PowerMode;
        Microsoft.Win32.SystemEvents.SessionSwitch -= SessionSwitch;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= DisplayChanged;
        refresh.Stop(); housekeeping.Stop();
        lifetime.Cancel();
        if (tray!=null) { tray.Visible=false; tray.ContextMenuStrip?.Dispose(); tray.Dispose(); }
        meter.Dispose();
        saves.Writer.TryComplete();
        try { writer?.Wait(1500); worker?.Wait(2500); } catch(AggregateException) { }
    }
}


