using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Pulse.Core;

namespace Pulse.Integrations;

// The installed OpenAI client owns authentication. Pulse does not read tokens
// or fall back to separately billed API credentials.
public sealed class CodexChat
{
    private const string Family="OpenAI.Codex_2p2nqsd0c76g0";
    private readonly string? executable=Locate();
    public bool Available=>executable!=null;

    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern int GetPackagesByPackageFamily(string family,ref uint count,nint names,ref uint length,nint buffer);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern int GetPackagePathByFullName(string package,ref uint length,StringBuilder? path);

    private static string? Locate()
    {
        if(!OperatingSystem.IsWindows())return null;
        try
        {
            uint count=0,chars=0;
            if(GetPackagesByPackageFamily(Family,ref count,0,ref chars,0)!=122 || count>32 || chars>16384)return null;
            var names=Marshal.AllocHGlobal((int)count*IntPtr.Size);
            var buf=Marshal.AllocHGlobal((int)chars*2);
            try
            {
                if(GetPackagesByPackageFamily(Family,ref count,names,ref chars,buf)!=0)return null;
                for(int i=0;i<count;i++)
                {
                    var full=Marshal.PtrToStringUni(Marshal.ReadIntPtr(names,i*IntPtr.Size));
                    uint length=0;
                    if(full==null || GetPackagePathByFullName(full,ref length,null)!=122 || length>32767)continue;
                    var folder=new StringBuilder((int)length);
                    if(GetPackagePathByFullName(full,ref length,folder)!=0)continue;
                    var path=Path.Combine(folder.ToString(),"app","resources","codex.exe");
                    if(File.Exists(path))return path;
                }
            }
            finally{Marshal.FreeHGlobal(buf);Marshal.FreeHGlobal(names);}
        }
        catch(Exception e) when(e is EntryPointNotFoundException or IOException or UnauthorizedAccessException){ }
        return null;
    }

    public async Task<ChatResult> AskAsync(ChatRequest request,CancellationToken token)
    {
        if(executable==null || request.Target.Provider!=ChatProvider.ChatGpt)return new(false,"Install the Codex Windows app and sign in with ChatGPT.");
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        DirectoryInfo? work=null;
        try
        {
            work=Directory.CreateTempSubdirectory("PulseChat-");
            var status=await Run(work.FullName,null,timeout.Token).ConfigureAwait(false);
            if(!status.Success)return status;
            return await Run(work.FullName,request.Transcript,timeout.Token).ConfigureAwait(false);
        }
        catch(OperationCanceledException){return new(false,token.IsCancellationRequested?"Stopped.":"Codex timed out. Check the client and retry.");}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception or JsonException)
        {return new(false,"Codex is unavailable. Check your ChatGPT sign-in and update the Windows client.");}
        finally
        {
            try{work?.Delete(false);}
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){ }
        }
    }

    private async Task<ChatResult> Run(string cwd,string? prompt,CancellationToken token)
    {
        var start=new ProcessStartInfo(executable!)
        {
            WorkingDirectory=cwd,CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,
            RedirectStandardOutput=true,RedirectStandardError=true,StandardInputEncoding=new UTF8Encoding(false),
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
        };
        foreach(string key in new[]{"OPENAI_API_KEY","CODEX_API_KEY","OPENAI_BASE_URL","CODEX_HOME","CODEX_THREAD_ID"})
            start.Environment.Remove(key);
        if(prompt==null){start.ArgumentList.Add("login");start.ArgumentList.Add("status");}
        else
        {
            foreach(var arg in new[]{"exec","--ephemeral","--ignore-user-config","--skip-git-repo-check","--json",
                "--no-read-memories","--no-subagents","--web-search","disabled","--sandbox","read-only",
                "-c","forced_login_method=\"chatgpt\"","-c","project_doc_max_bytes=0","-c","history.persistence=\"none\"",
                "-c","developer_instructions=\"Only answer the troubleshooting question. Use no tools. Never inspect the host or files.\""})
                start.ArgumentList.Add(arg);
            foreach(var flag in new[]{"shell_tool","unified_exec","apps","plugins","computer_use","hooks","multi_agent","multi_agent_v2",
                "image_generation","memories","shell_snapshot","code_mode","request_permissions_tool"})
            {start.ArgumentList.Add("-c");start.ArgumentList.Add("features."+flag+"=false");}
            start.ArgumentList.Add("-");
        }
        token.ThrowIfCancellationRequested();
        using var process=Process.Start(start)??throw new InvalidOperationException();
        // Cancel only the short-lived client created for this request.
        using var cancel=token.Register(()=>
        {
            try{if(!process.HasExited)process.Kill();}
            catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception){ }
        });
        var errors=process.StandardError.ReadToEndAsync(token);
        var output=process.StandardOutput.ReadToEndAsync(token);
        if(prompt!=null)await process.StandardInput.WriteLineAsync(prompt.AsMemory(),token).ConfigureAwait(false);
        process.StandardInput.Close();
        await process.WaitForExitAsync(token).ConfigureAwait(false);
        var body=await output.ConfigureAwait(false);
        var diagnostic=await errors.ConfigureAwait(false);
        if(prompt==null)
        {
            bool signedIn=process.ExitCode==0 && (body+"\n"+diagnostic).Split('\n').Any(l=>
                l.Trim() is "Logged in using ChatGPT" or "Logged in with ChatGPT");
            return new(signedIn,signedIn?"":"Sign in to the Codex Windows app with ChatGPT first. API key mode is disabled.");
        }
        return Parse(body,process.ExitCode);
    }

    public static ChatResult Parse(string body,int exit)
    {
        const string retry="No answer from Codex. Check sign-in, plan limits and your connection.";
        if(exit!=0 || body.Length>1_000_000)return new(false,retry);
        string? answer=null;
        bool completed=false;
        using var reader=new StringReader(body);
        while(reader.ReadLine() is string line)
        {
            if(string.IsNullOrWhiteSpace(line))continue;
            using var doc=JsonDocument.Parse(line);
            var e=doc.RootElement;
            if(!e.TryGetProperty("type",out var type))continue;
            if(type.GetString()=="turn.completed")completed=true;
            if(type.GetString()=="turn.failed")return new(false,retry);
            if(type.GetString()=="item.completed" && e.TryGetProperty("item",out var item) &&
               item.TryGetProperty("type",out var kind) && kind.GetString()=="agent_message" &&
               item.TryGetProperty("text",out var text))answer=text.GetString()?.Trim();
        }
        return completed && answer is {Length:>0 and <=24000}?new(true,answer):new(false,retry);
    }
}
