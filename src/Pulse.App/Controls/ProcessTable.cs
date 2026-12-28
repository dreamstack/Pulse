using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Pulse.Core;

namespace Pulse.App.Controls;

internal sealed class ProcessTable : Grid
{
    private readonly IShell shell;
    private readonly Grid header = new();
    private readonly ListBox list = new();
    private readonly TextBlock status = Ui.Label("", 12, "Muted");
    private readonly ObservableCollection<ProcessItem> items = [];
    private readonly Dictionary<Column, Button> columns = new();
    private readonly HashSet<string> expanded = new(StringComparer.Ordinal);
    private bool active;
    private bool pressed;
    private bool menuOpen;
    private ProcessReading[]? pressedMembers;
    private int activation;
    private IReadOnlyList<AppRow> result = [];
    private Snapshot? previous;
    private (string? Device, string Search, string? Drive, long Min, Column Sort, bool Descending) previousQuery;

    public Column Sort { get; private set; } = Column.Vram;
    public bool Descending { get; private set; } = true;
    public int Layout { get; private set; }
    internal Snapshot Frame => previous ?? shell.Current;
    internal string? Device => previousQuery.Device;
    public event Action? SortChanged;

    public ProcessTable(IShell shell)
    {
        this.shell = shell;
        Ui.Rows(this, Ui.Auto, Ui.Star(), Ui.Auto);
        Ui.Put(this, header);
        Ui.Put(this, list, row: 1);
        status.Margin = new Thickness(12, 4, 12, 7);
        status.TextWrapping = TextWrapping.Wrap;
        Ui.Put(this, status, row: 2);

        header.Height = 35;
        header.Margin = new Thickness(5, 0, 5, 0);
        ConfigureColumns(header, 0);
        (Column Value, string Name)[] metrics =
        [
            (Column.Name, "Application"), (Column.Vram, "VRAM"), (Column.Gpu, "GPU"), (Column.Cpu, "CPU"),
            (Column.Ram, "RAM"), (Column.Disk, "On disk"), (Column.Read, "Read"), (Column.Write, "Write")
        ];
        for (int index = 0; index < metrics.Length; index++)
        {
            var metric = metrics[index];
            var button = Ui.Button(metric.Name, () => SortBy(metric.Value));
            button.Background = Brushes.Transparent;
            button.BorderBrush = Brushes.Transparent;
            button.HorizontalContentAlignment = metric.Value == Column.Name ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            button.Padding = new Thickness(6, 1, 6, 1);
            button.MinHeight = 30;
            button.FontWeight = FontWeights.SemiBold;
            button.FontSize = 13;
            columns.Add(metric.Value, button);
            Ui.Put(header, button, index);
        }
        var end = Ui.Label("End", 13, weight: FontWeights.SemiBold);
        end.HorizontalAlignment = HorizontalAlignment.Center;
        Ui.Put(header, end, 8);
        UpdateHeader();

        list.ItemsSource = items;
        list.ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(ProcessCellRow)) };
        list.Padding = new Thickness(4, 0, 4, 0);
        list.BorderThickness = new Thickness(0);
        list.Background = Brushes.Transparent;
        list.SetValue(VirtualizingPanel.IsVirtualizingProperty, true);
        list.SetValue(VirtualizingPanel.VirtualizationModeProperty, VirtualizationMode.Recycling);
        list.SetValue(ScrollViewer.CanContentScrollProperty, true);
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Auto);
        KeyboardNavigation.SetTabNavigation(list, KeyboardNavigationMode.Once);
        list.ItemContainerStyle = new Style(typeof(ListBoxItem));
        list.ItemContainerStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        list.ItemContainerStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
        Ui.Name(list, "Running applications");
        list.IsKeyboardFocusWithinChanged += (_, _) =>
        {
            if (!list.IsKeyboardFocusWithin && !pressed && !menuOpen)
                list.Dispatcher.BeginInvoke(Flush, DispatcherPriority.Background);
        };
        SizeChanged += (_, _) => SetLayout();
    }

    public void Update(string? device, string search, string? drive, long min)
    {
        Snapshot snapshot = shell.Current;
        bool stale = Ui.IsStale(snapshot, shell.Settings.IntervalMs);
        // A missing sample may carry only the timestamp and stale status. Keep the
        // existing identities and their last values visible, with actions disabled.
        Snapshot readings = stale && snapshot.Processes.IsEmpty && previous is not null ? previous : snapshot;
        var next = (device, search, drive, min, Sort, Descending);
        bool changed = !ReferenceEquals(readings, previous) || next != previousQuery;
        bool filtersChanged = next != previousQuery;
        if (changed)
        {
            var scoped = device is null ? readings : Rows.OnDevice(readings, device);
            result = Rows.Query(scoped, device, search, drive, min, Sort, Descending);
            previous = readings;
            previousQuery = next;
        }

        string message = stale ? "Stale readings • waiting for a fresh sample. Process actions are disabled." :
            snapshot.Time == DateTimeOffset.MinValue ? "Warming up • waiting for the first sample." :
            result.Count == 0 ? "No applications match these filters." :
            snapshot.State == State.Partial || result.Any(row => row.Partial) ? "Partial readings • some metrics or GPU coverage are unavailable." :
            "Read and Write show process I/O, which can include traffic beyond disk activity.";
        if (Layout != 0 && !stale && result.Count > 0)
            message = "Additional metrics are available in application details. " + message;

        if (status.Text != message)
            status.Text = message;
        if (changed || active == stale)
        {
            active = !stale;
            if (!pressed && !menuOpen)
                ApplyRows(filtersChanged);
        }
    }

    private void SortBy(Column column)
    {
        Descending = Sort == column ? !Descending : column != Column.Name;
        Sort = column;
        UpdateHeader();
        SortChanged?.Invoke();
    }

    public void ResetSort()
    {
        Sort = Column.Vram;
        Descending = true;
        UpdateHeader();
    }

    private void UpdateHeader()
    {
        foreach (var (metric, button) in columns)
        {
            string name = metric switch { Column.Name => "Application", Column.Disk => "On disk", Column.Vram => "VRAM",
                Column.Ram => "RAM", Column.Cpu => "CPU", Column.Gpu => "GPU", _ => metric.ToString() };
            button.Content = metric == Sort ? name + (Descending ? " ↓" : " ↑") : name;
            Ui.Color(button, Control.ForegroundProperty, metric == Sort ? "Mint" : "Text");
            Ui.Name(button, metric == Sort ? $"Sort by {name}, currently {(Descending ? "descending" : "ascending")}" : $"Sort by {name}");
        }
    }

    private void SetLayout()
    {
        int next = ActualWidth >= 895 ? 0 : ActualWidth >= 665 ? 1 : 2;
        if (Layout == next)
            return;
        Layout = next;
        ConfigureColumns(header, Layout);
        foreach (var (column, button) in columns)
            button.Visibility = Visible(column, Layout) ? Visibility.Visible : Visibility.Collapsed;
        foreach (var item in items)
            item.Notify();
    }

    internal static bool Visible(Column column, int layout) => column switch
    {
        Column.Read or Column.Write => layout == 0,
        Column.Gpu or Column.Cpu or Column.Ram => layout != 2,
        _ => true
    };

    internal static void ConfigureColumns(Grid grid, int layout)
    {
        if (grid.ColumnDefinitions.Count == 0)
        {
            for (int index = 0; index < 9; index++)
                grid.ColumnDefinitions.Add(new ColumnDefinition());
        }

        var widths = new[] { Ui.Star(layout == 2 ? 1.38 : 1.05), Ui.Star(1), Ui.Pixels(layout < 2 ? 62 : 0),
            Ui.Pixels(layout < 2 ? 61 : 0), Ui.Pixels(layout < 2 ? 88 : 0), Ui.Pixels(layout == 2 ? 92 : 105),
            Ui.Pixels(layout == 0 ? 89 : 0), Ui.Pixels(layout == 0 ? 89 : 0), Ui.Pixels(52) };
        for (int index = 0; index < widths.Length; index++)
            grid.ColumnDefinitions[index].Width = widths[index];
    }

    private void Flush()
    {
        if (!pressed && !menuOpen)
            ApplyRows(false);
    }

    private void ApplyRows(bool forceOrder)
    {
        var target = new List<(AppRow Row, bool Child)>(result.Count);
        long max = result.Count > 0 ? Math.Max(1, result.Max(row => row.Vram ?? 0)) : 1;
        var validGroups = new HashSet<string>(StringComparer.Ordinal);
        foreach (AppRow row in result)
        {
            target.Add((row, false));
            if (row.Members.Count < 2)
                continue;
            validGroups.Add(row.Key);
            if (!expanded.Contains(row.Key))
                continue;
            Snapshot part = (previous ?? shell.Current) with { Processes = [.. row.Members] };
            foreach (AppRow member in Rows.Query(part, previousQuery.Device, sort: Sort, descending: Descending, group: false))
                target.Add((member, true));
        }
        if (previousQuery.Search.Length == 0 && previousQuery.Device is null && previousQuery.Drive is null &&
            previousQuery.Min == 0 && active)
        {
            expanded.IntersectWith(validGroups);
        }

        var identities = target.ToDictionary(entry => EntryKey(entry.Row, entry.Child), StringComparer.Ordinal);
        var byKey = items.ToDictionary(item => item.Key, StringComparer.Ordinal);
        for (int index = items.Count - 1; index >= 0; index--)
        {
            if (!identities.ContainsKey(items[index].Key))
                items.RemoveAt(index);
        }

        // A background re-sort waits until keyboard focus leaves the process list.
        // The focused identity and position remain stable while the user tabs to its End action.
        bool reorder = forceOrder || !list.IsKeyboardFocusWithin;
        for (int index = 0; index < target.Count; index++)
        {
            var (row, child) = target[index];
            string id = EntryKey(row, child);
            if (!byKey.TryGetValue(id, out var item))
            {
                item = new ProcessItem(this, id, row, child);
                if (reorder)
                    items.Insert(index, item);
                else
                    items.Add(item);
            }
            else if (reorder && items[index] != item)
            {
                items.Move(items.IndexOf(item), index);
            }

            item.Set(row, max, active, !child && expanded.Contains(row.Key));
        }
    }

    private static string EntryKey(AppRow row, bool child)
    {
        if (row.Members.Count != 1)
            return "group/" + row.Key;
        var identity = row.Members[0].Id;
        string kind = child ? "member" : "app";
        return $"{kind}/{row.Key}/{identity.Pid}@{identity.CreatedFileTime}";
    }

    internal void Open(ProcessItem item)
    {
        if (item.Child || item.Row.Members.Count < 2)
        {
            ShowDetails(item.Row);
            return;
        }

        // Capture focus by identity while inserting/removing adjacent member rows.
        if (!expanded.Add(item.Row.Key))
            expanded.Remove(item.Row.Key);
        ApplyRows(true);
    }

    internal void BeginEnd(ProcessItem item)
    {
        if (pressed)
            return;
        pressed = true;
        activation++;
        pressedMembers = Eligible(item.Row, item.Fresh) ? item.Row.Members.ToArray() : null;
    }

    internal void FinishEnd()
    {
        if (!pressed)
            return;
        int buttonDown = activation;
        Dispatcher.BeginInvoke(() =>
        {
            if (!pressed || buttonDown != activation)
                return;
            pressed = false;
            pressedMembers = null;
            Flush();
        }, DispatcherPriority.Input);
    }

    internal void End(ProcessItem item)
    {
        var members = pressed ? pressedMembers : Eligible(item.Row, item.Fresh) ? item.Row.Members.ToArray() : null;
        if (members is { Length: > 0 } && !Ui.IsStale(shell.Current, shell.Settings.IntervalMs))
            shell.Stop(members, false);
        FinishEnd();
    }

    private static bool Eligible(AppRow row, bool fresh) => BlockReason(row, fresh) == null;

    internal static string? BlockReason(AppRow row, bool fresh)
    {
        if (!fresh) return "Waiting for a fresh sample.";
        if (row.Members.Count == 0) return "No verified process identity is available.";
        foreach (var member in row.Members)
        {
            var reason = member.DeniedReason ??
                (member.Id.CreatedFileTime <= 0 ? "No verified process identity is available." : null);
            if (reason != null)
                return row.Members.Count == 1 ? reason : "This group includes a protected or unverified process. Expand to review individual processes.";
        }
        return null;
    }

    internal ContextMenu Actions(ProcessItem item)
    {
        var menu = new ContextMenu();
        menu.Opened += (_, _) =>
        {
            menuOpen = true;
            menu.Items.Clear();
            var shown = item.Row;
            MenuItem Add(string title, Action action)
            {
                var entry = new MenuItem { Header = title };
                entry.Click += (_, _) => action();
                menu.Items.Add(entry);
                return entry;
            }
            Add("Application details", () => ShowDetails(shown));
            if(shown.Members.Count>0 && !string.IsNullOrEmpty(shown.Members[0].Id.Image))
                Add("GPU preference…",()=>GpuPanel.Edit(shown.Members[0].Id.Image,menu.PlacementTarget));
            var stop = Add("Close gracefully…", () =>
            {
                if (!Ui.IsStale(shell.Current, shell.Settings.IntervalMs))
                    shell.Stop(shown.Members.ToArray(), true);
            });
            var reason = BlockReason(shown, item.Fresh);
            stop.IsEnabled = reason == null;
            if (reason != null)
            {
                Ui.Name(stop, "Close gracefully unavailable");
                stop.ToolTip = reason;
                System.Windows.Automation.AutomationProperties.SetHelpText(stop, reason);
            }
            var images = shown.Members.Select(member => member.Id.Image).Where(path => !string.IsNullOrWhiteSpace(path))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var location = Add("Open file location", () => shell.OpenLocation(images[0]));
            location.IsEnabled = images.Length == 1;
            if (!location.IsEnabled)
                Ui.Name(location, "One verified executable path is required.");
            Add("Refresh on-disk sizes", shell.RefreshSizes);
        };
        menu.Closed += (_, _) =>
        {
            menuOpen = false;
            Dispatcher.BeginInvoke(Flush, DispatcherPriority.Background);
        };
        return menu;
    }

    private void ShowDetails(AppRow row)
    {
        var body = new StackPanel { Margin = new Thickness(12) };
        var title = Ui.Label(row.Name, 23, weight: FontWeights.SemiBold);
        title.TextWrapping = TextWrapping.Wrap;
        body.Children.Add(title);
        foreach (var line in new[]
        {
            $"Dedicated VRAM  {Ui.Bytes(row.Vram)}     GPU  {Ui.Percent(row.Gpu)}",
            $"CPU  {Ui.Percent(row.Cpu)}     Working set  {Ui.Bytes(row.Ram)}",
            $"On disk  {Ui.Bytes(row.Disk, false)}     Read  {Ui.Rate(row.Read)}     Write  {Ui.Rate(row.Write)}",
            "Process I/O can include traffic beyond disk activity."
        })
        {
            var text = Ui.Label(line);
            text.TextWrapping = TextWrapping.Wrap;
            text.Margin = new Thickness(0, 6, 0, 0);
            body.Children.Add(text);
        }
        foreach (var member in row.Members)
        {
            body.Children.Add(new TextBlock
            {
                Text = $"{member.DisplayName}  •  PID {member.Id.Pid}\n{member.Id.Image}\n" +
                    DeviceText.Split(member,shell.Current,true)+"\n" +
                    (member.Disk is { } disk
                        ? $"{Ui.Bytes(disk.Bytes, false)}  •  {disk.Source}\n{disk.Root}\nUpdated {disk.Updated.ToLocalTime():g}"
                        : "Attributed on-disk size unavailable") +
                    (member.DeniedReason is { } reason ? $"\nEnd unavailable  •  {reason}" : ""),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 13, 0, 0)
            });
        }

        var owner = Window.GetWindow(this);
        var detail = new Window { Owner = owner, Title = "Application details", WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = Math.Clamp((owner?.ActualWidth ?? 700) - 40, 320, 600),
            Height = Math.Clamp((owner?.ActualHeight ?? 520) - 36, 240, 440), ShowInTaskbar = false,
            ResizeMode = ResizeMode.CanResizeWithGrip, FontFamily = Ui.Font };
        Ui.Color(detail, Control.BackgroundProperty, "Surface");
        Ui.Color(detail, Control.ForegroundProperty, "Text");
        var layout = new DockPanel { Margin = new Thickness(12) };
        var close = Ui.Button("Close", detail.Close);
        close.IsCancel = true;
        close.HorizontalAlignment = HorizontalAlignment.Right;
        DockPanel.SetDock(close, Dock.Bottom);
        layout.Children.Add(close);
        layout.Children.Add(Ui.Scroll(body));
        detail.Content = layout;
        detail.ShowDialog();
    }
}

