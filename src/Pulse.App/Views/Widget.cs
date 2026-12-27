using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;
using Pulse.App.Controls;
using Pulse.App.ViewModels;
using Pulse.Core;

namespace Pulse.App.Views;

public sealed class Widget : Window, IWidget
{
    private readonly IShell shell;
    private readonly TrendHistory history;
    private readonly Grid compact;
    private readonly Grid expanded;
    private readonly ChoiceBox<string?> adapterPicker;
    private readonly Button compactWarning;
    private readonly Button expandedWarning;
    private readonly Button pin;
    private readonly Button collapse;
    private readonly Grid heading;
    private readonly TextBlock compactVram = Ui.Label("", 14, weight: FontWeights.SemiBold);
    private readonly TextBlock compactTemp = Ui.Label("", 14);
    private readonly TextBlock warningText = Ui.Label("", 14, "WarningText", FontWeights.Bold);
    private readonly TextBlock temperature = Ui.Label("", 14, weight: FontWeights.SemiBold);
    private readonly TextBlock vramTotal = Ui.Label("", 24, weight: FontWeights.Bold);
    private readonly TextBlock vramState = Ui.Label("", 11, "Muted");
    private readonly TextBlock cpuState = Ui.Label("", 17, weight: FontWeights.Bold);
    private readonly TextBlock ramState = Ui.Label("", 17, weight: FontWeights.Bold);
    private readonly TextBlock topStatus = Ui.Label("", 12, "Muted");
    private readonly TextBlock runtime = Ui.Label("",12,"Mint");
    private readonly TextBlock others = Ui.Label("",12,"Muted");
    private readonly Meter gpuMeter = new(10);
    private readonly TrendChart gpuChart = new("Dedicated VRAM, last five minutes in GiB", "Mint") { Height = 39 };
    private readonly TrendChart cpuChart = new("CPU, last five minutes in percent", "Cpu", false) { Height = 22 };
    private readonly TrendChart ramChart = new("RAM, last five minutes in GiB", "Ram", false) { Height = 22 };
    private readonly ConsumerRow[] topRows = new ConsumerRow[3];
    private readonly DispatcherDebouncer locationSave;
    private readonly DispatcherTimer staleness;
    private HwndSource? native;
    private bool? state;
    private bool? flyout;
    private System.Drawing.Point? anchor;
    private long lastDismissed;
    private bool applying;
    private bool nativeMove;
    private bool resetOnShow;
    private bool wasStale;
    private bool switching;
    private Snapshot? topFrame;
    private string? topAdapter;

