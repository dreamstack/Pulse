namespace Pulse.Core;

public sealed record Route(string Mode, string[] Keys)
{
    public static Route Native => new("default", []);
    public static Route Pick(params string[] keys) => new("selected",keys);
    public static bool Nvidia(string? key) => key is {Length:43} && key.StartsWith("nvidia:",StringComparison.Ordinal)
        && Guid.TryParseExact(key[7..],"D",out _);

    public string[] Resolve(IEnumerable<Adapter> devices, bool ai)
    {
        if (Mode=="default") return [];
        var available=devices.Select(d=>d.StableId).OfType<string>()
            .Where(k=>!string.IsNullOrWhiteSpace(k) && (!ai || Nvidia(k))).ToArray();
        var requested=Mode=="all" && ai ? available : Mode=="selected" ? Keys : [];
        if(requested.Length==0 || (!ai && requested.Length!=1) ||
            requested.Distinct().Count()!=requested.Length ||
            requested.Any(k=>available.Count(x=>x==k)!=1))
            throw new InvalidOperationException("GPU missing or ambiguous. Select available devices before launching.");
        return requested;
    }
}
public sealed record Target(string File,string Backend,string? Script=null)
{
    public string Id => Backend+"|"+File.ToUpperInvariant()+"|"+Script?.ToUpperInvariant();
    public bool Ai => Backend!="Graphics";
}
public sealed class GpuRules
{
    public int Version {get;set;}=2;
    public Route Ai {get;set;}=Route.Native;
    public Route Graphics {get;set;}=Route.Native;
    public Dictionary<string,Target> Apps {get;set;}=new();
    public Dictionary<string,Route> Overrides {get;set;}=new();
    public Route Effective(Target t)=> Overrides.GetValueOrDefault(t.Id) ?? (t.Ai?Ai:Graphics);
}