internal sealed class ProcessItem(ProcessTable owner, string key, AppRow row, bool child)
{
    public ProcessTable Owner { get; } = owner;
    public string Key { get; } = key;
    public AppRow Row { get; private set; } = row;
    public bool Child { get; } = child;
    public bool Fresh { get; private set; }
    public bool Expanded { get; private set; }
    public long Max { get; private set; }
    public event Action? Updated;

    public void Set(AppRow reading, long largest, bool fresh, bool expanded)
    {
        Row = reading;
        Max = largest;
        Fresh = fresh;
        Expanded = expanded;
        Notify();
    }

    public void Notify() => Updated?.Invoke();
}

public sealed class ProcessCellRow : Border
{
    private static readonly string[] MetricNames = ["Dedicated VRAM", "GPU utilization", "CPU utilization",
        "RAM working set", "On-disk footprint", "Process read rate", "Process write rate"];
    private readonly Grid grid = new();
    private readonly TextBlock appName = Ui.Label();
    private readonly DeviceBadges badges = new();
    private readonly TextBlock chevron = Ui.Label("", 12, "Muted");
    private readonly Image image = new() { Width = 24, Height = 24, Stretch = Stretch.Uniform };
    private readonly UIElement genericIcon = Ui.Icon(Ui.GenericApp, 19, 18, "Muted");
    private readonly Button name;
    private readonly Button end;
    private readonly object endIcon;
    private readonly UIElement lockIcon = Ui.Icon(
        "M 3,7 V 5 A 4,4 0 0 1 11,5 V 7 M 2,7 H 12 Q 13,7 13,8 V 14 Q 13,15 12,15 H 2 Q 1,15 1,14 V 8 Q 1,7 2,7 Z M 7,10 V 12",
        12, 14, "Muted", 1.6);
    private readonly Meter vramBar = new(8);
    private readonly TextBlock[] values = Enumerable.Range(0, 7).Select(_ => Ui.Label()).ToArray();
    private ProcessItem? current;
    private string iconPath = "";
    private int layout = -1;