    public Widget(IShell shell)
    {
        this.shell = shell;
        history = TrendHistory.For(shell);
        Title = "Pulse widget";
        ShowInTaskbar = false;
        ShowActivated = false;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = Ui.Font;
        FontSize = 14;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Ui.Color(this, BackgroundProperty, "Background");
        Ui.Color(this, ForegroundProperty, "Text");
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(5),
            GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(12) });

        adapterPicker = new ChoiceBox<string?>("Widget graphics adapter", key =>
        {
            shell.DeviceKey = key;
            Update();
        }) { MaxWidth = 255, HorizontalAlignment = HorizontalAlignment.Left, FontWeight = FontWeights.Bold,
            MinHeight = 28, Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
        compactWarning = Ui.IconButton("Review temporary files", Ui.Alert, shell.ShowTemp, "WarningText", 19);
        compactWarning.Width = 28;
        compactWarning.Background = Brushes.Transparent;
        compactWarning.BorderThickness = new Thickness(0);
        AutomationProperties.SetAutomationId(compactWarning, "CompactTempAlert");

        expandedWarning = Ui.Button("", shell.ShowTemp, "DangerButton");
        expandedWarning.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        expandedWarning.Margin = new Thickness(0, 0, 0, 7);
        var warningLayout = Ui.Grid(Ui.Auto, Ui.Star(), Ui.Auto);
        Ui.Put(warningLayout, Ui.Icon(Ui.Alert, 19, 17, "WarningText"));
        warningText.Margin = new Thickness(8, 0, 4, 0);
        Ui.Put(warningLayout, warningText, 1);
        Ui.Put(warningLayout, Ui.Icon(Ui.Right, 10, 12, "WarningText"), 2);
        expandedWarning.Content = warningLayout;
        AutomationProperties.SetAutomationId(expandedWarning, "ExpandedTempAlert");

        pin = Ui.IconButton("Unpin widget", Ui.Pin, () =>
        {
            shell.Settings.Pinned = !shell.Settings.Pinned;
            shell.Save();
            ApplySettings();
        }, "Mint", 15);
        pin.Background = Brushes.Transparent;
        pin.BorderThickness = new Thickness(0);
        compact = BuildCompact();
        expanded = BuildExpanded(out heading, out collapse);
        locationSave = new DispatcherDebouncer(Dispatcher, TimeSpan.FromMilliseconds(260), PersistBounds);
        staleness = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        staleness.Tick += (_, _) =>
        {
            if (wasStale != Ui.IsStale(shell.Current, shell.Settings.IntervalMs))
                Update();
        };
        LocationChanged += (_, _) => ChangedBounds();
        SizeChanged += (_, _) => ChangedBounds();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
            {
                staleness.Stop();
                return;
            }

            staleness.Start();
            Dispatcher.BeginInvoke(() => KeepOnScreen(false), DispatcherPriority.Loaded);
            Update();
        };
        PreviewKeyDown += KeyboardControls;
        Deactivated += (_,_) =>
        {
            if (flyout != true || !IsVisible) return;
            lastDismissed = Environment.TickCount64;
            DismissFlyout();
        };
        SourceInitialized += (_, _) =>
        {
            Themes.Backdrop.Apply(this, shell.Settings);
            native = PresentationSource.FromVisual(this) as HwndSource;
            native?.AddHook(WindowMessage);
        };
        shell.Updated += Update;
        Closed += (_, _) =>
        {
            locationSave.Stop();
            staleness.Stop();
            shell.Updated -= Update;
            native?.RemoveHook(WindowMessage);
        };
        PrepareInitialPosition();
        ApplySettings();
    }

    public void ApplySettings()
    {
        var settings = shell.Settings;
        bool docked = !settings.FloatingWidget;
        bool large = docked || settings.Expanded;
        Opacity = docked || !double.IsFinite(settings.Opacity) ? 1 : Math.Clamp(settings.Opacity, 0.5, 1);
        Topmost = docked || settings.Pinned;
        pin.Content = Ui.Icon(Ui.Pin, 15, 15, settings.Pinned ? "Mint" : "Muted");
        Ui.Name(pin, settings.Pinned ? "Unpin widget, always on top is on" : "Pin widget, always on top is off");

        if (state == large && flyout == docked)
        {
            Update();
            return;
        }

        applying = true;
        try
        {
            if (flyout == false && state is not null)
                CaptureSize(state.Value);
            if (flyout == true && !docked) PrepareInitialPosition();
            flyout = docked;
            state = large;
            ResizeMode = docked ? ResizeMode.NoResize : ResizeMode.CanResize;
            ShowActivated = docked;
            pin.Visibility = docked ? Visibility.Collapsed : Visibility.Visible;
            collapse.Content = Ui.Icon(docked ? Ui.Down : Ui.Collapse,13,13,"Muted");
            Ui.Name(collapse,docked ? "Dismiss widget" : "Collapse widget");
            heading.ToolTip = docked ? "Press Escape to dismiss." : "Drag to move. Ctrl with an arrow moves the widget. Ctrl+Shift with an arrow resizes.";
            // Drop prior constraints before entering a state with a different height range.
            MinWidth = 0;
            MinHeight = 0;
            MaxWidth = 620;
            MaxHeight = state.Value ? 830 : 104;
            MinWidth = state.Value ? 300 : 310;
            MinHeight = docked ? 160 : state.Value ? 288 : 46;
            Width = docked ? 368 : ClampSize(state.Value ? settings.WideWidth : settings.CompactWidth, MinWidth, MaxWidth, 350);
            Height = docked ? FlyoutHeight : ClampSize(state.Value ? settings.WideHeight : settings.CompactHeight, MinHeight, MaxHeight, state.Value ? 490 : 52);
            Content = state.Value ? expanded : compact;
        }
        finally
        {
            applying = false;
        }
        if (IsVisible)
        {
            Dispatcher.BeginInvoke(() =>
            {
                KeepOnScreen(false);
                if (switching)
                {
                    var destination = state == true ? expanded : compact;
                    destination.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                    switching = false;
                }
            }, DispatcherPriority.Loaded);
        }
        Update();
    }

    private double FlyoutHeight => (shell.TempWarning == null ? 450 : 496) +
        (LocalRuntimes.Active(shell.Current).Any() ? 60 : 0);

    internal void DismissFlyout()
    {
        if (flyout != true || !IsVisible) return;
        adapterPicker.IsDropDownOpen = false;
        Hide();
    }

    internal void ToggleFlyout(System.Drawing.Point? click)
    {
        if (IsVisible) { DismissFlyout(); return; }
        // A click on the icon can deactivate the popup before NotifyIcon reports button-up.
        if (click != null && lastDismissed != 0 && Environment.TickCount64 - lastDismissed < 300) return;
        anchor = click;
        ApplySettings();
        Height = FlyoutHeight;
        WindowPlacement.PlaceFlyout(this,anchor);
        Show();
        Activate();
        collapse.Focus();
        if (SystemParameters.ClientAreaAnimation)
        {
            var slide = new TranslateTransform();
            expanded.RenderTransform = slide;
            slide.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(14,0,TimeSpan.FromMilliseconds(155))
                { EasingFunction=new QuadraticEase { EasingMode=EasingMode.EaseOut }, FillBehavior=FillBehavior.Stop });
        }
    }

    private static double ClampSize(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    public void ResetPosition()
    {
        shell.Settings.Left = null;
        shell.Settings.Top = null;
        resetOnShow = true;
        if (IsVisible)
            KeepOnScreen(false);
    }

    private void PrepareInitialPosition()
    {
        var work = SystemParameters.WorkArea;
        if (shell.Settings.Left is double left && double.IsFinite(left) &&
            shell.Settings.Top is double top && double.IsFinite(top))
        {
            Left = left;
            Top = top;
            return;
        }
        Left = work.Right - 365;
        Top = work.Top + 12;
        resetOnShow = true;
    }

    private Grid BuildCompact()
    {
        var grid = Ui.Grid(Ui.Auto, Ui.Star(), Ui.Auto, Ui.Auto, Ui.Auto);
        grid.Margin = new Thickness(8, 5, 7, 5);
        var logo = Ui.IconButton("Open dashboard", Ui.Pulse, shell.ShowDashboard, "Mint", 28);
        logo.BorderThickness = new Thickness(0);
        logo.Background = Brushes.Transparent;
        logo.Width = 36;
        Ui.Put(grid, logo);
        var compactTotal = Ui.Fit(compactVram);
        compactTotal.Margin = new Thickness(5, 0, 5, 0);
        Ui.Put(grid, compactTotal, 1);

        var degrees = new Border { Child = compactTemp, BorderThickness = new Thickness(1, 0, 0, 0),
            Margin = new Thickness(1, 9, 4, 9), Padding = new Thickness(7, 0, 4, 0) };
        Ui.Color(degrees, Border.BorderBrushProperty, "Border");
        Ui.Put(grid, degrees, 2);
        Ui.Put(grid, compactWarning, 3);

        var expand = Ui.IconButton("Expand widget", Ui.Expand, Toggle, size: 13);
        expand.Background = Brushes.Transparent;
        expand.BorderThickness = new Thickness(0);
        expand.Width = 30;
        AutomationProperties.SetAutomationId(expand, "ExpandWidget");
        Ui.Put(grid, expand, 4);
        AttachDrag(grid);
        return grid;
    }

    private Grid BuildExpanded(out Grid heading, out Button collapse)
    {
        var outer = new Grid();
        Ui.Rows(outer, Ui.Auto, Ui.Star(), Ui.Auto);
        heading = Ui.Grid(Ui.Pixels(38), Ui.Star(), Ui.Auto, Ui.Auto);
        heading.Height = 40;
        heading.Margin = new Thickness(9, 2, 7, 2);
        Ui.Put(heading, Ui.Icon(Ui.Pulse, 28, 19, "Mint", 2.5));
        Ui.Put(heading, Ui.Label("Pulse", 18, weight: FontWeights.Bold), 1);
        Ui.Put(heading, pin, 2);
        collapse = Ui.IconButton("Collapse widget", Ui.Collapse, Toggle, size: 13);
        collapse.Background = Brushes.Transparent;
        collapse.BorderThickness = new Thickness(0);
        AutomationProperties.SetAutomationId(collapse, "CollapseWidget");
        Ui.Put(heading, collapse, 3);
        AttachDrag(heading);
        Ui.Put(outer, heading);

        var body = new StackPanel { Margin = new Thickness(12, 0, 12, 4) };
        body.Children.Add(Ui.Rule());
        var picker = Ui.Grid(Ui.Star(), Ui.Auto);
        picker.Margin = new Thickness(0, 7, 0, 6);
        Ui.Put(picker, adapterPicker);
        Ui.Put(picker, temperature, 1);
        body.Children.Add(picker);

        var gpu = Ui.Grid(Ui.Star(1.18), Ui.Star());
        var values = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        values.Children.Add(Ui.Fit(vramTotal));
        values.Children.Add(vramState);
        Ui.Put(gpu, values);
        gpuChart.Margin = new Thickness(6, 0, 0, 0);
        Ui.Put(gpu, gpuChart, 1);
        body.Children.Add(gpu);
        gpuMeter.Margin = new Thickness(1, 8, 1, 9);
        body.Children.Add(gpuMeter);
        others.Margin=new(0,0,0,7);
        body.Children.Add(others);
        body.Children.Add(Ui.Rule());

        var system = Ui.Grid(Ui.Star(), Ui.Pixels(1), Ui.Star());
        system.Margin = new Thickness(0, 9, 0, 9);
        Ui.Put(system, SmallMetric("CPU", cpuState, cpuChart));
        var separator = new Border { Margin = new Thickness(0, 4, 0, 4) };
        Ui.Color(separator, Border.BackgroundProperty, "Border");
        Ui.Put(system, separator, 1);
        var ram = SmallMetric("RAM", ramState, ramChart);
        ram.Margin = new Thickness(9, 0, 0, 0);
        Ui.Put(system, ram, 2);
        body.Children.Add(system);
        body.Children.Add(Ui.Rule());
        runtime.Margin=new(0,6,0,0);
        runtime.TextWrapping=TextWrapping.Wrap;
        body.Children.Add(runtime);

        var title = Ui.Label("Top VRAM on selected GPU", 13, weight: FontWeights.Bold);
        title.Margin = new Thickness(0, 10, 0, 5);
        body.Children.Add(title);
        topStatus.Margin = new Thickness(0, 3, 0, 3);
        topStatus.TextWrapping = TextWrapping.Wrap;
        body.Children.Add(topStatus);

        for (int index = 0; index < topRows.Length; index++)
        {
            var row = new ConsumerRow();
            body.Children.Add(row.View);
            topRows[index] = row;
        }

        Ui.Put(outer, Ui.Scroll(body), row: 1);
        var footer = new StackPanel { Margin = new Thickness(12, 5, 12, 10) };
        footer.Children.Add(expandedWarning);
        var open = Ui.Button("Open dashboard ↗", shell.ShowDashboard, "PrimaryButton");
        Ui.Name(open, "Open dashboard");
        AutomationProperties.SetAutomationId(open, "OpenDashboard");
        open.HorizontalAlignment = HorizontalAlignment.Stretch;
        open.Height = 36;
        footer.Children.Add(open);
        Ui.Put(outer, footer, row: 2);
        return outer;
    }

    private static Grid SmallMetric(string name, TextBlock value, TrendChart chart)
    {
        var metric = Ui.Grid(Ui.Auto, Ui.Star());
        Ui.Rows(metric, Ui.Auto, Ui.Auto);
        Ui.Put(metric, Ui.Label(name, 11, "Muted"));
        Ui.Put(metric, value, row: 1);
        chart.Margin = new Thickness(7, 0, 6, 0);
        chart.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetRowSpan(chart, 2);
        Ui.Put(metric, chart, 1);
        return metric;
    }

    private void AttachDrag(Grid region)
    {
        region.Background = Brushes.Transparent;
        region.ToolTip = "Drag to move. Ctrl with an arrow moves the widget. Ctrl+Shift with an arrow resizes.";
        region.MouseLeftButtonDown += (_, e) =>
        {
            if (flyout == true) return;
            for (DependencyObject? node = e.OriginalSource as DependencyObject; node is Visual; node = VisualTreeHelper.GetParent(node))
            {
                if (node is ButtonBase)
                    return;
                if (node == region)
                    break;
            }

            if (e.ClickCount == 2)
                Toggle();
            else
                DragMove();
            e.Handled = true;
        };
    }

    private void Toggle()
    {
        if (flyout == true) { DismissFlyout(); return; }
        switching = IsKeyboardFocusWithin;
        shell.Settings.Expanded = state != true;
        ApplySettings();
        shell.Save();
    }

    private void Update()
    {
        Snapshot frame = shell.Current;
        history.Record(frame, shell.Settings.IntervalMs);
        if (!IsVisible)
            return;
        var adapter = frame.Adapters.FirstOrDefault(item => item.Key == shell.DeviceKey) ?? frame.Adapters.FirstOrDefault();
        bool stale = Ui.IsStale(frame, shell.Settings.IntervalMs);
        wasStale = stale;
        string gpuState = stale ? "Stale readings" : frame.Time == DateTimeOffset.MinValue ? "Warming up" :
            adapter?.Used is not null ? "Dedicated VRAM" : "VRAM unavailable";
        compactVram.Text = adapter?.Used is not null ? $"VRAM {Ui.Capacity(adapter.Used, adapter.Capacity)}" : gpuState;
        if (stale && adapter?.Used is not null)
            compactVram.Text = "Stale · " + Ui.Capacity(adapter.Used, adapter.Capacity);
        Ui.Name(compactVram, $"{adapter?.Name ?? "Graphics adapter"} · {compactVram.Text}");
        compactTemp.Text = Ui.Degrees(adapter?.Celsius);
        compactTemp.ToolTip = adapter?.Celsius is null ? "GPU temperature unavailable." : "GPU temperature in Celsius.";
        string? warning = shell.TempWarning;
        if (flyout == true && Math.Abs(Height - FlyoutHeight) > 1)
        {
            Height = FlyoutHeight;
            WindowPlacement.PlaceFlyout(this,anchor);
        }
        compactWarning.Visibility = expandedWarning.Visibility = warning is null ? Visibility.Collapsed : Visibility.Visible;
        if (warning is not null && warningText.Text != warning)
        {
            warningText.Text = warning;
            Ui.Name(compactWarning, $"{warning}, review temporary files");
            Ui.Name(expandedWarning, $"{warning}, review temporary files");
        }

        if (state != true)
            return;
        var devices = frame.Adapters.Select(item => new Choice<string?>(item.Key, item.Name)).ToArray();
        adapterPicker.Update(devices.Length == 0 ? [new Choice<string?>(null, "GPU unavailable")] : devices, adapter?.Key);
        adapterPicker.IsEnabled = devices.Length > 0;
        adapterPicker.ToolTip = devices.Length > 0 ? "Widget graphics adapter" : "No graphics adapter readings are available.";
        temperature.Text = compactTemp.Text;
        temperature.ToolTip = compactTemp.ToolTip;
        vramTotal.Text = Ui.Capacity(adapter?.Used, adapter?.Capacity);
        vramState.Text = gpuState;
        others.Text=string.Join("   ·   ",frame.Adapters.Where(a=>a.Key!=adapter?.Key)
            .OrderByDescending(a=>a.Capacity).Select(a=>$"{DeviceText.Short(a.Name)}  {Ui.Bytes(a.Used)}"));
        others.ToolTip=others.Text;
        others.Visibility=others.Text.Length==0 ? Visibility.Collapsed : Visibility.Visible;
        var server=LocalRuntimes.Active(frame).FirstOrDefault();
        runtime.Visibility=server==null ? Visibility.Collapsed : Visibility.Visible;
        runtime.Text=server==null ? "" : $"{server.DisplayName}\n{DeviceText.Split(server,frame)}";
        gpuMeter.Set(adapter?.Used, adapter?.Capacity);
        cpuState.Text = Ui.Percent(frame.Cpu);
        cpuState.ToolTip = frame.Cpu is null ? "CPU utilization is unavailable." : "Total normalized CPU utilization.";
        ramState.Text = Ui.Bytes(frame.RamUsed);
        ramState.ToolTip = frame.RamUsed is null ? "RAM usage is unavailable." : $"Physical memory used of {Ui.Bytes(frame.RamCapacity)}.";
        gpuChart.Update(history.Read(ChartSource.Vram, adapter?.Key, TimeSpan.FromMinutes(5)), adapter?.Capacity, stale);
        cpuChart.Update(history.Read(ChartSource.Cpu, null, TimeSpan.FromMinutes(5)), 100, stale);
        ramChart.Update(history.Read(ChartSource.Ram, null, TimeSpan.FromMinutes(5)), frame.RamCapacity, stale);
        if (!ReferenceEquals(topFrame, frame) || topAdapter != adapter?.Key)
            UpdateConsumers(frame, adapter);
    }

    private void UpdateConsumers(Snapshot frame, Adapter? adapter)
    {
        topFrame = frame;
        topAdapter = adapter?.Key;
        var consumers = adapter is null ? [] : Rows.Query(frame, adapter.Key).Where(row => row.Vram > 0).Take(3).ToArray();
        topStatus.Text = adapter is null ? "Adapter readings unavailable." : consumers.Length == 0
            ? "No measured VRAM consumers." : consumers.Any(row => row.Partial) ? "Partial process coverage" : "";
        topStatus.Visibility = topStatus.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        for (int index = 0; index < topRows.Length; index++)
        {
            topRows[index].Update(index < consumers.Length ? consumers[index] : null);
        }
    }

    private void KeyboardControls(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && state == true && !adapterPicker.IsDropDownOpen)
        {
            Toggle();
            e.Handled = true;
            return;
        }
        if (flyout == true || adapterPicker.IsDropDownOpen || !Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            return;

        (int x, int y) = e.Key switch { Key.Left => (-12, 0), Key.Right => (12, 0), Key.Up => (0, -12),
            Key.Down => (0, 12), _ => (0, 0) };
        if (x == 0 && y == 0)
            return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            Width = Math.Clamp(ActualWidth + x, MinWidth, MaxWidth);
            Height = Math.Clamp(ActualHeight + y, MinHeight, MaxHeight);
        }
        else
        {
            Left += x;
            Top += y;
        }
        KeepOnScreen(false);
        e.Handled = true;
    }

    private void ChangedBounds()
    {
        if (flyout != true && !applying && !nativeMove && IsVisible)
            locationSave.Restart();
    }

    private void KeepOnScreen(bool snap)
    {
        if (!IsVisible)
            return;
        if (flyout == true)
        {
            WindowPlacement.PlaceFlyout(this,anchor);
            return;
        }
        bool reset = resetOnShow;
        resetOnShow = false;
        applying = true;
        try { WindowPlacement.KeepOnScreen(this, snap, reset); }
        finally { applying = false; }
        locationSave.Restart();
    }

    private void PersistBounds()
    {
        if (flyout == true || !IsVisible || WindowState != WindowState.Normal || state is null)
            return;
        shell.Settings.Left = Left;
        shell.Settings.Top = Top;
        CaptureSize(state.Value);
        shell.Save();
    }

    private void CaptureSize(bool large)
    {
        // Width and Height are the configured DIP dimensions for the current window state.
        if (large)
        {
            shell.Settings.WideWidth = Width;
            shell.Settings.WideHeight = Height;
        }
        else
        {
            shell.Settings.CompactWidth = Width;
            shell.Settings.CompactHeight = Height;
        }
    }

    private nint WindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        // The WPF DPI handler applies the recommended rectangle before clamping to the new work area.
        switch (message)
        {
            case 0x0231: // WM_ENTERSIZEMOVE
                nativeMove = true;
                locationSave.Stop();
                break;
            case 0x0232: // WM_EXITSIZEMOVE
                nativeMove = false;
                Dispatcher.BeginInvoke(() => KeepOnScreen(true), DispatcherPriority.Background);
                break;
            case 0x02E0: // WM_DPICHANGED
            case 0x007E: // WM_DISPLAYCHANGE
            case 0x001A when (long)wParam == 47: // WM_SETTINGCHANGE / SPI_SETWORKAREA
                Dispatcher.BeginInvoke(() => { if (!nativeMove) KeepOnScreen(false); }, DispatcherPriority.Background);
                break;
        }
        return 0;
    }

    private sealed class ConsumerRow
    {
        private readonly Image icon = new() { Width = 19, Height = 19 };
        private readonly FrameworkElement fallback = Ui.Icon(Ui.GenericApp, 16, 15, "Muted");
        private readonly TextBlock name = Ui.Label();
        private readonly TextBlock bytes = Ui.Label("", 13, weight: FontWeights.SemiBold);
        private string iconPath = "";
        public Grid View { get; } = Ui.Grid(Ui.Pixels(26), Ui.Star(), Ui.Auto);

        public ConsumerRow()
        {
            View.MinHeight = 37;
            Ui.Rows(View, Ui.Auto, Ui.Auto);
            var symbol = new Grid();
            symbol.Children.Add(fallback);
            symbol.Children.Add(icon);
            Ui.Put(View, symbol);
            Ui.Put(View, name, 1);
            Ui.Put(View, bytes, 2);
            var rule = Ui.Rule();
            rule.Margin = new Thickness(22, 4, 0, 0);
            Grid.SetColumnSpan(rule, 3);
            Ui.Put(View, rule, row: 1);
        }

        public void Update(AppRow? consumer)
        {
            View.Visibility = consumer is null ? Visibility.Collapsed : Visibility.Visible;
            if (consumer is null)
                return;
            name.Text = consumer.Name;
            name.ToolTip = consumer.Name;
            bytes.Text = Ui.Bytes(consumer.Vram);
            string path = consumer.Members.FirstOrDefault()?.Id.Image ?? "";
            if (string.Equals(path, iconPath, StringComparison.OrdinalIgnoreCase))
                return;
            iconPath = path;
            icon.Source = null;
            fallback.Visibility = Visibility.Visible;
            _ = LoadIcon(path);
        }

        private async Task LoadIcon(string path)
        {
            var source = await ProcessIcons.Load(path);
            if (!string.Equals(path, iconPath, StringComparison.OrdinalIgnoreCase))
                return;
            icon.Source = source;
            fallback.Visibility = source is null ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}

