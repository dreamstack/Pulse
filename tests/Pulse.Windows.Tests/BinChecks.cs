using Pulse.Core;
using Pulse.Windows.Files;
using static Checks;

public static class BinChecks
{
    public static async Task Test_Bin_ReadOnlyShell()
    {
        var bin=new WindowsBin();
        var totals=await bin.ReadAsync();
        That(totals is {Bytes:>=0,Items:>=0});
        var check=await WindowsBin.ProbeAsync();
        Console.WriteLine($"Recycle Bin read only: {totals!.Items} items, {totals.Bytes} bytes. Shell children {check.Reviewed}, unverifiable {check.Skipped}, removed {check.Removed}, complete {check.Complete}.");
        That(check.Complete && check.Removed==0);
    }

    public static void Test_Bin_RejectLocationAgeAndCancellation()
    {
        const string sid="S-1-5-21-100-200-300-400";
        var path=@"D:\$Recycle.Bin\"+sid+@"\$R000123.tmp";
        That(WindowsBin.OwnedPath(path,sid));
        foreach(var other in new[]{path.Replace(sid,sid+"1"),path.Replace("$R000","$I000"),
            path.Replace("$R000",@"old\$R000"),@"D:\Data\$R123",path+":ads",path+@"\child",path+@"\..\other"})
            That(!WindowsBin.OwnedPath(other,sid));
        var now=new DateTimeOffset(2026,11,2,12,30,0,TimeSpan.Zero);
        var rule=new BinRetention(7,now.AddDays(-20),false);
        var old=now.AddDays(-7);
        int calls=0;
        bool Remove(){calls++;return true;}
        That(!WindowsBin.Commit(rule,now,old,old.AddTicks(1),default,Remove));
        That(!WindowsBin.Commit(rule,now,old,old,new CancellationToken(true),Remove));
        That(!WindowsBin.Commit(rule,now,now,now,default,Remove));
        Equal(0,calls);
        That(WindowsBin.Commit(rule,now,old,old,default,Remove));
        Equal(1,calls);
    }
}
