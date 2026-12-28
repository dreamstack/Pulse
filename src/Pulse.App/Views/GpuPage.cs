using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pulse.App.Controls;
using Pulse.App.ViewModels;
using Pulse.Core;

namespace Pulse.App.Views;

internal sealed class GpuPage
{
    private readonly IShell shell;
    private readonly TrendHistory history;
    private readonly Grid devices = new() { Margin = new Thickness(0, 0, 0, 12) };
    private readonly Dictionary<string, DeviceCard> cards = new(StringComparer.Ordinal);
    private readonly Grid plot = Ui.Grid(Ui.Auto, Ui.Star());
    private readonly TextBlock used = Ui.Label("", 37, "Mint", FontWeights.Bold);
    private readonly TextBlock free = Ui.Label("", 17);
    private readonly TextBlock telemetry = Ui.Label("", 13, "Muted");
    private readonly TextBlock telemetryStatus = Ui.Label("", 12, "Muted");
    private readonly TextBlock modelState = Ui.Label("", 13, "Muted");
    private readonly TextBlock timeline = Ui.Label("", 11, "Muted");
    private readonly TextBlock[] ticks = Enumerable.Range(0, 5).Select(_ => Ui.Label("", 12, "Muted")).ToArray();
    private readonly TrendChart chart = new("Dedicated VRAM history in GiB", "Mint") { MinHeight = 112 };
    private readonly StackPanel modelRows = new();
    private readonly GpuPanel routing;
    private readonly GpuProcesses processes = new();
    private Model[] models = [];
    private int minutes = 5;
    private bool modelActionsAvailable;

    public FrameworkElement View { get; }

    public GpuPage(IShell shell)
    {
        this.shell = shell;
        routing=new GpuPanel(()=>(shell.Current, Ui.IsStale(shell.Current,shell.Settings.IntervalMs)));
        history = TrendHistory.For(shell);
        var layout = new StackPanel();
        layout.Children.Add(devices);
        devices.SizeChanged += (_,_)=>ArrangeDevices();
        var defaults=Ui.Card(routing); defaults.Margin=new Thickness(0,0,0,12); layout.Children.Add(defaults);
        var applications = Ui.Card(processes);
        applications.Margin = new Thickness(0,0,0,12);
        layout.Children.Add(applications);

        var graph = new Grid();
        Ui.Rows(graph, Ui.Auto, Ui.Auto, Ui.Auto);
        var title = Ui.Grid(Ui.Star(), Ui.Auto);
        Ui.Put(title, Ui.Label("VRAM history", 24, weight: FontWeights.Bold));
        var duration = new ChoiceBox<int>("VRAM history range", value => { minutes = value; Update(); }) { MinWidth = 113 };
        duration.Update([new Choice<int>(5, "Last 5 min"), new Choice<int>(1, "Last 1 min")], minutes);
        Ui.Put(title, duration, 1);
        Ui.Put(graph, title);

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, MinWidth = 163 };
        left.Children.Add(used);
        left.Children.Add(free);
        telemetry.Margin = new Thickness(0, 9, 0, 0);
        left.Children.Add(telemetry);
        Ui.Put(plot, left);
        var chartBox = Ui.Grid(Ui.Auto, Ui.Star());
        Ui.Rows(chartBox, Ui.Auto, Ui.Auto);
        var scale = new Grid { Margin = new Thickness(0, 0, 6, 0) };
        chart.Height = 184;
        for (int i=0; i<ticks.Length; i++)
        {
            var tick=ticks[i];
            tick.VerticalAlignment=VerticalAlignment.Top;
            tick.Height=18;
            tick.Margin=new Thickness(0,1.5 + (chart.Height-3)*i/(ticks.Length-1) - 9,0,-9);
            Ui.Put(scale,tick);
        }
        foreach (var tick in ticks)
            tick.HorizontalAlignment = HorizontalAlignment.Right;

