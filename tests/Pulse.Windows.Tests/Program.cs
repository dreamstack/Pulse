using Pulse.Core;
using Pulse.Windows.Telemetry;
if (args is ["runtimes"])
{
    using var sample = new WindowsSampler();
    for (int i=0;i<4;i++)
    {
        var frame=sample.Sample(default);
        if (i>0)
        {
            Console.WriteLine($"{frame.Time:O} · {frame.Processes.Length} current-session processes");
            foreach(var card in frame.Adapters)
                Console.WriteLine($"{card.Key}  {card.Name}  {card.Used/1048576.0:0.0} MiB");
            foreach(var p in LocalRuntimes.Active(frame))
            {
                var label=p.Host?.Equals("OpenWhispr",StringComparison.OrdinalIgnoreCase)==true ? "OpenWhispr" : "other or unknown host";
                Console.WriteLine($"{label} · {LocalRuntimes.Kind(p.Name)} · {string.Join(", ",frame.Adapters.Select(a=>p.Gpus.TryGetValue(a.Key,out var u) && u.Dedicated.HasValue ? $"{a.Key} {u.Dedicated.Value/1048576.0:0.0} MiB" : $"{a.Key} unknown"))}");
            }
        }
        if(i!=3) await Task.Delay(1000);
    }
    return 0;
}
return await Checks.RunAsync(typeof(Program).Assembly);
