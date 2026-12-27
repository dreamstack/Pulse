using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Pulse.Core;
using Pulse.Integrations;
using Pulse.Storage;
using Pulse.Windows.Files;
using static Checks;

public static class IntegrationChecks
{
    public static async Task Test_W06_LoopbackAndLibrary()
    {
        const string model="""{"models":[{"name":"test:1","size_vram":134}]}""";
        using var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        using var lifetime=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        int port=((IPEndPoint)server.LocalEndpoint).Port;
        async Task Respond(string path,string body,int status=200,bool timeout=false)
        {
            using var client=await server.AcceptTcpClientAsync(lifetime.Token);
            await using var stream=client.GetStream();
            using var reader=new StreamReader(stream,Encoding.ASCII,false,1024,true);
            That((await reader.ReadLineAsync(lifetime.Token))!.StartsWith(path+" "));
            int length=0;
            while(await reader.ReadLineAsync(lifetime.Token) is {Length:>0} header)
            {
                if(header.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase))length=int.Parse(header.Split(':')[1]);
                if(header.Contains("chunked"))length=-1;
            }
            if(path.StartsWith("POST"))
            {
                var buffer=new StringBuilder();
                bool chunked=length<0;
                do
                {
                    if(chunked)length=Convert.ToInt32(await reader.ReadLineAsync(lifetime.Token),16);
                    if(length==0) break;
                    var block=new char[length];
                    Equal(length,await reader.ReadBlockAsync(block,lifetime.Token));
                    buffer.Append(block);
                    if(chunked)await reader.ReadLineAsync(lifetime.Token);
                }while(chunked);
                using var json=JsonDocument.Parse(buffer.ToString());
                var request=json.RootElement;
                Equal("test:1",request.GetProperty("model").GetString());Equal(3,request.EnumerateObject().Count());
                Equal(0,request.GetProperty("keep_alive").GetInt32());That(!request.GetProperty("stream").GetBoolean());
            }
            if(timeout) {await Task.Delay(500);return;}
            var reply=$"HTTP/1.1 {status} Status\r\nConnection: close\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\n"+
                (status==302?$"Location: http://127.0.0.1:{port}/must-not-follow\r\n":"")+"\r\n"+body;
            await stream.WriteAsync(Encoding.UTF8.GetBytes(reply),lifetime.Token);
        }
        async Task Replies()
        {
            await Respond("GET /api/ps",model);
            await Respond("POST /api/generate","{}");
            await Respond("GET /api/ps","{\"models\":[]}");
            await Respond("GET /api/ps","{}",503);
            await Respond("GET /api/ps","{}",302);
            await Respond("GET /api/ps","{}",timeout:true);
        }
        var stub=Replies();
        using var local=new Ollama(port);
        var result=await local.UnloadAsync("test:1",default);
        if(stub.IsFaulted)await stub;
        That(result.Ok);
        Equal(State.Busy,(await local.ListAsync(default)).Status.State);
        Equal(State.Denied,(await local.ListAsync(default)).Status.State);
        using var brief=new Ollama(port,TimeSpan.FromMilliseconds(120));
        Equal(State.Unknown,(await brief.ListAsync(default)).Status.State);
        await stub;
        var dir=Directory.CreateTempSubdirectory("Pulse-Models-");
        File.WriteAllBytes(Path.Combine(dir.FullName,"item.gguf"),[1,2,3]);
        var scan=await new StorageScanner(new WindowsFileSystem()).ScanAsync(new([new(dir.FullName,Source.Model)],TimeSpan.Zero,[],[]),null,default);
        var asset=Catalog.Identify(scan.Files,"ComfyUI",DateTimeOffset.Now).Single();
        Equal(3L,asset.Bytes);That(!asset.Running && !scan.Files[0].Eligible);
    }
    public static async Task Test_H01_H02_BoundedGraphics()
    {
        if(!File.Exists(Path.Combine(Environment.SystemDirectory,"nvidia-smi.exe")) ||
          Pulse.Windows.Gpu.DxgiAdapters.Enumerate().Count(g=>g.Vendor==0x10DE && g.Pci!=null)<2) throw new Blocked("Two mapped NVIDIA GPUs and nvidia-smi required.");
        await Pulse.Windows.Tests.Telemetry.HardwareProbe.RunAsync();
    }
    public static async Task Test_H03_ReadOnly()
    {
        using var local=new Ollama();
        var actual=await local.ListAsync(default);
        if(!actual.Status.Ok){throw new Blocked($"H03 Local server {actual.Status.State}");}
        using var independent=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseProxy=false}){Timeout=TimeSpan.FromSeconds(3)};
        using var json=JsonDocument.Parse(await independent.GetStringAsync("http://127.0.0.1:11434/api/ps"));
        var listed=json.RootElement.GetProperty("models").EnumerateArray().Select(m=>m.GetProperty("name").GetString()).Order();
        That(listed.SequenceEqual(actual.Items.Select(m=>m.Name).Order()));
        Console.WriteLine($"H03 Two GET lists agreed on {actual.Items.Length} local models.");
    }
    public static void Test_W07_Inventory()
    {
        var apps=Inventory.Read();
        That(apps.Length>0);
        Console.WriteLine($"W07 Read {apps.Length} registrations without executing any command.");
        Installation[] test=[new("Shared",null,@"C:\Program Files",100),new("Vendor",null,@"C:\Program Files\Sample",900)];
        That(Inventory.Lookup(@"C:\Program Files\Other\x.exe",test,DateTimeOffset.Now)==null);
        Equal(900L,Inventory.Lookup(@"C:\Program Files\Sample\x.exe",test,DateTimeOffset.Now)!.Bytes);
        var fake=new Fake();
        That(DesktopPolicy.Apps(fake).Ok && DesktopPolicy.Startup(fake,true).Ok && fake.Startup && fake.Requests==1);
    }
    sealed class Fake:IDesktop
    {
        public int Requests;
        public bool Startup{get;private set;}
        public Outcome SetStartup(bool enabled){Startup=enabled;return new(State.Success,"");}
        public Outcome InstalledApps(){Requests++;return new(State.Success,"");}
        public Outcome Folder(string p)=>throw new InvalidOperationException();
    }
}