        Ui.Put(chartBox, scale);
        Ui.Put(chartBox, chart, 1);
        timeline.HorizontalAlignment = HorizontalAlignment.Right;
        timeline.Margin = new Thickness(0, 4, 0, 0);
        Ui.Put(chartBox, timeline, 1, 1);
        chartBox.Margin = new Thickness(15, 10, 0, 0);
        Ui.Put(plot, chartBox, 1);
        Ui.Put(graph, plot, row: 1);
        telemetryStatus.Margin = new Thickness(0, 8, 0, 0);
        telemetryStatus.TextWrapping = TextWrapping.Wrap;
        Ui.Put(graph, telemetryStatus, row: 2);
        var graphCard = Ui.Card(graph);
        graphCard.Margin = new Thickness(0, 0, 0, 12);
        layout.Children.Add(graphCard);

        var modelsPanel = new StackPanel();
        modelsPanel.Children.Add(Ui.Label("Ollama models · all GPUs", 20, weight: FontWeights.Bold));
        modelState.Margin = new Thickness(0, 5, 0, 5);
        modelState.TextWrapping = TextWrapping.Wrap;
        modelsPanel.Children.Add(modelState);
        modelsPanel.Children.Add(modelRows);
        layout.Children.Add(Ui.Card(modelsPanel));
        View = Ui.Scroll(layout);
    }

    public void Update()
    {
        Snapshot frame = shell.Current;
        bool stale = Ui.IsStale(frame, shell.Settings.IntervalMs);
        history.Record(frame, shell.Settings.IntervalMs);
        var current = frame.Adapters.FirstOrDefault(item => item.Key == shell.DeviceKey) ?? frame.Adapters.FirstOrDefault();
        RenderDevices(frame, current);
        used.Text = Ui.Bytes(current?.Used);
        free.Text = current?.Free is long available ? Ui.Bytes(available) + " free" : "Free VRAM unavailable";
        telemetry.Text = $"{Ui.Percent(current?.Utilization)} GPU  ·  {Ui.Degrees(current?.Celsius)}  ·  {Ui.Watts(current?.Watts)}";
        telemetry.ToolTip = "Engine utilization, device temperature and power. A dash marks an unavailable reading.";
        telemetryStatus.Text = stale ? "Stale readings • waiting for a fresh sample." :
            frame.Time == DateTimeOffset.MinValue ? "Warming up • waiting for the first sample." :
            current is null ? "No graphics adapter is available." :
            $"{current.Source}  ·  " + (current.Used is null ? "Dedicated memory reading unavailable."
                : current.Shared is null ? "Shared memory unavailable." : $"Dedicated memory reported separately from {Ui.Bytes(current.Shared)} shared memory.");
        timeline.Text = $"Last {minutes} min · GiB";
        chart.Update(history.Read(ChartSource.Vram, current?.Key, TimeSpan.FromMinutes(minutes)), current?.Capacity, stale);
        for (int i = 0; i < ticks.Length; i++)
            ticks[i].Text = current?.Capacity is long capacity ? Ui.Bytes((long)(capacity * (1 - i / (double)(ticks.Length-1)))) : "";
        routing.Update(frame,stale);
        processes.Update(frame, current, stale);
        UpdateModels();
    }

    private void RenderDevices(Snapshot frame, Adapter? current)
    {
        if (!cards.Keys.SequenceEqual(frame.Adapters.Select(item => item.Key), StringComparer.Ordinal))
        {
            devices.Children.Clear();
            devices.ColumnDefinitions.Clear();
            cards.Clear();
            for (int index = 0; index < frame.Adapters.Length; index++)
            {
                var item = frame.Adapters[index];
                var device = new DeviceCard(item.Key, () =>
                {
                    shell.DeviceKey = item.Key;
                    Update();
                });
                cards.Add(item.Key, device);
                Ui.Put(devices, device.Button, index);
            }
            ArrangeDevices();
        }

        for (int index = 0; index < frame.Adapters.Length; index++)
        {
            var item = frame.Adapters[index];
            cards[item.Key].Update(item, index, item.Key == current?.Key,frame.Time,Ui.IsStale(frame,shell.Settings.IntervalMs));
        }
    }

    private void ArrangeDevices()
    {
        int count=devices.Children.Count;
        if(count==0) return;
        int columns=devices.ActualWidth>0 && devices.ActualWidth/count<234 ? 1 : count;
        if(devices.ColumnDefinitions.Count==columns && devices.RowDefinitions.Count==count/columns) return;
        devices.ColumnDefinitions.Clear();
        devices.RowDefinitions.Clear();
        for(int i=0;i<columns;i++) devices.ColumnDefinitions.Add(new ColumnDefinition { Width=Ui.Star() });
        for(int i=0;i<count/columns;i++) devices.RowDefinitions.Add(new RowDefinition { Height=Ui.Auto });
        for(int i=0;i<count;i++)
        {
            var button=(Button)devices.Children[i];
            Grid.SetColumn(button,i%columns);
            Grid.SetRow(button,i/columns);
            button.Margin=columns==1 ? new Thickness(0,i==0?0:6,0,0)
                : new Thickness(i==0?0:5,0,i+1==count?0:5,0);
        }
    }

    private void UpdateModels()
    {
        var list = shell.Running.Items.Where(item => item.Running).ToArray();
        modelState.Text = !shell.Running.Status.Ok ? shell.Running.Status.Message :
            list.Length == 0 ? "No models reported by Ollama." :
            "Provider-reported VRAM. Adapter placement and memory breakdown are unavailable.";
        bool available = shell.Running.Status.Ok;
        if (modelActionsAvailable == available && models.SequenceEqual(list))
            return;
        var prior = modelRows.Children.OfType<Grid>().ToDictionary(grid => (string)grid.Tag, StringComparer.Ordinal);
        var retained = new HashSet<string>(StringComparer.Ordinal);
        foreach (var model in list)
        {
            string key = model.Source + "\0" + model.Name;
            if (!retained.Add(key))
                continue;
            if (!prior.TryGetValue(key, out var row))
            {
                row = Ui.Grid(Ui.Star(), Ui.Auto, Ui.Auto);
                row.Tag = key;
                var label = Ui.Label(model.Name, 15);
                label.ToolTip = model.Name;
                label.Margin = new Thickness(0, 3, 7, 3);
                Ui.Put(row, label);
                Ui.Put(row, Ui.Label("", 14, weight: FontWeights.SemiBold), 1);
                var unload = Ui.Button("Unload model", () =>
                {
                    var selected = shell.Running.Items.FirstOrDefault(item => item.Source == model.Source && item.Name == model.Name && item.Running);
                    if (selected is not null && shell.Running.Status.Ok)
                        shell.Unload(selected);
                });
                unload.Margin = new Thickness(10, 3, 0, 3);
                Ui.Name(unload, $"Unload {model.Name}");
                Ui.Put(row, unload, 2);
                modelRows.Children.Add(row);
            }
            if (row.Children[1] is TextBlock bytes)
                bytes.Text = Ui.Bytes(model.Vram);
            if (row.Children[2] is Button unloadButton)
            {
                unloadButton.IsEnabled = available;
                unloadButton.ToolTip = available ? $"Unload {model.Name}" : shell.Running.Status.Message;
            }
        }
        foreach (var (key, row) in prior)
        {
            if (!retained.Contains(key))
                modelRows.Children.Remove(row);
        }
        models = list;
        modelActionsAvailable = available;
    }

    private sealed class DeviceCard
    {
        private readonly TextBlock title = Ui.Label("", 15, weight: FontWeights.Bold);
        private readonly TextBlock temp = Ui.Label("", 14);
        private readonly TextBlock capacity = Ui.Label("", 23, weight: FontWeights.Bold);
        private readonly Meter meter = new(6);
        private readonly TextBlock stats=Ui.Label("",13,"Muted",FontWeights.SemiBold);
        private readonly System.Windows.Shapes.Polyline memoryLine=new(){StrokeThickness=2};
        private readonly System.Windows.Shapes.Polyline loadLine=new(){StrokeThickness=1.3,StrokeDashArray=new DoubleCollection{3,3}};
        private readonly Queue<(DateTimeOffset time,double? memory,double? load)> series=new();
        private readonly Canvas graph=new(){Height=48,ClipToBounds=true,Margin=new Thickness(0,6,0,0)};
        public Button Button { get; }

        public DeviceCard(string key, Action select)
        {
            Button = Ui.Button("", select);
            Button.Padding = new Thickness(13, 10, 13, 12);
            Button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            Button.BorderThickness = new Thickness(1.5);
            var panel = Ui.Grid(Ui.Star(), Ui.Auto);
            Ui.Rows(panel, Ui.Auto, Ui.Auto, Ui.Auto,Ui.Auto,Ui.Auto);
            Ui.Put(panel, title);
            Ui.Put(panel, temp, 1);
            Grid.SetColumnSpan(capacity, 2);
            Ui.Put(panel, capacity, row: 1);
            meter.Margin = new Thickness(0, 6, 0, 0);
            Grid.SetColumnSpan(meter, 2);
            Ui.Put(panel, meter, row: 2);
            Grid.SetColumnSpan(stats,2);stats.Margin=new Thickness(0,5,0,0);Ui.Put(panel,stats,row:3);
            Grid.SetColumnSpan(graph,2);Ui.Put(panel,graph,row:4);
            graph.Children.Add(memoryLine);graph.Children.Add(loadLine);
            Ui.Color(loadLine,System.Windows.Shapes.Shape.StrokeProperty,"Muted");
            graph.SizeChanged+=(_,_)=>Draw();
            Button.Content = panel;
            System.Windows.Automation.AutomationProperties.SetAutomationId(Button, "Adapter_" + key);
        }

        private void Draw()
        {
            if(series.Count<2){memoryLine.Points=new();loadLine.Points=new();return;}
            var now=series.Last().time;
            PointCollection Points(bool mem)
            {
                var points=new PointCollection();
                foreach(var s in series)
                {
                    double? value=mem?s.memory:s.load;
                    if(value==null){points.Clear();continue;}
                    points.Add(new Point(graph.ActualWidth*(1-(now-s.time).TotalSeconds/60),46-44*Math.Clamp(value.Value,0,1)));
                }
                return points;
            }
            memoryLine.Points=Points(true);loadLine.Points=Points(false);
        }
        public void Update(Adapter adapter, int index, bool selected,DateTimeOffset time,bool stale)
        {
            title.Text = $"{(selected ? "●" : "○")}  GPU {index}   {DeviceText.Short(adapter.Name)}";
            title.ToolTip = adapter.Name;
            temp.Text = Ui.Degrees(adapter.Celsius);
            capacity.Text = Ui.Capacity(adapter.Used, adapter.Capacity);
            var accent = DeviceBadges.Accent(index);
            stats.Text=$"VRAM   ·   {Ui.Percent(adapter.Utilization)} GPU   ·   {Ui.Watts(adapter.Watts)}";
            graph.ToolTip="Last 60 seconds · solid VRAM · dashed GPU load";
            Ui.Color(memoryLine,System.Windows.Shapes.Shape.StrokeProperty,accent);
            if(stale) {series.Clear();memoryLine.Points=new();loadLine.Points=new();}
            else if(series.Count==0||series.Last().time!=time)
            {
                if(series.Count>0 && (time-series.Last().time).TotalSeconds>15) series.Clear();
                series.Enqueue((time,adapter.Capacity>0?adapter.Used/(double)adapter.Capacity.Value:null,adapter.Utilization/100));
                while(series.Count>1 && (time-series.Peek().time).TotalSeconds>60)series.Dequeue();
                Draw();
            }
            meter.Set(adapter.Used, adapter.Capacity, accent);
            Ui.Color(title, TextBlock.ForegroundProperty, accent);
            Ui.Color(Button, Control.BackgroundProperty, "Surface");
            Ui.Color(Button, Control.BorderBrushProperty, selected ? accent : "Border");
            Ui.Name(Button, $"GPU {index}, {adapter.Name}{(selected ? ", selected" : "")}");
        }
    }
}

