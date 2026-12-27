using System.Collections.Immutable;
using System.Text.Json;
using Pulse.Core;

public static class Fixtures
{
    public static readonly DateTimeOffset Now = new(2026,1,1,12,0,0,TimeSpan.Zero);
    public static Snapshot Dashboard()
    {
        var data=Checks.Fixture("dashboard");
        var sys=data.GetProperty("system");
        var cards=data.GetProperty("adapters").EnumerateArray().Select(g=>new Adapter(
            g.S("key"),g.S("name"),g.N("capacityBytes"),g.N("usedBytes"),g.N("utilizationPercent"),g.N("temperatureC"),null,"Synthetic")).ToImmutableArray();
        var rows=data.GetProperty("processes").EnumerateArray().Select((p,i)=>new ProcessReading(
            new ProcessId(i+100,1,1,@"D:\Apps\"+p.S("name")+".exe","fixture"),p.S("name"),p.N("cpuPercent"),p.N("workingSetBytes"),null,null,
            cards.ToImmutableDictionary(c=>c.Key,c=>new Usage(p.GetProperty("dedicatedBytesByAdapter").N(c.Key),
                c==cards[0]?p.N("gpuPercentA"):null)),null,new(p.N("attributedBytes"),p.S("name"),"Fixture",Now))).ToImmutableArray();
        return new(Now,sys.N("cpuPercent"),sys.N("ramUsedBytes"),sys.N("ramCapacityBytes"),cards,rows,"Synthetic");
    }
    public static string S(this JsonElement item,string prop)=>item.GetProperty(prop).GetString()!;
    public static long N(this JsonElement item,string prop)=>item.GetProperty(prop).GetInt64();
    public static string[] Strings(this JsonElement item,string prop)=>item.GetProperty(prop).EnumerateArray().Select(v=>v.GetString()!).ToArray();
    public static FileEntry File(string id,long bytes,string category="Projects",string? name=null,string? refusal=null)
        =>new(@"D:\"+category+"\\"+(name??id+".tmp"),new(@"D:\",Source.Storage),id,bytes,bytes,Now.AddDays(-4),1,category,refusal);
    public static ScanResult Cleanup()=>new([..Checks.Fixture("cleanup").GetProperty("categories").EnumerateArray().Select(c=>
        File(c.S("id"),c.N("bytes"),c.S("name"),refusal:c.GetProperty("eligible").GetBoolean()?null:"In use"))],0,State.Success,"Complete");
    public static ScanResult Storage()=>new([..Checks.Fixture("storage").GetProperty("largestSample").EnumerateArray()
        .Select(c=>File(c.S("id"),c.N("bytes"),c.S("category"),c.S("name")))],0,State.Success,"Complete");
}
