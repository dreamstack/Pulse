using Pulse.Core;
using Pulse.Windows.Files;
using static Checks;

public static class StagingChecks
{
    public static void Test_W04_StageByHandleAndRollback()
    {
        var dir=Directory.CreateTempSubdirectory("Pulse-owned-");
        var owned=Path.Combine(dir.FullName,"only.tmp");
        File.WriteAllBytes(owned,[1,2,3]);
        var fs=new WindowsFileSystem();
        That(fs.OpenFile(owned,StorageFileAccess.Recycle,out var identity).Ok);
        using(identity)
        {
            bool called=false;
            var result=RecycleGuard.Execute((WindowsFileSystem.FileLease)identity!,name=>
            {
                called=true;
                That(!File.Exists(owned) && File.Exists(name));
                That(name!=owned && Path.GetFileName(name)=="only.tmp");
                return new(State.Unsupported,"Simulate unavailable recycle.");
            },default);
            Console.WriteLine($"W04 isolated staged transfer callback={called}, result={result.State}.");
            That(called && result.State==State.Unsupported && identity!.Verify().Ok);
        }
        That(File.ReadAllBytes(owned).SequenceEqual(new byte[]{1,2,3}));
        That(!dir.EnumerateDirectories().Any());
    }
}
