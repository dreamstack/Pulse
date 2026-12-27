using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Pulse.Core;

namespace Pulse.App.Controls;

internal sealed class DeviceBadges : Viewbox
{
    private readonly TextBlock label = Ui.Label("", 11.5, weight: FontWeights.Bold);
    private readonly TextBlock state = Ui.Label("", 11.5, "Muted", FontWeights.SemiBold);
    private readonly Border tint = new() { CornerRadius = new CornerRadius(4) };
    private readonly System.Windows.Shapes.Path chip = Ui.Icon(
        "M 2,2 L 10,2 10,10 2,10 Z M 4,0 V 2 M 8,0 V 2 M 4,10 V 12 M 8,10 V 12 M 0,4 H 2 M 0,8 H 2 M 10,4 H 12 M 10,8 H 12",11,11,"Mint",1.2);
    private readonly Grid badge = new();
    public string Description { get; private set; } = "";
    public TextBlock MemoryLine { get; } = Ui.Label("",11.5,"Muted",FontWeights.SemiBold);
    private string? accent;

    public DeviceBadges()
    {
        Height=18;
        Margin=new Thickness(0,1,0,0);
        HorizontalAlignment=HorizontalAlignment.Left;
        StretchDirection=StretchDirection.DownOnly;
        IsHitTestVisible=false;
        var line=new StackPanel { Orientation=Orientation.Horizontal };
        var body=new StackPanel { Orientation=Orientation.Horizontal, Margin=new Thickness(5,1,5,1) };
        chip.Margin=new Thickness(0,0,4,0);
        body.Children.Add(chip);
        body.Children.Add(label);
        badge.Children.Add(tint);
        badge.Children.Add(body);
        line.Children.Add(badge);
        state.Margin=new Thickness(5,0,0,0);
        line.Children.Add(state);
        Child=line;
        System.Windows.Automation.AutomationProperties.SetAutomationId(label,"GpuEvidence");
        System.Windows.Automation.AutomationProperties.SetAutomationId(state,"GpuEvidenceState");
        System.Windows.Automation.AutomationProperties.SetAutomationId(MemoryLine,"GpuAllocationSplit");
    }

    internal static string Accent(int index) => (index % 3) switch { 0 => "Mint", 1 => "Cpu", _ => "Ram" };

    public void Update(AppRow row, Snapshot frame, string? scope, bool fresh, Meter meter, long largest)
    {
        var usage = GpuAttribution.Read(row,frame,scope);
        var active = usage.Active;
        var vram = usage.Dedicated;
        var memory = vram.Length > 0 ? vram : usage.Shared;
        string Model(DeviceUsage d)
        {
            var model = DeviceText.Short(d.Card.Name);
            return model.Length > 17 || frame.Adapters.Count(a => DeviceText.Short(a.Name)==model)>1
                ? $"GPU {d.Index}" : model;
        }
        static string Amount(long? bytes,bool partial) => (partial && bytes.HasValue ? "≥ " : "") + Ui.Bytes(bytes);
        string AmountOn(DeviceUsage d) => vram.Length>0 ? Amount(d.Vram,d.PartialVram) : Amount(d.Shared,d.PartialShared);
        var details=usage.Devices.OrderBy(d=>d.Index).Select(d =>
            $"GPU {d.Index} · {d.Card.Name}\n{Amount(d.Vram,d.PartialVram)} VRAM  ·  {Amount(d.Shared,d.PartialShared)} shared  ·  " +
            (d.Activity == null ? "Engine unavailable" : $"{d.Engine ?? "Engine"} {DeviceText.Activity(d.Activity)}" +
                (d.MissingEngine ? " (partial)" : "")));
        Description = (fresh ? $"Sample {frame.Time.ToLocalTime():T}" : "Stale · last sample") +
            "\n" + string.Join("\n",details) + "\nMemory can remain allocated while engines are idle.";
        meter.Set(vram.Select(d=>((double)d.Vram!.Value,Accent(d.Index))).ToArray(),largest);

        // Round only the inline summary. The total and tooltip include every byte.
        bool concentrated = vram.Length > 1 && row.Vram is > 0 && (decimal)vram[0].Vram!.Value / row.Vram.Value > .99m;
        bool more=memory.Length>2 && (vram.Length==0 || memory[2].Vram >= .01m*row.Vram);
        MemoryLine.Text = concentrated ? $"{Model(vram[0])}  ·  >99% of measured VRAM" :
            memory.Length == 0 ? "" :
            (vram.Length == 0 ? "Shared  " : "") +
            string.Join("   ·   ",memory.Take(2).Select(d=>$"{Model(d)}  {AmountOn(d)}")) +
            (more ? $"   +{memory.Length-2}" : "");
        MemoryLine.ToolTip=Description;
        MemoryLine.Visibility=memory.Length==0 ? Visibility.Collapsed : Visibility.Visible;

        string color = "Muted";
        label.Text="";
        state.Text="";
        if (!fresh)
        {
            state.Text="Stale sample";
        }
        else if (active.Length>0)
        {
            color=active.Length==1 ? Accent(active[0].Index) : "Text";
            label.Text=active.Length==1 ? Model(active[0]) :
                string.Join("  ·  ",active.Select(d=>$"{Model(d)} {DeviceText.Activity(d.Activity)}"));
            state.Text=active.Length==1 && active[0].Engine is { Length:>0 } engine
                ? $"Active · {engine}" : "Active";
        }
        else if (memory.Length>0)
        {
            // A tie has no unique winner. Do not choose one by enumeration order.
            var leaders=memory.TakeWhile(d=>vram.Length>0 ? d.Vram==memory[0].Vram : d.Shared==memory[0].Shared).ToArray();
            color=leaders.Length==1 ? Accent(leaders[0].Index) : "Text";
            var kind=vram.Length>0 ? "VRAM" : "Shared";
            var prefix=leaders.Length>1 ? $"Equal {kind}" : memory.Length>1 ? $"Most {kind}" : kind;
            label.Text=leaders.Length>1 ? prefix : $"{prefix} · {Model(leaders[0])}";
            state.Text=usage.Devices.Any(d=>d.MissingEngine) ? "Activity unknown" : "Idle";
        }
        else if (usage.Devices.Any(d=>d.Activity==0)) state.Text="No activity measured";

        badge.Visibility=label.Text.Length>0 ? Visibility.Visible : Visibility.Collapsed;
        Visibility=label.Text.Length>0 || state.Text.Length>0 ? Visibility.Visible : Visibility.Collapsed;
        tint.Opacity=active.Length>0 && fresh ? .21 : .09;
        if (color!=accent)
        {
            accent=color;
            Ui.Color(label,TextBlock.ForegroundProperty,color);
            Ui.Color(tint,Border.BackgroundProperty,color);
            Ui.Color(chip,System.Windows.Shapes.Shape.StrokeProperty,color);
        }
        Ui.Color(state,TextBlock.ForegroundProperty,active.Length>0 && fresh ? "Text" : "Muted");
    }
}
