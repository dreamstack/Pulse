using Pulse.Core;
using Pulse.Integrations;
using System.Text.Json;
using static Checks;

public static class AssistantChecks
{
    sealed class LocalStub:HttpMessageHandler
    {
        public int Posts;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r,CancellationToken token)
        {
            var url=r.RequestUri!;
            Equal("127.0.0.1",url.Host);
            That(url.Port==11434||url.Port==1234);
            if(r.Method==HttpMethod.Post)
            {
                Posts++;
                using var body=JsonDocument.Parse(await r.Content!.ReadAsStringAsync(token));
                var msgs=body.RootElement.GetProperty("messages");
                Equal(4,msgs.GetArrayLength());
                That(msgs[3].GetProperty("content").GetString()!.Contains("sample"));
            }
            return new(){Content=new StringContent(url.AbsolutePath switch
            {
                "/api/tags"=>"""{"models":[{"name":"model"},{"name":"cloud:test"},{"name":"hosted","remote_host":"remote"}]}""",
                "/api/v1/models"=>"""{"models":[{"type":"llm","key":"modelB"},{"type":"embedding","key":"vector"}]}""",
                "/api/chat"=>"""{"message":{"content":"one"}}""",
                "/v1/chat/completions"=>"""{"choices":[{"message":{"content":"two"}}]}""",
                _=>throw new Exception("unexpected path")
            })};
        }
    }
    public static async Task Test_Assistant_Client()
    {
        var handler=new LocalStub();
        using var client=new AssistantClient(handler);
        var options=await client.DiscoverAsync(default);
        Equal(0,handler.Posts);
        var local=options.Where(x=>x.Provider is ChatProvider.Ollama or ChatProvider.LmStudio).ToArray();
        Equal(2,local.Length);
        foreach(var option in local)
        {
            var result=await client.AskAsync(new(option,"Question","sample",[new("old","reply")]),default);
            That(result.Success);
            Equal(option.Provider==ChatProvider.Ollama?"one":"two",result.Text);
        }
        foreach(var choice in options.Where(x=>x.Handoff))
            That(!(await client.AskAsync(new(choice,"question","",[]),default)).Success);
        Equal(2,handler.Posts);
        var s=CodexChat.Parse("{\"type\":\"item.completed\",\"item\":{\"type\":\"agent_message\",\"text\":\"test\"}}\n{\"type\":\"turn.completed\"}",0);
        That(s.Success && s.Text=="test");
        That(!CodexChat.Parse("{}",1).Success);
    }
    public static void Test_Assistant_Allowlist()
    {
        var id=new ProcessId(23,2,0,@"D:\Private\secret.exe","Private");
        var frame=new Snapshot(DateTimeOffset.UtcNow,12,1,2,
            [new("key","GPU",200,80,12,62,null,"Private")],
            [new(id,"App",2,3,null,null,System.Collections.Immutable.ImmutableDictionary<string,Usage>.Empty.Add("key",new(8,0)))],"Private");
        var text=DiagnosticBrief.Build(frame,new([new("LLM","Ollama",true,100,12,"Private",DateTimeOffset.UtcNow)],new(State.Success,"Private")),
            [new("Private","Private",800,400)],"key",true);
        That(!text.Contains("Private")&&text.Contains("engine 0%")&&text.Contains("STALE")&&text.Contains("placement unknown"));
    }
}