    public ProcessCellRow()
    {
        BorderThickness = new Thickness(0, 1, 0, 0);
        Ui.Color(this, BorderBrushProperty, "GridLine");
        Child = grid;
        Height = 50;
        SnapsToDevicePixels = true;
        ProcessTable.ConfigureColumns(grid, 0);

        name = Ui.Button("", () =>
        {
            if (current is { } item)
                item.Owner.Open(item);
        });
        name.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        name.Background = Brushes.Transparent;
        name.BorderBrush = Brushes.Transparent;
        name.Padding = new Thickness(2);
        name.Margin = new Thickness(0, 2, 3, 2);
        var nameContent = Ui.Grid(Ui.Pixels(13), Ui.Pixels(28), Ui.Star());
        Ui.Put(nameContent, chevron);
        var symbol = new Grid();
        symbol.Children.Add(genericIcon);
        symbol.Children.Add(image);
        Ui.Put(nameContent, symbol, 1);
        var identity = new StackPanel { Margin = new Thickness(5,0,0,0), VerticalAlignment = VerticalAlignment.Center };
        identity.Children.Add(appName);
        identity.Children.Add(badges);
        Ui.Put(nameContent, identity, 2);
        name.Content = nameContent;
        Ui.Put(grid, name);
        var vram = Ui.Grid(Ui.Auto, Ui.Star());
        Ui.Rows(vram, Ui.Auto, Ui.Auto);
        vram.VerticalAlignment = VerticalAlignment.Center;
        values[0].MinWidth = 70;
        values[0].HorizontalAlignment = HorizontalAlignment.Right;
        values[0].Margin = new Thickness(1, 0, 7, 0);
        Ui.Put(vram, values[0]);
        vramBar.VerticalAlignment = VerticalAlignment.Center;
        vramBar.Margin = new Thickness(6, 0, 10, 0);
        Ui.Put(vram, vramBar, 1);
        var allocations = Ui.Fit(badges.MemoryLine);
        allocations.Margin = new Thickness(3,1,5,0);
        Grid.SetColumnSpan(allocations,2);
        Ui.Put(vram, allocations, row:1);
        Ui.Put(grid, vram, 1);
        for (int index = 1; index < values.Length; index++)
        {
            values[index].TextAlignment = TextAlignment.Right;
            values[index].Margin = new Thickness(3, 0, 7, 0);
            Ui.Put(grid, values[index], index + 1);
        }
        end = Ui.IconButton("End application now", Ui.Close, () =>
        {
            if (current is { } item)
                item.Owner.End(item);
        }, "WarningText", 12);
        endIcon = end.Content;
        end.SetResourceReference(StyleProperty, "Pulse.ProcessButton");
        end.MinHeight = 0;
        end.Width = end.Height = 28;
        end.HorizontalAlignment = HorizontalAlignment.Center;
        end.VerticalAlignment = VerticalAlignment.Center;
        end.PreviewMouseLeftButtonDown += (_, _) =>
        {
            if (current is { } item)
                item.Owner.BeginEnd(item);
        };
        end.PreviewMouseLeftButtonUp += (_, _) => current?.Owner.FinishEnd();
        end.LostMouseCapture += (_, _) => current?.Owner.FinishEnd();
        end.PreviewKeyDown += (_, eventArgs) =>
        {
            if ((eventArgs.Key is Key.Space or Key.Enter) && current is { } item)
            {
                if (eventArgs.IsRepeat)
                    eventArgs.Handled = true;
                else
                    item.Owner.BeginEnd(item);
            }
        };
        end.PreviewKeyUp += (_, eventArgs) =>
        {
            if (eventArgs.Key is Key.Space or Key.Enter)
                current?.Owner.FinishEnd();
        };
        end.LostKeyboardFocus += (_, _) => current?.Owner.FinishEnd();
        Ui.Put(grid, end, 8);
        DataContextChanged += (_, _) => Bind();
    }

