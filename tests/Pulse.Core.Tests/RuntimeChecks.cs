using Pulse.Core;
using static Checks;

public static class RuntimeChecks
{
    public static void Test_RuntimeHostIsolation()
    {
        var frame=Fixtures.Dashboard();
        var engine=frame.Processes[0] with {Name="llama-server-vulkan",Id=new(200,120,1,@"C:\App\llama-server-vulkan.exe","S-a")};
        var host=frame.Processes[1] with {Name="OpenWhispr",Id=new(100,90,1,@"C:\App\OpenWhispr.exe","S-a")};
        var parents=new Dictionary<int,int>{{200,100}};
        var data=LocalRuntimes.Link([host,engine],parents);
        Equal("OpenWhispr",data[1].Host);
        Equal(engine.Id,data[1].Id);
        var linked=frame with {Processes=data};
        var rows=Rows.Query(linked, search:"OpenWhispr");
        Equal(2,rows.Count);
        Equal(1,rows.Single(r=>r.Name.Contains("llama")).Members.Count);
        Equal(1,Rows.Query(linked,search:"llama-server").Count);
        Equal(1,LocalRuntimes.Active(linked).Count());
        foreach(var invalid in new[]{host.Id with {CreatedFileTime=125},host.Id with{Sid="S-b"},
            host.Id with{Session=2},host.Id with{Image=""},host.Id with{CreatedFileTime=0}})
            That(LocalRuntimes.Link([host with {Id=invalid},engine],parents)[1].Host==null);
        That(LocalRuntimes.Kind("sherpa-onnx-online-ws-win32-x64")=="Speech");
        That(LocalRuntimes.Kind("not-llama-server")==null);
        That(LocalRuntimes.Link([host,engine],new Dictionary<int,int>())[1].Host==null);
    }
}
