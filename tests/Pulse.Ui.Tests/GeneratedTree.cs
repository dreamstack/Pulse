using Pulse.Core;
namespace Pulse.Ui.Tests;
internal sealed class GeneratedTree : IStorageFileSystem,IStorageDirectory
{
    public string Path=>@"D:\Generated";
    public string Id=>"generated";
    public Outcome OpenDirectory(string p,out IStorageDirectory? directory) {directory=this;return new(State.Success,"");}
    public Outcome Inspect(IStorageDirectory d,string name,out StorageFileMetadata? metadata)
    {metadata=new(name,1,1,Fixtures.Now,1,0);return new(State.Success,"");}
    public Outcome OpenFile(string p,StorageFileAccess access,out IStorageFile? f)=>throw new InvalidOperationException();
    public string? ProtectionReason(Root r,string p)=>null;
    public string? WorkloadReason(Source s)=>null;
    public void Dispose(){}
    public readonly TaskCompletionSource Started=new(TaskCreationOptions.RunContinuationsAsynchronously);
    public IEnumerable<StorageChild> Enumerate()
    {
        for(int i=0;i<100000;i++)
        {
            if(i==1234) Started.TrySetResult();
            if(i%500==0) Thread.Sleep(2);
            yield return new(i+".tmp",0);
        }
    }
}
