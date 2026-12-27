using Pulse.Core;
using static Checks;

public static class BinRetentionChecks
{
    public static void Test_Bin_FullDaysAndOptIn()
    {
        var now=new DateTimeOffset(2026,12,27,10,0,0,TimeSpan.Zero);
        var rule=new BinRetention(21,now.AddDays(-25),false);
        That(!rule.Eligible(null,now) && !rule.Eligible(now.AddHours(1),now));
        That(!rule.Eligible(now.AddDays(-21).AddTicks(1),now));
        That(rule.Eligible(now.AddDays(-21).ToOffset(TimeSpan.FromHours(5.5)),now));
        That(!rule.Eligible(now.AddDays(-26),now));
        That((rule with {IncludeExisting=true}).Eligible(now.AddDays(-26),now));
        foreach(int invalid in new[]{-1,0,3651,int.MaxValue})That(!(rule with {Days=invalid}).Valid(now));
        That(!(rule with {EnabledUtc=now.AddMinutes(1)}).Valid(now));
        var dir=Directory.CreateTempSubdirectory("Bin-Test-").FullName;
        var prefs=new BinPreferences(new Profile(dir));
        That(prefs.Read(now)==null);
        That(prefs.Write(rule,now));
        Equal(rule,prefs.Read(now)!);
        That(!prefs.Write(rule with {Days=0},now));
        That(prefs.Write(null,now) && prefs.Read(now)==null);
        File.WriteAllText(Path.Combine(dir,"bin-retention.json"),"{invalid");
        That(prefs.Read(now)==null);
        File.WriteAllText(Path.Combine(dir,"bin-retention.json"),"""{"Days":1,"EnabledUtc":"2024-01-01T00:00:00Z"}""");
        That(prefs.Read(now)==null);
    }
}
