using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Pulse.Core;

namespace Pulse.App.Controls;

internal sealed class GpuProcesses : StackPanel
{
    private readonly TextBlock title = Ui.Label("", 19, weight: FontWeights.Bold);
    private readonly TextBlock status = Ui.Label("", 12, "Muted");
    private readonly CheckBox busy = new() { Content = "Active engines only", VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel rows = new();
    private readonly ScrollViewer viewport;
    private readonly Grid header = Columns();
    private Snapshot? last;
    private Adapter? device;
    private bool stale;

    public GpuProcesses()
    {
        var heading = Ui.Grid(Ui.Star(), Ui.Auto);
        Ui.Put(heading, title);
        Ui.Put(heading, busy, 1);
        busy.ToolTip = "Show only processes with measured engine activity above zero in this sample.";
        busy.Checked += (_, _) => Render(true);
        busy.Unchecked += (_, _) => Render(true);
        AutomationProperties.SetAutomationId(title, "GpuProcessTitle");
        AutomationProperties.SetAutomationId(rows, "GpuProcesses");
        Children.Add(heading);
        status.TextWrapping = TextWrapping.Wrap;
        status.Margin = new Thickness(0, 3, 0, 6);
        Children.Add(status);
        string[] captions = ["Application / executable", "PID", "VRAM", "Shared", "Active GPU ▾"];
        for (int i = 0; i < captions.Length; i++)
        {
            var label = Ui.Label(captions[i], 12, "Muted", FontWeights.SemiBold);
            if (i > 0) label.TextAlignment = TextAlignment.Right;
            Ui.Put(header, label, i);
        }
        header.Margin = new Thickness(0, 3, 0, 5);
        Children.Add(header);
        viewport = Ui.Scroll(rows);
        viewport.MaxHeight = 222;
        viewport.ScrollChanged += (_, _) =>
        {
            var scrollbar = viewport.ComputedVerticalScrollBarVisibility == Visibility.Visible ? Math.Max(0, viewport.ActualWidth - viewport.ViewportWidth) : 0;
            header.Margin = new Thickness(0, 3, scrollbar, 5);
        };
        Children.Add(viewport);
    }

    private static Grid Columns() => Ui.Grid(Ui.Star(), Ui.Pixels(58), Ui.Pixels(93), Ui.Pixels(90), Ui.Pixels(120));

    public void Update(Snapshot frame, Adapter? current, bool expired)
    {
        if (ReferenceEquals(frame, last) && current == device && stale == expired) return;
        var changed = device?.Key != current?.Key;
        last = frame;
        device = current;
        stale = expired;
        Render(changed);
    }

    private void Render(bool reset)
    {
        if (reset) viewport.ScrollToTop();
        if (last == null || device == null || stale)
        {
            title.Text = "GPU applications";
            status.Text = stale ? "Waiting for fresh GPU readings." : "Waiting for a graphics adapter.";
            rows.Children.Clear();
            header.Visibility = Visibility.Collapsed;
            return;
        }
        var index = last.Adapters.IndexOf(device);
        var accent = DeviceBadges.Accent(index);
        var active = busy.IsChecked == true;
        var scoped = Rows.OnDevice(last, device.Key, active);
        var data = Rows.Query(scoped, device.Key, sort: active ? Column.Gpu : Column.Vram, group: false)
            .OrderByDescending(row=>row.Gpu > 0).ToList();
        int working=data.Count(row=>row.Gpu>0);
        int unknown=data.Count(row=>row.Gpu==null);
        title.Text = $"GPU {index}   ·   {DeviceText.Short(device.Name)}   /   {data.Count} {(data.Count == 1 ? "process" : "processes")}";
        Ui.Color(title, TextBlock.ForegroundProperty, accent);
        title.ToolTip = device.Name;
        var observed = last.Processes.Select(p => p.Gpus.GetValueOrDefault(device.Key)).ToArray();
        var available = observed.Any(u => Rows.ValidPercent(u?.Percent) != null ||
            (!active && (Rows.ValidMemory(u?.Dedicated) != null || Rows.ValidMemory(u?.Shared) != null)));
        status.Text = data.Count == 0
            ? !available ? "Windows has no matching process counters for this GPU yet."
              : active ? "No engine activity measured in this sample." : "No process memory or activity measured on this GPU."
            : $"{working} active" + (active ? "" : $"   ·   {data.Count-working-unknown} holding memory at 0%   ·   {unknown} activity unknown")
                + $"  ·  {last.Time.ToLocalTime():T}";
        header.Visibility = data.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        while (rows.Children.Count > data.Count) rows.Children.RemoveAt(rows.Children.Count - 1);
        for (int i = 0; i < data.Count; i++)
        {
            if (rows.Children.Count == i) rows.Children.Add(new ProcessLine());
            ((ProcessLine)rows.Children[i]).Show(data[i].Members[0], device.Key, accent);
        }
    }

    private sealed class ProcessLine : Border
    {
        private readonly TextBlock name = Ui.Label("", 14, weight: FontWeights.SemiBold);
        private readonly TextBlock file = Ui.Label("", 11, "Muted");
        private readonly TextBlock pid = Ui.Label("", 13, "Muted");
        private readonly TextBlock vram = Ui.Label("", 14, weight: FontWeights.Bold);
        private readonly TextBlock shared = Ui.Label("", 13);
        private readonly TextBlock load = Ui.Label("", 13, weight: FontWeights.Bold);
        private readonly TextBlock kind = Ui.Label("", 11, "Muted", FontWeights.SemiBold);
        private readonly Meter bar = new(4);

        public ProcessLine()
        {
            ContextMenu = new ContextMenu();
            ContextMenu.Opened += (_,_)=>{
                var menu=ContextMenu!;
                menu.Items.Clear();
                var image=Tag as string;
                var action=new MenuItem{Header="GPU preference…",IsEnabled=!string.IsNullOrEmpty(image)};
                action.Click+=(_,_)=>GpuPanel.Edit(image!,this);
                menu.Items.Add(action);
            };
            Height = 44;
            BorderThickness = new Thickness(0,1,0,0);
            Ui.Color(this, BorderBrushProperty, "GridLine");
            var line = Columns();
            var identity = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            identity.Children.Add(name);
            identity.Children.Add(file);
            Ui.Put(line, identity);
            foreach (var metric in new[] { pid, vram, shared, load }) metric.TextAlignment = TextAlignment.Right;
            Ui.Put(line, pid, 1);
            Ui.Put(line, vram, 2);
            Ui.Put(line, shared, 3);
            var engine = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(13,0,0,0) };
            kind.TextAlignment = TextAlignment.Right;
            engine.Children.Add(kind);
            engine.Children.Add(load);
            bar.Margin = new Thickness(0,3,0,0);
            engine.Children.Add(bar);
            Ui.Put(line, engine, 4);
            engine.Cursor=System.Windows.Input.Cursors.Hand;
            engine.MouseLeftButtonUp+=(_,e)=>{
                if(Tag is string fileName && fileName.Length>0){GpuPanel.Edit(fileName,this);e.Handled=true;}
            };
            Child = line;
        }

        public void Show(ProcessReading p, string key, string accent)
        {
            Tag=p.Id.Image;
            var u = p.Gpus[key];
            var percent = Rows.ValidPercent(u.Percent);
            name.Text = p.DisplayName;
            file.Text = string.IsNullOrEmpty(p.Id.Image) ? "Executable unavailable" : System.IO.Path.GetFileName(p.Id.Image);
            pid.Text = p.Id.Pid.ToString();
            vram.Text = Ui.Bytes(Rows.ValidMemory(u.Dedicated));
            shared.Text = Ui.Bytes(Rows.ValidMemory(u.Shared));
            load.Text = DeviceText.Activity(percent);
            kind.Text = percent == null ? "No engine data" : percent == 0 ? "Idle" :
                string.IsNullOrEmpty(u.Engine) ? "Active" : "Active · " + u.Engine;
            if(percent>0)kind.Text=GpuPanel.ActiveLabel(p,key)+" ▾";
            Ui.Color(kind,TextBlock.ForegroundProperty,percent>0 ? accent : "Muted");
            bar.Visibility=percent>0 ? Visibility.Visible : Visibility.Collapsed;
            Ui.Color(vram, TextBlock.ForegroundProperty, accent);
            bar.Set(percent, 100, accent);
            AutomationProperties.SetAutomationId(name, "GpuProcess_" + pid.Text);
            ToolTip = $"{p.DisplayName}  ·  PID {pid.Text}\n{p.Id.Image}\nActive GPU: {GpuPanel.Observed(p)}\nDedicated {vram.Text}  ·  Shared {shared.Text}  ·  {kind.Text}  {load.Text}";
        }
    }
}
