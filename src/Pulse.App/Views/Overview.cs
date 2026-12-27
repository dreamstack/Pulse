using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Pulse.App.Controls;
using Pulse.App.ViewModels;
using Pulse.Core;

namespace Pulse.App.Views;

internal sealed class Overview
{
    private readonly IShell shell;
    private readonly TrendHistory history;
    private readonly Grid content = new();
    private readonly Grid cards = Ui.Grid(Ui.Star(2.8), Ui.Star(), Ui.Star());
    private readonly Grid gpuBody = Ui.Grid(Ui.Star(0.9), Ui.Star(1.15), Ui.Auto);
    private readonly ChoiceBox<string?> summaryGpu;
    private readonly ChoiceBox<string?> gpuFilter;
    private readonly ChoiceBox<string?> driveFilter;
    private readonly ChoiceBox<long> diskFilter;
    private readonly ChoiceBox<string?> storageDrive;
    private readonly TextBlock gpuTotal = Ui.Label("", 29, weight: FontWeights.Bold);
    private readonly TextBlock gpuFree = Ui.Label("", 13, "Muted");
    private readonly Button secondGpu;
    private readonly TextBlock gpuUtil = Ui.Label("", 19, weight: FontWeights.SemiBold);
    private readonly TextBlock gpuTemp = Ui.Label("", 19, weight: FontWeights.SemiBold);
    private readonly TextBlock cpu = Ui.Label("", 25, weight: FontWeights.Bold);
    private readonly TextBlock ram = Ui.Label("", 23, weight: FontWeights.Bold);
    private readonly TrendChart gpuChart = new("VRAM history, last five minutes, in GiB", "Mint");
    private readonly TrendChart cpuChart = new("CPU history, last five minutes, in percent", "Cpu", false);
    private readonly TrendChart ramChart = new("RAM history, last five minutes, in GiB", "Ram", false);
    private readonly TextBlock storageUsed = Ui.Label();
    private readonly WrapPanel legend = new();
    private readonly Meter storageMeter = new(17);
    private readonly Button explore;
    private readonly TextBox search = new() { Width = 181 };
    private readonly ProcessTable table;
    private readonly DispatcherDebouncer searchDelay;
    private readonly Grid filterGrid = new();
    private readonly WrapPanel filters = new() { HorizontalAlignment = HorizontalAlignment.Right };
    private readonly TextBlock tableTitle = Ui.Label("Running apps", 23, weight: FontWeights.Bold);
    private readonly Button reset;
    private string? processDevice, processDrive;
    private long minimum;
    private IReadOnlyList<FileEntry>? lastIndex;
    private string? indexedDrive;
    private (string Name, long Bytes)[]? categories;
    private bool pendingIndex;
    private Volume? lastVolume;
    private bool lastPending;
    private (string Name, long Bytes)[]? lastLegend;

    public FrameworkElement View { get; }

