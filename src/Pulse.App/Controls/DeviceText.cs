using Pulse.Core;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Pulse.App.Controls;

internal static class DeviceText
{
    internal static string Activity(double? percent) =>
        percent is > 0 and < 0.05 ? "<0.1%" : Ui.Percent(percent);

    internal static string Short(string name)
    {
        var cleaned = name.Replace("NVIDIA ","").Replace("GeForce ","").Replace(" Blackwell Workstation Edition","")
            .Replace(" Laptop GPU","").Replace("AMD Radeon(TM) Graphics","Radeon").Replace("RTX PRO ","PRO ");
        return cleaned;
    }

    public static string Split(ProcessReading p,Snapshot frame,bool includeShared=false)
    {
        var rows = new List<string>();
        foreach (var a in frame.Adapters)
        {
            var u = p.Gpus.GetValueOrDefault(a.Key);
            var dedicated=Rows.ValidMemory(u?.Dedicated);
            var shared=Rows.ValidMemory(u?.Shared);
            if(!includeShared && dedicated==null) continue;
            rows.Add(Short(a.Name)+"  "+Ui.Bytes(dedicated)+(includeShared ? $" dedicated  ·  {Ui.Bytes(shared)} shared  ·  {u?.Engine ?? "GPU"} {Activity(u?.Percent)}" : ""));
        }
        return rows.Count==0 ? "VRAM unavailable" : string.Join(includeShared?"\n":"    /    ",rows);
    }
}

// Operating-system process observations are kept separate from provider model IDs.
// In particular no process-derived row can be passed to the Ollama unload operation.
internal sealed class RuntimePanel : StackPanel
{
    private readonly StackPanel rows=new();
    private string? previous;
    public RuntimePanel()
    {
        Visibility=Visibility.Collapsed;
        Children.Add(Ui.Label("Local AI processes",18,weight:FontWeights.SemiBold));
        var help=Ui.Label("Live Windows counters by GPU. Memory belongs to the process. The model name and weight size may be unavailable.",12,"Muted");
        help.TextWrapping=TextWrapping.Wrap;
        help.Margin=new(0,3,0,6);
        Children.Add(help);
        var list=Ui.Scroll(rows);
        list.MaxHeight=178;
        Children.Add(list);
    }

    public void Update(Snapshot frame)
    {
        var lines=LocalRuntimes.Active(frame).Select(p=>(
            Name:$"{p.DisplayName}   ·   {LocalRuntimes.Kind(p.Name)}   ·   PID {p.Id.Pid}",
            Bytes:DeviceText.Split(p,frame),
            Usage:$"RAM {Ui.Bytes(p.WorkingSet)}    ·    CPU {Ui.Percent(p.Cpu)}")).ToArray();
        var key=string.Join("\n",lines);
        if(key==previous)return;
        previous=key;
        Visibility=lines.Length==0 ? Visibility.Collapsed : Visibility.Visible;
        rows.Children.Clear();
        foreach(var line in lines)
        {
            var title=Ui.Label(line.Name,14,weight:FontWeights.SemiBold);
            title.TextWrapping=TextWrapping.Wrap;
            title.Margin=new(0,5,0,2);
            rows.Children.Add(title);
            var value=Ui.Label("VRAM   "+line.Bytes,13,"Mint");
            value.TextWrapping=TextWrapping.Wrap;
            rows.Children.Add(value);
            var usage=Ui.Label(line.Usage,12,"Muted");
            usage.Margin=new(0,1,0,6);
            rows.Children.Add(usage);
            rows.Children.Add(Ui.Rule());
        }
    }
}
