using Pulse.Core;
using System.Diagnostics;
using System.Net.NetworkInformation;

namespace Pulse.Integrations;

public static class GpuLaunch
{
    public static ProcessStartInfo Plan(Target target,Route route,IEnumerable<Adapter> cards)
    {
        var ids=route.Resolve(cards,target.Ai);
        var start=new ProcessStartInfo(target.File){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(target.File)!};
        if(!target.Ai && ids.Length>0) throw new InvalidOperationException("Manual graphics preference. Choose the requested card in Windows Graphics or the app before starting.");
        if(target.Backend=="Ollama") start.ArgumentList.Add("serve");
        else if(target.Backend=="ComfyUI")
        {
            if(target.Script==null || !Path.GetFileName(target.Script).Equals("main.py",StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Choose the ComfyUI main.py entry point.");
            start.WorkingDirectory=Path.GetDirectoryName(target.Script)!;
            start.ArgumentList.Add(target.Script);
        }
        if(target.Ai && ids.Length>0)
            start.Environment["CUDA_VISIBLE_DEVICES"]=string.Join(",",ids.Select(k=>"GPU-"+k[7..]));
        return start;
    }
    public static int Start(Target t,Route rule,IEnumerable<Adapter> cards)
    {
        if(!File.Exists(t.File)||!string.Equals(Path.GetExtension(t.File),".exe",StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Select an existing executable.");
        if(t.Backend=="Ollama" && (Process.GetProcessesByName("ollama").Length>0 ||
           IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(a=>a.Port==11434)))
            throw new InvalidOperationException("Ollama or its port is already in use. Exit the existing server manually before launching.");
        if(t.Backend=="ComfyUI" && (t.Script==null || !File.Exists(t.Script) ||
            !File.Exists(Path.Combine(Path.GetDirectoryName(t.Script)!,"comfy","cli_args.py"))))
            throw new InvalidOperationException("Cannot verify this ComfyUI checkout. Choose main.py beside comfy/cli_args.py.");
        using var process=Process.Start(Plan(t,rule,cards)) ?? throw new InvalidOperationException("Launch failed.");
        return process.Id;
    }
}