    public Overview(IShell shell, Action<string> navigate)
    {
        this.shell = shell;
        history = TrendHistory.For(shell);
        table = new ProcessTable(shell);
        table.SortChanged += UpdateProcesses;
        searchDelay = new DispatcherDebouncer(content.Dispatcher, TimeSpan.FromMilliseconds(145), UpdateProcesses);
        summaryGpu = new ChoiceBox<string?>("GPU summary adapter", ChooseDevice)
        {
            FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 360,
            FontSize = 16, MinHeight = 30, BorderThickness = new Thickness(0)
        };
        summaryGpu.Background = System.Windows.Media.Brushes.Transparent;
        secondGpu=Ui.Button("",()=>ChooseDevice(secondGpu!.Tag as string));
        secondGpu.Padding=new Thickness(7,2,7,2);
        secondGpu.FontSize=12;
        Ui.Color(secondGpu,Control.ForegroundProperty,"Mint");
        gpuFilter = new ChoiceBox<string?>("Filter applications by GPU", value => { processDevice = value; UpdateProcesses(); })
        { Width = 137 };
        driveFilter = new ChoiceBox<string?>("Filter applications by drive", value => { processDrive = value; UpdateProcesses(); })
        { Width = 101 };
        diskFilter = new ChoiceBox<long>("Minimum on-disk size", value => { minimum = value; UpdateProcesses(); }) { Width = 91 };
        storageDrive = new ChoiceBox<string?>("Storage drive", value =>
        {
            shell.Drive = shell.Volumes.FirstOrDefault(volume => string.Equals(volume.Path, value, StringComparison.OrdinalIgnoreCase));
            Update();
        }) { Width = 150, FontWeight = FontWeights.SemiBold };
        explore = Ui.Button("Explore files  →", () => navigate("Storage"));
        Ui.Color(explore, Control.ForegroundProperty, "Mint");
        explore.Background = System.Windows.Media.Brushes.Transparent;
        explore.BorderThickness = new Thickness(0);
        explore.FontWeight = FontWeights.SemiBold;
        reset = Ui.Button("Reset", ResetFilters);
        Ui.Name(reset, "Reset application search, filters and sort");
        reset.Width = 59;

        Ui.Rows(content, Ui.Auto, Ui.Star(), Ui.Auto);
        Ui.Put(content, cards);
        var tableCard = BuildTable();
        tableCard.Margin = new Thickness(0, 13, 0, 13);
        Ui.Put(content, tableCard, row: 1);
        Ui.Put(content, BuildStorage(), row: 2);
        BuildCards();
        content.SizeChanged += (_, _) => Layout();
        var scroll = Ui.Scroll(content);
        scroll.PanningMode = PanningMode.VerticalOnly;
        scroll.SizeChanged += (_, _) =>
        {
            // ScrollViewer measures its child with infinite height. Supply a finite
            // viewport so the inner process list can virtualize its row containers.
            content.Height = Math.Max(scroll.ActualWidth < 720 ? 675 : 540, scroll.ActualHeight);
            bool shortWindow = scroll.ActualHeight < 515;
            cards.MinHeight = shortWindow ? 123 : 135;
            if (cards.Children[0] is Border gpuCard)
                gpuCard.MinHeight = cards.MinHeight;
        };
        View = scroll;
    }

    private void BuildCards()
    {
        var gpu = new Grid();
        Ui.Rows(gpu, Ui.Auto, Ui.Star());
        var selectors=Ui.Grid(Ui.Star(),Ui.Auto);
        Ui.Put(selectors,summaryGpu);
        Ui.Put(selectors,secondGpu,1);
        Ui.Put(gpu, selectors);
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(Ui.Fit(gpuTotal));
        left.Children.Add(Ui.Label("Dedicated VRAM", 12, "Muted"));
        gpuFree.Margin = new Thickness(0, 4, 0, 0);
        left.Children.Add(gpuFree);
        Ui.Put(gpuBody, left);
        var graph = ChartLayout(gpuChart, "Last 5 min · GiB");
        graph.Margin = new Thickness(10, 2, 10, 0);
        Ui.Put(gpuBody, graph, 1);
        var meters = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        meters.Children.Add(gpuUtil);
        meters.Children.Add(gpuTemp);
        Ui.Put(gpuBody, meters, 2);

        var gpuCard = Ui.Card(gpu, new Thickness(13, 8, 13, 11));
        gpuCard.MinHeight = 135;
        Ui.Put(gpu, gpuBody, row: 1);
        Ui.Put(cards, gpuCard);
        var cpuCard = SystemCard("CPU", cpu, cpuChart, "Last 5 min · %");
        cpuCard.Margin = new Thickness(12, 0, 0, 0);
        Ui.Put(cards, cpuCard, 1);
        var ramCard = SystemCard("RAM", ram, ramChart, "Last 5 min · GiB");
        ramCard.Margin = new Thickness(12, 0, 0, 0);
        Ui.Put(cards, ramCard, 2);
    }

    private static Border SystemCard(string name, TextBlock value, TrendChart chart, string range)
    {
        var card = new Grid();
        Ui.Rows(card, Ui.Auto, Ui.Auto, Ui.Star());
        Ui.Put(card, Ui.Label(name, 15, weight: FontWeights.Bold));
        Ui.Put(card, Ui.Fit(value), row: 1);
        var graph = ChartLayout(chart, range);
        graph.Margin = new Thickness(0, 5, 0, 0);
        Ui.Put(card, graph, row: 2);
        return Ui.Card(card, new Thickness(12, 10, 12, 8));
    }

