using Pulse.Core;
using System.Net.Http.Json;
using System.Text.Json;

namespace Pulse.Integrations;

public sealed class Ollama : IModelProvider, IDisposable
{
    readonly HttpClient http;
    public Ollama(int port = 11434, TimeSpan? timeout = null, HttpMessageHandler? handler = null)
    {
        http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseProxy = false, UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2)
        })
        {
            BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = timeout ?? TimeSpan.FromSeconds(3),
            MaxResponseContentBufferSize = 4 * 1024 * 1024
        };
    }
    public void Dispose() => http.Dispose();
    static Outcome Rejected(HttpResponseMessage response) => (int)response.StatusCode switch
    {
        409 or 429 or 503 => new(State.Busy, "Ollama is busy. Retry when the active job finishes."),
        >=300 and <400 => new(State.Denied, "Ollama redirect blocked. Use the local server."),
        var status => new(State.Failed, $"Ollama rejected the request (HTTP {status}).")
    };
    static Outcome Failure(Exception ex, CancellationToken token) => token.IsCancellationRequested
        ? new(State.Cancelled, "Cancelled")
        : ex switch
        {
            OperationCanceledException => new(State.Unknown, "Ollama timed out. Retry to check status."),
            HttpRequestException => new(State.Unknown, "Ollama unavailable on loopback. Start the local server and retry."),
            _ => new(State.Failed, "Invalid local Ollama response. Retry after checking the server.")
        };
    public async Task<ModelList> ListAsync(CancellationToken token)
    {
        try
        {
            using var response = await http.GetAsync("api/ps", token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return new([], Rejected(response));
            using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
            var result = new List<Model>();
            foreach (var entry in json.RootElement.GetProperty("models").EnumerateArray())
            {
                var id = (entry.TryGetProperty("name", out var name) ? name : entry.GetProperty("model")).GetString();
                if (string.IsNullOrWhiteSpace(id) || id.Any(char.IsControl)) throw new JsonException();
                long? Read(string field) => entry.TryGetProperty(field, out var n) && n.ValueKind == JsonValueKind.Number
                    && n.TryGetInt64(out var value) ? Rows.ValidMemory(value) : null;
                result.Add(new(id,"Ollama",true,Read("size"),Read("size_vram"),null,DateTimeOffset.Now));
            }
            return new([..result], new(State.Success, $"{result.Count} running · placement across GPUs unknown"));
        }
        catch(Exception e) when (e is HttpRequestException or OperationCanceledException or InvalidOperationException or JsonException or KeyNotFoundException)
        { return new([],Failure(e, token)); }
    }
    public async Task<Outcome> UnloadAsync(string name, CancellationToken token)
    {
        var before = await ListAsync(token).ConfigureAwait(false);
        if (!before.Status.Ok) return before.Status;
        if (before.Items.Count(m => m.Name == name) != 1) return new(State.Changed, "Model absent or ambiguous. List refreshed.");
        try
        {
            using var response = await http.PostAsJsonAsync("api/generate",
                new { model=name, keep_alive=0, stream=false }, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return Rejected(response);
            var after = await ListAsync(token).ConfigureAwait(false);
            if (!after.Status.Ok) return new(State.Unknown, "Unload unverified. Retry the running model list.");
            return after.Items.Any(m => m.Name == name) ? new(State.Running, "Still loaded. Wait for active work to finish.")
                : new(State.Success, "Model unloaded. Server remains available.");
        }
        catch(Exception e) when (e is HttpRequestException or OperationCanceledException) { return Failure(e, token); }
    }
}
public static class Catalog
{
    public static IEnumerable<Model> Identify(IEnumerable<FileEntry> files, string source, DateTimeOffset now)
    {
        foreach (var f in files.DistinctBy(f => f.FileId))
        {
            if (Path.GetExtension(f.Path).ToLowerInvariant() is ".gguf" or ".safetensors" or ".ckpt" or ".bin" or ".pt" or ".pth" or ".onnx"
                || f.Folder.EndsWith("\\blobs", StringComparison.OrdinalIgnoreCase))
                yield return new(f.Name, source, false, f.Length, null, f.Path, now);
        }
    }
}
