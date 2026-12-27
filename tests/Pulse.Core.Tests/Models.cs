using System.Net;
using System.Text.Json;
using Pulse.Integrations;
using Pulse.Core;
using static Checks;
public static class Models
{
    sealed class Handler(params string[] responses):HttpMessageHandler
    {
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token)
        {
            That(req.RequestUri!.Host=="127.0.0.1");
            if(req.Method==HttpMethod.Post)
            {
                Equal("/api/generate",req.RequestUri.AbsolutePath);
                using var document=JsonDocument.Parse(await req.Content!.ReadAsStringAsync(token));
                var body=document.RootElement;
                Equal(3,body.EnumerateObject().Count());Equal("exact:tag",body.GetProperty("model").GetString());
                Equal(0,body.GetProperty("keep_alive").GetInt32());That(!body.GetProperty("stream").GetBoolean());
            }
            else Equal("/api/ps",req.RequestUri.AbsolutePath);
            var response=responses[Calls++];
            if(response=="offline") throw new HttpRequestException();
            return new(int.TryParse(response,out var n)?(HttpStatusCode)n:HttpStatusCode.OK){ Content=new StringContent(response) };
        }
    }
    public static async Task Test_A10_UnloadRechecks()
    {
        const string before="""{"models":[{"name":"exact:tag","size_vram":0}]}""",after="""{"models":[]}""";
        async Task Case(State state,params string[] responses)
        {
            var handler=new Handler(responses);
            using var ollama=new Ollama(handler:handler);
            Equal(state,(await ollama.UnloadAsync("exact:tag",default)).State);Equal(responses.Length,handler.Calls);
        }
        await Case(State.Success,before,"{}",after);await Case(State.Changed,after);
        await Case(State.Busy,before,"503");await Case(State.Unknown,"offline");
        await Case(State.Unknown,before,"{}","offline");await Case(State.Failed,before,"403");
        await Case(State.Running,before,"{}",before);
    }
}