    private static Grid ChartLayout(TrendChart chart, string description)
    {
        var grid = new Grid();
        Ui.Rows(grid, Ui.Star(), Ui.Auto);
        Ui.Put(grid, chart);
        var range = Ui.Label(description, 10, "Muted");
        range.HorizontalAlignment = HorizontalAlignment.Right;
        Ui.Put(grid, range, row: 1);
        return grid;
    }

    private Border BuildTable()
    {
        var layout = new Grid();
        Ui.Rows(layout, Ui.Auto, Ui.Star());

        Ui.Name(search, "Search applications");
        var searchContainer = new Grid { Margin = new Thickness(2) };
        searchContainer.Children.Add(search);
        var hint = Ui.Label("Search apps", 13, "Muted");
        hint.Margin = new Thickness(9, 0, 0, 0);
        hint.IsHitTestVisible = false;
        searchContainer.Children.Add(hint);
        search.TextChanged += (_, _) =>
        {
            hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            searchDelay.Restart();
        };
        search.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || search.Text.Length == 0)
                return;
            search.Clear();
            UpdateProcesses();
            e.Handled = true;
        };
        filterGrid.Margin = new Thickness(12, 7, 8, 6);
        Ui.Rows(filterGrid, Ui.Auto, Ui.Auto);
        filterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = Ui.Auto });
        filterGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = Ui.Star() });
        Ui.Put(filterGrid, tableTitle);
        Ui.Put(filterGrid, filters, 1);
        filters.Children.Add(searchContainer);
        foreach (FrameworkElement field in new FrameworkElement[] { driveFilter, diskFilter, gpuFilter, reset })
        {
            field.Margin = new Thickness(3, 2, 2, 2);
            filters.Children.Add(field);
        }
        Ui.Put(layout, filterGrid);
        Ui.Put(layout, table, row: 1);
        return Ui.Card(layout, new Thickness(0));
    }

    private Border BuildStorage()
    {
        var layout = Ui.Grid(Ui.Auto, Ui.Star(), Ui.Auto);
        Ui.Rows(layout, Ui.Auto, Ui.Auto, Ui.Auto, Ui.Auto);
        var heading = Ui.Label("Storage", 22, weight: FontWeights.Bold);
        Grid.SetColumnSpan(heading, 2);
        Ui.Put(layout, heading);
        Ui.Put(layout, explore, 2);
        Ui.Put(layout, storageDrive, row: 1);
        storageUsed.Margin = new Thickness(10, 0, 0, 0);
        Grid.SetColumnSpan(storageUsed, 2);
        Ui.Put(layout, storageUsed, 1, 1);
        storageMeter.Margin = new Thickness(1, 8, 1, 6);
        Grid.SetColumnSpan(storageMeter, 3);
        Ui.Put(layout, storageMeter, row: 2);
        Grid.SetColumnSpan(legend, 3);
        Ui.Put(layout, legend, row: 3);
        return Ui.Card(layout, new Thickness(12, 7, 12, 9));
    }

    private void ResetFilters()
    {
        search.Clear();
        processDevice = null;
        processDrive = null;
        minimum = 0;
        table.ResetSort();
        Update();
    }

    private void ChooseDevice(string? value)
    {
        shell.DeviceKey = value;
        Update();
    }

    private void Layout()
    {
        double width = content.ActualWidth;
        bool narrow = width < 700;
        cards.ColumnDefinitions[0].Width = Ui.Star(narrow ? 2.05 : 2.8);
        gpuBody.ColumnDefinitions[1].Width = narrow ? Ui.Pixels(0) : Ui.Star(1.15);
        if (gpuBody.Children[1] is FrameworkElement graph)
            graph.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;

        Grid.SetRow(filters, narrow ? 1 : 0);
        Grid.SetColumn(filters, narrow ? 0 : 1);
        Grid.SetColumnSpan(filters, narrow ? 2 : 1);
        filters.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        search.Width = narrow ? 133 : width > 1020 ? 192 : 159;
        tableTitle.FontSize = narrow ? 20 : 23;
        gpuTotal.FontSize = narrow ? 22 : 29;
        cpu.FontSize = narrow ? 20 : 25;
        ram.FontSize = narrow ? 17 : 23;
    }

    public void Update()
    {
        Snapshot frame = shell.Current;
        bool stale = Ui.IsStale(frame, shell.Settings.IntervalMs);
        history.Record(frame, shell.Settings.IntervalMs);
        var adapter = frame.Adapters.FirstOrDefault(item => item.Key == shell.DeviceKey) ?? frame.Adapters.FirstOrDefault();
        var devices = frame.Adapters.Select(item => new Choice<string?>(item.Key, item.Name)).ToArray();
        summaryGpu.Update(devices.Length == 0 ? [new Choice<string?>(null, "GPU unavailable")] : devices, adapter?.Key);
        summaryGpu.IsEnabled = devices.Length > 0;
        summaryGpu.ToolTip = devices.Length == 0 ? "No graphics adapter readings are available." : "GPU summary adapter";
        if (processDevice is not null && !devices.Any(item => item.Value == processDevice) && !stale)
            processDevice = null;
        gpuFilter.Update([new Choice<string?>(null, "All GPUs"), .. devices], processDevice);
        gpuFilter.IsEnabled = devices.Length > 0;
        var other=frame.Adapters.Where(a=>a.Key!=adapter?.Key).OrderByDescending(a=>a.Capacity).FirstOrDefault();
        secondGpu.Visibility=other==null || content.ActualWidth is > 0 and < 780 ? Visibility.Collapsed : Visibility.Visible;
        if(other!=null)
        {
            secondGpu.Tag=other.Key;
            var label=DeviceText.Short(other.Name);
            if(label.Length>17)label=label[..15]+"…";
            secondGpu.Content=$"{label}   {Ui.Bytes(other.Used)}";
            Ui.Name(secondGpu,$"Switch summary to {other.Name} · {Ui.Capacity(other.Used,other.Capacity)}");
        }
        gpuFilter.ToolTip = devices.Length > 0 ? "Filter applications by adapter. All GPUs may have partial coverage."
            : "No graphics adapter readings are available.";

        gpuTotal.Text = Ui.Capacity(adapter?.Used, adapter?.Capacity);
        gpuTotal.ToolTip = adapter?.Source ?? "Dedicated VRAM is unavailable.";
        gpuFree.Text = adapter?.Free is long free ? Ui.Bytes(free) + " free" : "Free VRAM unavailable";
        gpuUtil.Text = adapter?.Utilization is not null ? Ui.Percent(adapter.Utilization) + " GPU" : "— GPU";
        gpuTemp.Text = Ui.Degrees(adapter?.Celsius);
        gpuTemp.ToolTip = adapter?.Celsius is null ? "Temperature provider unavailable." : "GPU temperature in Celsius.";
        cpu.Text = Ui.Percent(frame.Cpu);
        ram.Text = Ui.Capacity(frame.RamUsed, frame.RamCapacity);
        gpuChart.Update(history.Read(ChartSource.Vram, adapter?.Key, TimeSpan.FromMinutes(5)), adapter?.Capacity, stale);
        cpuChart.Update(history.Read(ChartSource.Cpu, null, TimeSpan.FromMinutes(5)), 100, stale);
        ramChart.Update(history.Read(ChartSource.Ram, null, TimeSpan.FromMinutes(5)), frame.RamCapacity, stale);

        var drives = shell.Volumes.Select(volume => new Choice<string?>(volume.Path, VolumeName(volume))).ToArray();
        if (processDrive is not null && !drives.Any(item => item.Value == processDrive))
            processDrive = null;
        driveFilter.Update([new Choice<string?>(null, "All drives"), .. drives], processDrive);
        diskFilter.Update(
        [
            new(0, "Any size"), new(1_000_000_000, "≥ 1 GB"), new(10_000_000_000, "≥ 10 GB"),
            new(25_000_000_000, "≥ 25 GB"), new(100_000_000_000, "≥ 100 GB")
        ], minimum);
        var drive = shell.Drive;
        storageDrive.Update(drives.Length == 0 ? [new Choice<string?>(null, "No drive available")] : drives, drive?.Path);
        storageDrive.IsEnabled = drives.Length > 0;
        UpdateStorage(drive);
        UpdateProcesses();
    }

    private void UpdateProcesses()
    {
        table.Update(processDevice, search.Text.Trim(), processDrive, minimum);
        reset.IsEnabled = processDevice is not null || processDrive is not null || minimum != 0 || search.Text.Length != 0 ||
            table.Sort != Column.Vram || !table.Descending;
    }

    private static string VolumeName(Volume volume) =>
        string.IsNullOrWhiteSpace(volume.Name) || volume.Name == volume.Path ? volume.Path : $"{volume.Path.TrimEnd('\\')}  {volume.Name}";

    private void UpdateStorage(Volume? volume)
    {
        var files = shell.Index;
        if (!Equals(lastIndex, files) || indexedDrive != volume?.Path)
        {
            lastIndex = files;
            indexedDrive = volume?.Path;
            categories = null;
            pendingIndex = files.Count > 0 && volume is not null;
            if (pendingIndex)
                _ = Classify(files, volume!.Path);
        }

        if (lastVolume == volume && lastPending == pendingIndex && ReferenceEquals(categories, lastLegend))
            return;
        lastVolume = volume;
        lastPending = pendingIndex;
        lastLegend = categories;
        legend.Children.Clear();
        if (volume is not { Total: > 0, Free: >= 0 } || volume.Free > volume.Total)
        {
            storageUsed.Text = "Volume usage unavailable";
            storageMeter.Set(null, null);
            return;
        }

        long used = volume.Total - volume.Free;
        storageUsed.Text = $"{Ui.Bytes(used, false)} of {Ui.Bytes(volume.Total, false)} used";
        var segments = new List<(double, string)>();
        var display = new List<(string, long, string)>();
        long indexed = 0;
        string[] accents = ["Mint", "Cpu", "Ram"];
        if (categories is not null)
        {
            foreach (var item in categories.Take(accents.Length))
            {
                if (item.Bytes > used - indexed)
                    break;
                string accent = accents[display.Count];
                display.Add((item.Name, item.Bytes, accent));
                indexed += item.Bytes;
            }
        }

        if (used > indexed)
            display.Add((display.Count == 0 ? "Used" : "Other used", used - indexed, display.Count == 0 ? "Mint" : "Muted"));
        display.Add(("Free", volume.Free, "Border"));
        foreach (var (label, bytes, brush) in display)
        {
            segments.Add((bytes, brush));
            var caption = Ui.Label($"{label}  {Ui.Bytes(bytes, false)}", 12, "Muted");
            caption.Margin = new Thickness(5, 0, 17, 1);
            var key = new StackPanel { Orientation = Orientation.Horizontal };
            key.Children.Add(Ui.Label("●", 11, brush == "Border" ? "Muted" : brush));
            key.Children.Add(caption);
            legend.Children.Add(key);
        }
        storageMeter.Set(segments, volume.Total);
        storageMeter.ToolTip = "Volume allocation. Named categories use the latest indexed allocated bytes.";
    }

    private async Task Classify(IReadOnlyList<FileEntry> files, string root)
    {
        var result = await Task.Run(() => Summarize(files, root));
        if (!Equals(files, lastIndex) || indexedDrive != root)
            return;
        categories = result;
        pendingIndex = false;
        UpdateStorage(shell.Drive);
    }

    private static (string Name, long Bytes)[] Summarize(IReadOnlyList<FileEntry> files, string root)
    {
        string prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var totals = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            if (file.Allocated is not > 0 || !file.Path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrEmpty(file.FileId) || !seen.Add(file.FileId))
                continue;
            string name = string.IsNullOrWhiteSpace(file.Category) ? "Unclassified" : file.Category;
            totals.TryGetValue(name, out long prior);
            totals[name] = prior <= long.MaxValue - file.Allocated.Value ? prior + file.Allocated.Value : long.MaxValue;
        }
        return totals.OrderByDescending(item => item.Value).ThenBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
            .Select(item => (item.Key, item.Value)).ToArray();
    }
}
