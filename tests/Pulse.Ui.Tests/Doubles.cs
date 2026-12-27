using Pulse.Core;
using Pulse.Integrations;
using System.Collections.Immutable;
namespace Pulse.Ui.Tests;

sealed class Doubles : IStorageScanner,IFileActions,IModelProvider,IDesktop,IProcessActions,IRecycleBin
{
    public BinTotals? Bin=new(3_620_000_000,42);
    public int BinOpens,BinChecks;
    public Outcome Open(){BinOpens++;return new(State.Success,"Opened fixture");}
    public Task<BinTotals?> ReadAsync()=>Task.FromResult(Bin);
    public Task<BinCheck> ExpireAsync(BinRetention rule,CancellationToken token)
    {
        BinChecks++;
        return Task.FromResult(new BinCheck(3,0,1,true));
    }
    public ScanResult Temp=Fixtures.Cleanup();
    public int Recycles;
    public bool Startup=>false;
    public Outcome SetStartup(bool enabled)=>new(State.Denied,"Disabled in tests");
    public Outcome InstalledApps()=>throw new InvalidOperationException();
    public Outcome Folder(string path)=>throw new InvalidOperationException();
    public ProcessId? Captured;
    public Task<Outcome> StopAsync(ProcessId id,bool graceful,CancellationToken token)
    {
        Checks.That(id.Sid=="fixture");
        Captured=id;
        return Task.FromResult(new Outcome(State.Success,"Simulated stop"));
    }
    public Task<Outcome> UnloadAsync(string name,CancellationToken token)=>throw new InvalidOperationException();
    public Task<ModelList> ListAsync(CancellationToken token)=>Task.FromResult(new ModelList([],new(State.Unknown,"Provider unavailable")));
    public IStorageScanner? StorageScanner;
    public Task<ScanResult> ScanAsync(ScanOptions options,IProgress<ScanProgress>? progress,CancellationToken token)
        =>StorageScanner!=null && options.Roots.SingleOrDefault(r=>r.Source==Source.Storage)!=null
            ? StorageScanner.ScanAsync(options,progress,token) : Task.FromResult(Temp);
    public Task<IReadOnlyList<IReadOnlyList<FileEntry>>> DuplicatesAsync(IEnumerable<FileEntry> f,CancellationToken token)=>throw new InvalidOperationException();
    public Task<Outcome> MoveAsync(FileEntry f,string directory,ScanOptions options,CancellationToken token)=>throw new InvalidOperationException();
    public Task<IReadOnlyList<FileOutcome>> RecycleAsync(ImmutableArray<FileEntry> files,ScanOptions o,CancellationToken token)
    {
        Checks.That(files.All(f=>Temp.Files.Contains(f)&&f.Eligible) && files.Length==2);
        Recycles++;
        Temp=Temp with {Files=[..Temp.Files.Except(files)]};
        return Task.FromResult<IReadOnlyList<FileOutcome>>(files.Select(f=>new FileOutcome(f,new(State.Success,"Simulated"))).ToArray());
    }
}