    private void Bind()
    {
        if (current is not null)
            current.Updated -= Update;
        current = DataContext as ProcessItem;
        if (current is not { } item)
            return;
        item.Updated += Update;
        ContextMenu = item.Owner.Actions(item);
        Update();
    }

    private void Update()
    {
        if (current is not { } item)
            return;
        var row = item.Row;
        if (layout != item.Owner.Layout)
        {
            layout = item.Owner.Layout;
            ProcessTable.ConfigureColumns(grid, layout);
            vramBar.Visibility = layout == 2 ? Visibility.Collapsed : Visibility.Visible;
            values[0].MinWidth = layout == 2 ? 0 : 70;
            values[0].Margin = new Thickness(1, 0, layout == 2 ? 3 : 7, 0);
            for (int index = 1; index < values.Length; index++)
                values[index].Visibility = ProcessTable.Visible((Column)(index + 1), layout) ? Visibility.Visible : Visibility.Collapsed;
        }

        bool group = !item.Child && row.Members.Count > 1;
        chevron.Text = group ? item.Expanded ? "⌄" : "›" : "";
        name.Margin = new Thickness(item.Child ? 17 : 0, 2, 3, 2);
        appName.Text = item.Child ? $"{row.Name}  ·  {row.Members[0].Id.Pid}" : row.Name;
        badges.Update(row, item.Owner.Frame, item.Owner.Device, item.Fresh, vramBar, item.Max);
        Ui.Name(name, group
            ? $"{(item.Expanded ? "Collapse" : "Expand")} {row.Name}, {row.Members.Count} processes"
            : $"Details for {appName.Text}");
        name.ToolTip = appName.Text + "\n" + badges.Description;
        values[0].Text = Ui.Bytes(row.Vram);
        values[1].Text = DeviceText.Activity(row.Gpu);
        values[2].Text = Ui.Percent(row.Cpu);
        values[3].Text = Ui.Bytes(row.Ram);
        values[4].Text = Ui.Bytes(row.Disk, false);
        values[5].Text = Ui.Rate(row.Read);
        values[6].Text = Ui.Rate(row.Write);
        for (int index = 0; index < values.Length; index++)
        {
            string reading = row.Partial && index == 0 && row.Vram is not null
                ? $"{values[index].Text}, partial coverage"
                : values[index].Text == "—" ? "unavailable" : values[index].Text;
            System.Windows.Automation.AutomationProperties.SetName(values[index], $"{MetricNames[index]} {reading}");
        }
        values[0].ToolTip = (row.Partial ? "Dedicated VRAM · partial coverage\n" : "") + badges.Description;
        values[1].ToolTip = badges.Description;
        values[4].ToolTip = row.Disk is not null ? "Attributed footprint in decimal units. Open application details for sources."
            : "No attributable on-disk footprint is available.";
        var reason = ProcessTable.BlockReason(row, item.Fresh);
        end.IsEnabled = reason == null;
        end.Content = end.IsEnabled ? endIcon : lockIcon;
        string action = group ? $"Review ending {row.Name} processes" : $"End {appName.Text} now";
        Ui.Name(end, reason == null ? action : $"End unavailable for {appName.Text}");
        System.Windows.Automation.AutomationProperties.SetHelpText(end, reason ?? "");
        if (reason != null) end.ToolTip = reason;
        var path = row.Members.FirstOrDefault()?.Id.Image ?? "";
        if (!string.Equals(path, iconPath, StringComparison.OrdinalIgnoreCase))
        {
            iconPath = path;
            image.Source = null;
            genericIcon.Visibility = Visibility.Visible;
            _ = UpdateIcon(path);
        }
    }

    private async Task UpdateIcon(string path)
    {
        var source = await ProcessIcons.Load(path);
        if (!string.Equals(path, iconPath, StringComparison.OrdinalIgnoreCase))
            return;
        image.Source = source;
        genericIcon.Visibility = source is null ? Visibility.Visible : Visibility.Collapsed;
    }
}
