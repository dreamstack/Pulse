using Pulse.Windows.Files;
using Pulse.Core;
using static Checks;

public static class HandoffChecks
{
    public static void Test_W05_ReplaceAtShellHandoff()
    {
        var dir=Directory.CreateTempSubdirectory("Pulse-swap-");
        var original=Path.Combine(dir.FullName,"reviewed.tmp");
        File.WriteAllBytes(original,[1]);
        var fs=new WindowsFileSystem();
        That(fs.OpenFile(original,StorageFileAccess.Recycle,out var file).Ok);
        string? staged=null;
        using(file)
        {
            var result=RecycleGuard.Execute((WindowsFileSystem.FileLease)file!,path=>
            {
                staged=path;
                File.WriteAllBytes(original,[2]);
                That(File.Exists(path) && File.ReadAllBytes(original)[0]==2);
                bool denied=false;
                try { using var attempt=File.Create(Path.Combine(Path.GetDirectoryName(path)!,"intruder.tmp")); }
                catch(UnauthorizedAccessException){denied=true;}
                That(denied);
                return new(State.Unsupported,"Injected rejection");
            },default);
            Equal(State.Unknown,result.State);
            That(result.Message.Contains("Recovery required"));
        }
        That(File.ReadAllBytes(original)[0]==2 && File.ReadAllBytes(staged!)[0]==1);
    }
}
