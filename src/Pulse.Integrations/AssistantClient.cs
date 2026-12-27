using System.Net.Http.Json;
using System.Text.Json;
using Pulse.Core;

namespace Pulse.Integrations;

public sealed class AssistantClient : IAssistant, IDisposable
{
    private readonly HttpClient http;
    private const string OllamaUrl="http://127.0.0.1:11434/";
    private const string StudioUrl="http://127.0.0.1:1234/";
    private readonly CodexChat codex=new();
    public AssistantClient(HttpMessageHandler? handler=null)
    {
        http=new(handler ?? new SocketsHttpHandler
        {
            UseProxy=false, AllowAutoRedirect=false, UseCookies=false,
            ConnectTimeout=TimeSpan.FromSeconds(2),MaxResponseHeadersLength=32
        }){Timeout=TimeSpan.FromMinutes(3),MaxResponseContentBufferSize=1024*1024};
    }
    public void Dispose()=>http.Dispose();
    public async Task<IReadOnlyList<ChatTarget>> DiscoverAsync(CancellationToken token)
    {
        var results=await Task.WhenAll(DiscoverLocal(true,token),DiscoverLocal(false,token)).ConfigureAwait(false);
        var all=results.SelectMany(x=>x).OrderBy(x=>x.Problem!=null).ToList();
        all.Add(new(ChatProvider.ChatGpt,"","ChatGPT · Codex",codex.Available?null:"Install Codex for Windows and sign in with ChatGPT, or use the browser option."));
        all.Add(new(ChatProvider.Browser,"","ChatGPT · browser"));
        all.Add(new(ChatProvider.Claude,"","Claude · browser"));
        return all;
    }

    private async Task<List<ChatTarget>> DiscoverLocal(bool ollama,CancellationToken token)
    {
        var kind=ollama?ChatProvider.Ollama:ChatProvider.LmStudio;
        var title=ollama?"Ollama":"LM Studio";
        List<ChatTarget> Error(string message)=>[new(kind,"",title,message)];
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            using var initial=await http.GetAsync(ollama?OllamaUrl+"api/tags":StudioUrl+"api/v1/models",timeout.Token).ConfigureAwait(false);
            using var fallback=!ollama && (int)initial.StatusCode==404 ?
                await http.GetAsync(StudioUrl+"v1/models",timeout.Token).ConfigureAwait(false):null;
            var response=fallback??initial;
            if(!response.IsSuccessStatusCode)return Error($"{title} returned HTTP {(int)response.StatusCode}. Check its local server settings.");
            using var doc=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false));
            var choices=new List<ChatTarget>();
            foreach(var row in doc.RootElement.GetProperty(fallback==null?"models":"data").EnumerateArray())
            {
                string? Field(string k)=>row.TryGetProperty(k,out var v) && v.ValueKind==JsonValueKind.String ? v.GetString():null;
                var name=ollama?Field("model")??Field("name"):Field("key")??Field("id");
                if(!ValidName(name) || Field("remote_host")!=null || Field("remote_model")!=null ||
                   Field("type") is string type && type!="llm" || name!.Contains("embed",StringComparison.OrdinalIgnoreCase))continue;
                if(!choices.Any(t=>t.Model==name))choices.Add(new(kind,name!,title+" · "+name));
                if(choices.Count==80)break;
            }
            return choices.Count==0?Error($"{title} is online. Add a local chat model, then refresh. Embedding models cannot chat."):choices;
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){throw;}
        catch(Exception e) when(e is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return Error(ollama?"Start Ollama on port 11434, then refresh.":"Start the LM Studio local server on port 1234, then refresh.");
        }
    }
    private static bool ValidName(string? value)=>!string.IsNullOrWhiteSpace(value) && value.Length<=180 &&
        !value.Any(char.IsControl) && !value.Contains("cloud",StringComparison.OrdinalIgnoreCase);

    public async Task<ChatResult> AskAsync(ChatRequest request,CancellationToken token)
    {
        var target=request.Target;
        if(target.Problem!=null || target.Handoff)return new(false,"Select an available chat provider.");
        if(target.Provider==ChatProvider.ChatGpt)return await codex.AskAsync(request,token).ConfigureAwait(false);
        if(target.Provider is not (ChatProvider.Ollama or ChatProvider.LmStudio) || !ValidName(target.Model))
            return new(false,"Select an available local model.");
        bool ollama=target.Provider==ChatProvider.Ollama;
        try
        {
            var models=await DiscoverLocal(ollama,token).ConfigureAwait(false);
            if(!models.Any(x=>x.Problem==null && x.Model==target.Model))return new(false,"Model unavailable. Refresh and choose a local chat model.");
            var messages=new List<object>{new {role="system",content=ChatRequest.Rules}};
            foreach(var e in request.Previous.TakeLast(4))
            {
                messages.Add(new {role="user",content=e.Question});
                messages.Add(new {role="assistant",content=e.Answer});
            }
            messages.Add(new {role="user",content=request.Prompt});
            object payload=ollama?new{model=target.Model,messages,stream=false,options=new{num_predict=1024}}:
                new{model=target.Model,messages,stream=false,max_tokens=1024};
            using var response=await http.PostAsJsonAsync(ollama?OllamaUrl+"api/chat":StudioUrl+"v1/chat/completions",payload,token).ConfigureAwait(false);
            if(!response.IsSuccessStatusCode)return new(false,$"Local server returned HTTP {(int)response.StatusCode}. Check that the selected model supports chat.");
            using var doc=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
            var node=ollama?doc.RootElement:doc.RootElement.GetProperty("choices")[0];
            var answer=node.GetProperty("message").GetProperty("content").GetString()?.Trim();
            return answer is {Length:>0 and <=24000}?new(true,answer):new(false,"The response was empty or too long. Try a shorter question.");
        }
        catch(OperationCanceledException) {return new(false,token.IsCancellationRequested?"Stopped.":"Response timed out. Check the local model.");}
        catch(Exception e) when(e is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {return new(false,"No usable response. Refresh models and check that the server is available.");}
    }
}
