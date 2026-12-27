using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Pulse.App.Controls;
using Pulse.App.Themes;
using Pulse.App.ViewModels;

namespace Pulse.App.Views;

public sealed class Dashboard : Window, IDashboard
{
    private static readonly string[] Tabs = ["Overview", "GPU", "Storage", "AI models", "Settings"];
    private readonly IShell shell;
    private readonly Overview overview;
    private readonly GpuPage gpu;
    private readonly TrendHistory history;
    private readonly Grid root = new();
    private readonly ScaleTransform dashboardScale = new();
    private readonly Grid titleBar = Ui.Grid(Ui.Auto, Ui.Star(), Ui.Auto);
    private readonly Border header;
    private readonly StackPanel navigation = new() { Orientation = Orientation.Horizontal };
    private readonly StackPanel actions = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly Dictionary<string, (Button Button, Border Marker)> tabs = [];
    private readonly ContentControl body = new();
    private readonly Grid overlay = new() { Visibility = Visibility.Collapsed };
    private readonly AssistantPanel assistant;
    private readonly TextBlock askLabel=Ui.Label("Ask Pulse",14,"Mint",FontWeights.SemiBold);
    private readonly Border tempFrame;
    private readonly System.Windows.Shapes.Polygon tempAnchor = CreateAnchor();
    private readonly Button alert, maximize;
    private readonly TextBlock alertText = Ui.Label("", 15, "OnWarning", FontWeights.Bold);
    private readonly System.Windows.Shapes.Path alertDirection = Ui.Icon(Ui.Down, 11, 11, "OnWarning");
    private readonly DispatcherTimer staleness;
    private IInputElement? returnFocus;
    private string activeTab = "Overview";
    private bool tempOpen;
    private bool wasStale;
    internal bool GlassApplied { get; private set; }

    public static void InstallTheme() => Palette.Install();

    public Dashboard(IShell shell,Pulse.Core.IAssistant? chat=null)
    {
        this.shell = shell;
        FontFamily = Ui.Font;
        FontSize = 14;
        Title = "Pulse";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var desktopScale = System.Windows.Forms.Screen.PrimaryScreen!.Bounds.Width / SystemParameters.PrimaryScreenWidth;
        Width = WindowPlacement.LargeWidth / desktopScale;
        Height = WindowPlacement.InitialHeight / desktopScale;
        root.LayoutTransform = dashboardScale;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        Ui.Color(this, BackgroundProperty, "Background");
        Ui.Color(this, ForegroundProperty, "Text");
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(12) });

        overview = new Overview(shell, Navigate);
        gpu = new GpuPage(shell);
        history = TrendHistory.For(shell);
        Ui.Rows(root, Ui.Auto, Ui.Star());

        Ui.Rows(titleBar, Ui.Auto, Ui.Auto);
        titleBar.Margin = new Thickness(9, 2, 5, 0);
        var title = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(11, 0, 18, 0), Height = 51 };
        title.Children.Add(Ui.Icon(Ui.Pulse, 32, 23, "Mint", 2.6));
        var name = Ui.Label("Pulse", 23, weight: FontWeights.Bold);
        name.Margin = new Thickness(9, 0, 0, 0);
        title.Children.Add(name);
        Ui.Put(titleBar, title);
        navigation.Margin = new Thickness(8, 0, 0, 0);
        foreach (string tab in Tabs[..^1])
            navigation.Children.Add(NavigationButton(tab, false));
        Ui.Put(titleBar, navigation, 1);
        alert = BuildAlert();
        actions.Children.Add(alert);
        assistant=new AssistantPanel(shell,()=>ShowAssistant(false),chat);
        var ask=Ui.Button("Ask Pulse",()=>ShowAssistant(!assistant.IsVisible));
        AutomationProperties.SetAutomationId(ask,"AskPulse");
        var sparkle=new StackPanel{Orientation=Orientation.Horizontal};
        sparkle.Children.Add(Ui.Icon(AssistantPanel.Spark,16,16,"Mint"));
        askLabel.Margin=new Thickness(7,0,0,0);
        sparkle.Children.Add(askLabel);
        ask.Content=sparkle;
        ask.Height=34;
        ask.Padding=new Thickness(9,3,9,3);
        ask.Margin=new Thickness(1,0,7,0);
        actions.Children.Add(ask);
        var settings = NavigationButton("Settings", true);
        actions.Children.Add(settings);
        var minimize = ChromeButton("Minimize Pulse", Ui.Minimize, () => SystemCommands.MinimizeWindow(this));
        actions.Children.Add(minimize);
        maximize = ChromeButton("Maximize Pulse", Ui.Maximize, ToggleMaximized);
        actions.Children.Add(maximize);
        actions.Children.Add(ChromeButton("Close Pulse dashboard", Ui.Close, Close));
        Ui.Put(titleBar, actions, 2);
        header = new Border { Child = titleBar, BorderThickness = new Thickness(0, 0, 0, 1) };
        Ui.Color(header, Border.BackgroundProperty, "Card");
        Ui.Color(header, Border.BorderBrushProperty, "GridLine");
        header.MouseLeftButtonDown += HeaderDrag;
        header.MouseRightButtonUp += (_, e) =>
        {
            if (!HasControlAncestor(e.OriginalSource as DependencyObject))
                SystemCommands.ShowSystemMenu(this, PointToScreen(e.GetPosition(this)));
        };
        Ui.Put(root, header);

        body.Margin = new Thickness(14, 14, 14, 13);
        body.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        body.VerticalContentAlignment = VerticalAlignment.Stretch;
        body.Focusable = false;
        Ui.Put(root, body, row: 1);
        Ui.Put(root,assistant,row:1);

        var shade = new Border { Background = new SolidColorBrush(Color.FromArgb(123, 5, 10, 12)) };
        shade.MouseLeftButtonDown += (_, _) => SetTempOpen(false);
        Ui.Put(overlay, shade);
        tempFrame = Ui.Card(shell.TempPanel, new Thickness(10));
        tempFrame.HorizontalAlignment = HorizontalAlignment.Right;
        tempFrame.VerticalAlignment = VerticalAlignment.Top;
        tempFrame.Margin = new Thickness(10, 13, 14, 12);
        tempFrame.CornerRadius = new CornerRadius(14);
        tempFrame.BorderThickness = new Thickness(1.5);
        // Text from the dashboard must never show through the file review surface.
        Ui.Color(tempFrame, Border.BackgroundProperty, "Surface");
        Ui.Color(tempFrame, Border.BorderBrushProperty, "Border");
        KeyboardNavigation.SetTabNavigation(tempFrame, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetControlTabNavigation(tempFrame, KeyboardNavigationMode.Cycle);
        Ui.Put(overlay, tempFrame);
        Ui.Put(overlay, tempAnchor);
        Ui.Put(root, overlay, row: 1);
        Content = root;

        SizeChanged += (_, _) => FitContent();
        DpiChanged += (_, _) => FitContent();
        overlay.SizeChanged += (_, _) => Layout();
        alert.SizeChanged += (_, _) =>
        {
            if (tempOpen)
                Layout();
        };
        StateChanged += (_, _) =>
        {
            FitContent();
            bool normal = WindowState == WindowState.Normal;
            maximize.Content = Ui.Icon(normal ? Ui.Maximize : Ui.Restore, 12, 15);
            Ui.Name(maximize, normal ? "Maximize Pulse" : "Restore Pulse window");
        };
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
            {
                assistant.HidePanel();
                if(!tempOpen)SetDashboardInteractive(true);
                staleness?.Stop();
                SetTempOpen(false);
                return;
            }
            staleness?.Start();
            Update();
        };
        PreviewKeyDown += Hotkeys;
        SystemParameters.StaticPropertyChanged += SystemPreferencesChanged;
        shell.Updated += Update;
        Closed += (_, _) =>
        {
            assistant.Dispose();
            staleness?.Stop();
            shell.Updated -= Update;
            SystemParameters.StaticPropertyChanged -= SystemPreferencesChanged;
        };
        staleness = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        staleness.Tick += (_, _) =>
        {
            if (wasStale != Ui.IsStale(shell.Current, shell.Settings.IntervalMs))
                Update();
        };
        SourceInitialized += (_,_) =>
        {
            WindowPlacement.TrackDashboard(this);
            FitContent();
            ApplyAppearance();
        };
        Navigate(activeTab);
    }

    private void SystemPreferencesChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast))
            Dispatcher.BeginInvoke(() => { ApplyAppearance(); Update(); });
    }

    private Border NavigationButton(string tab, bool icon)
    {
        var grid = new Grid();
        Ui.Rows(grid, Ui.Star(), Ui.Pixels(3));
        var button = icon ? ChromeButton("Settings", Ui.Settings, () => Navigate(tab), 18) : Ui.Button(tab, () => Navigate(tab));
        button.Background = Brushes.Transparent;
        button.BorderBrush = Brushes.Transparent;
        button.Height = icon ? 38 : 43;
        button.FontSize = 15;
        button.Padding = icon ? new Thickness(5) : new Thickness(14, 1, 14, 1);
        AutomationProperties.SetAutomationId(button, tab.Replace(" ", "", StringComparison.Ordinal) + "Tab");
        Ui.Put(grid, button);
        var marker = new Border { Height = 3, CornerRadius = new CornerRadius(2, 2, 0, 0),
            Margin = new Thickness(2, 0, 2, 0), Visibility = Visibility.Hidden };
        Ui.Color(marker, Border.BackgroundProperty, "Mint");
        Ui.Put(grid, marker, row: 1);
        tabs.Add(tab, (button, marker));
        return new Border { Child = grid };
    }

    private static Button ChromeButton(string name, string icon, Action click, double size = 12)
    {
        var button = Ui.IconButton(name, icon, click, size: size);
        button.Height = 36;
        button.Width = 36;
        button.Background = Brushes.Transparent;
        button.BorderBrush = Brushes.Transparent;
        return button;
    }

    private Button BuildAlert()
    {
        var button = Ui.Button("", () =>
        {
            if (tempOpen)
                SetTempOpen(false);
            else
                shell.ShowTemp();
        });
        Ui.Color(button, Control.BackgroundProperty, "Warning");
        Ui.Color(button, Control.BorderBrushProperty, "Warning");
        Ui.Color(button, Control.ForegroundProperty, "OnWarning");
        button.Height = 35;
        button.Margin = new Thickness(2, 0, 6, 0);
        button.Padding = new Thickness(9, 3, 9, 3);
        var group = new StackPanel { Orientation = Orientation.Horizontal };
        group.Children.Add(Ui.Icon(Ui.Alert, 20, 19, "OnWarning"));
        alertText.Margin = new Thickness(7, 0, 7, 0);
        group.Children.Add(alertText);
        group.Children.Add(alertDirection);
        button.Content = group;
        button.Visibility = Visibility.Collapsed;
        AutomationProperties.SetAutomationId(button, "TempAlert");
        return button;
    }

    public void Navigate(string tab)
    {
        if (!tabs.ContainsKey(tab))
            return;

        if (tempOpen)
            SetTempOpen(false);
        if(assistant.IsVisible)ShowAssistant(false);
        activeTab = tab;
        foreach (var (name, item) in tabs)
        {
            bool selected = name == tab;
            item.Button.FontWeight = selected ? FontWeights.Bold : FontWeights.Normal;
            item.Marker.Visibility = selected ? Visibility.Visible : Visibility.Hidden;
            AutomationProperties.SetHelpText(item.Button, selected ? "Current page" : "");
        }
        body.Content = tab switch
        {
            "GPU" => gpu.View,
            "Storage" => shell.StoragePage,
            "AI models" => shell.ModelsPage,
            "Settings" => shell.SettingsPage,
            _ => overview.View
        };
        Update();
    }

    private void SetDashboardInteractive(bool interactive)
    {
        // Disabling the entire view paints virtualized WPF rows with the system background.
        body.IsHitTestVisible=interactive;
        var mode=interactive?KeyboardNavigationMode.Continue:KeyboardNavigationMode.None;
        KeyboardNavigation.SetTabNavigation(body,mode);
        KeyboardNavigation.SetControlTabNavigation(body,mode);
        KeyboardNavigation.SetDirectionalNavigation(body,mode);
    }

    private void ShowAssistant(bool open)
    {
        if(open && tempOpen)SetTempOpen(false);
        SetDashboardInteractive(!open);
        if(open)assistant.Open();
        else
        {
            assistant.HidePanel();
            tabs[activeTab].Button.Focus();
        }
    }

    public void SetTempOpen(bool open)
    {
        if(open && assistant.IsVisible)ShowAssistant(false);
        if (tempOpen == open)
            return;
        if (open)
        {
            var focused = Keyboard.FocusedElement;
            returnFocus = focused is DependencyObject element && IsAncestorOf(element) ? focused : null;
        }
        tempOpen = open;
        overlay.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        SetDashboardInteractive(!open && !assistant.IsVisible);
        alertDirection.Data = Geometry.Parse(open ? Ui.Collapse : Ui.Down);
        if (open)
        {
            Layout();
            tempFrame.Dispatcher.BeginInvoke(() =>
            {
                if (tempOpen)
                    tempFrame.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            }, DispatcherPriority.Input);
        }
        else if (IsVisible)
        {
            var previous = returnFocus;
            var fallback = alert.IsVisible ? alert : tabs[activeTab].Button;
            Dispatcher.BeginInvoke(() =>
            {
                if (tempOpen)
                    return;
                if (previous is UIElement { IsVisible: true, IsEnabled: true } focusTarget)
                    Keyboard.Focus(focusTarget);
                else
                    fallback.Focus();
            }, DispatcherPriority.Input);
            returnFocus = null;
        }
    }

    private void FitContent()
    {
        if(WindowState==WindowState.Minimized || ActualWidth<=0 || ActualHeight<=0)return;
        // Keep an 854 × 480 canvas usable even at high display scales. Let
        // larger restored windows use more of the user's preferred text scale.
        var dpi=VisualTreeHelper.GetDpi(this).DpiScaleX;
        var factor=WindowState==WindowState.Maximized ? 1d :
            Math.Min(1d,Math.Max(1d/dpi,Math.Min(ActualWidth/1100d,ActualHeight/635d)));
        dashboardScale.ScaleX=dashboardScale.ScaleY=factor;
        body.Margin=ActualHeight/factor<560 ? new Thickness(8,7,8,6) : new Thickness(14,14,14,13);
        Layout();
    }

    private void Layout()
    {
        askLabel.Visibility=ActualWidth/dashboardScale.ScaleX<(alert.IsVisible?1030:875)?Visibility.Collapsed:Visibility.Visible;
        bool secondRow = ActualWidth/dashboardScale.ScaleX < 825;
        Grid.SetColumn(navigation, secondRow ? 0 : 1);
        Grid.SetRow(navigation, secondRow ? 1 : 0);
        Grid.SetColumnSpan(navigation, secondRow ? 3 : 1);
        navigation.HorizontalAlignment = secondRow ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        tempFrame.Width = Math.Max(0, Math.Min(695, overlay.ActualWidth - 28));
        tempFrame.MaxHeight = Math.Max(0, overlay.ActualHeight - 24);
        tempAnchor.Visibility = tempOpen && alert.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        if (tempAnchor.Visibility == Visibility.Visible && overlay.ActualWidth > 0)
        {
            var point = alert.TranslatePoint(new Point(alert.ActualWidth / 2, 0), overlay);
            double edge = overlay.ActualWidth - 14;
            double left = Math.Max(edge - tempFrame.Width + 14, Math.Min(edge - 25, point.X - 12));
            tempAnchor.Margin = new Thickness(left, 2, 0, 0);
        }
    }

    internal void ApplyAppearance()
    {
        var settings = shell.Settings;
        GlassApplied = Backdrop.Apply(this,settings);
        Palette.Apply(settings.HighContrast,settings.Accent,GlassApplied);
        if (shell is Shell actual && actual.Floating != null)
            Backdrop.Apply(actual.Floating,settings);
    }

    private void Update()
    {
        history.Record(shell.Current, shell.Settings.IntervalMs);
        if (!IsVisible && IsLoaded)
            return;
        wasStale = Ui.IsStale(shell.Current, shell.Settings.IntervalMs);
        string? warning = shell.TempWarning;
        if (alertText.Text != warning || (alert.Visibility == Visibility.Visible) != (warning is not null))
        {
            alert.Visibility = warning is not null ? Visibility.Visible : Visibility.Collapsed;
            alertText.Text = warning ?? "";
            Ui.Name(alert, warning is null ? "Temporary files" : $"{warning}, review temporary files");
            Layout();
        }

        if (activeTab == "GPU")
            gpu.Update();
        else if (activeTab == "Overview")
            overview.Update();
    }

    private void Hotkeys(object sender, KeyEventArgs e)
    {
        if(e.Key==Key.Escape && assistant.IsVisible && Keyboard.FocusedElement is not ComboBox {IsDropDownOpen:true})
        { ShowAssistant(false);e.Handled=true;return; }
        if(Keyboard.Modifiers==ModifierKeys.Control && e.Key==Key.J)
        { ShowAssistant(!assistant.IsVisible);e.Handled=true;return; }
        if (e.Key == Key.Escape && tempOpen)
        {
            if (Keyboard.FocusedElement is ComboBox { IsDropDownOpen: true })
                return;
            SetTempOpen(false);
            e.Handled = true;
        }
        if (Keyboard.Modifiers != ModifierKeys.Control)
            return;
        int index = e.Key - Key.D1;
        if (index >= 0 && index < Tabs.Length)
        {
            Navigate(Tabs[index]);
            tabs[Tabs[index]].Button.Focus();
            e.Handled = true;
        }
    }

    private void HeaderDrag(object sender, MouseButtonEventArgs e)
    {
        if (HasControlAncestor(e.OriginalSource as DependencyObject))
            return;
        if (e.ClickCount == 2)
            ToggleMaximized();
        else
            DragMove();
        e.Handled = true;
    }

    private bool HasControlAncestor(DependencyObject? source)
    {
        for (var node = source; node is Visual; node = VisualTreeHelper.GetParent(node))
        {
            if (node is ButtonBase)
                return true;
            if (node == header)
                return false;
        }
        return false;
    }

    private void ToggleMaximized()
    {
        if (WindowState == WindowState.Maximized)
            SystemCommands.RestoreWindow(this);
        else
            SystemCommands.MaximizeWindow(this);
    }

    private static System.Windows.Shapes.Polygon CreateAnchor()
    {
        var anchor = new System.Windows.Shapes.Polygon
        {
            Points = new PointCollection([new Point(1, 11), new Point(12, 0), new Point(23, 11)]),
            Width = 25, Height = 13, VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false, StrokeThickness = 1
        };
        Ui.Color(anchor, System.Windows.Shapes.Shape.FillProperty, "Surface");
        Ui.Color(anchor, System.Windows.Shapes.Shape.StrokeProperty, "Border");
        return anchor;
    }
}

