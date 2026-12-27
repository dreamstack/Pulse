# Pulse

**Which app is using which GPU, and how much room is left for another model?**

Pulse is a Windows 11 x64 desktop monitor for people running local AI, rendering and everyday apps on the same machine. Pick a GPU to see the processes using it. Check which ones are doing work right now and which are holding video memory between requests. Monitoring works offline as a standard user.

[Download for Windows](https://github.com/dreamstack/Pulse/releases) · [User guide](docs/USER_GUIDE.md) · [Contribute](CONTRIBUTING.md) · [MIT license](LICENSE)

![Pulse showing per-process VRAM on two GPUs and a sample Ask Pulse conversation](docs/images/ask-pulse.png)

*Example with synthetic readings and a simulated reply. Your dashboard uses live Windows data.*

## Try it

1. Choose the **MSI** for a per-user install, or extract the entire **ZIP** and open **Pulse.exe**. Both builds include the .NET runtime. Check the matching SHA-256 file before opening. These preview builds are unsigned.
2. In **Overview**, sort by VRAM. Open **GPU**, select a card and toggle **Active engines only**. A model can hold several GiB between requests while the engine sits idle.
3. Press **Ctrl+J** or click **Ask Pulse**. Choose a provider, ask a question and use **+ Snapshot** to review and edit the measurements you want to include.
4. Close the dashboard to keep the taskbar meters. Choose **Settings → Launch at sign-in** to start them automatically. **Settings → Exit Pulse** stops monitoring.

## What you can see

- **Apps and GPUs** · Per-process engine activity, dedicated and shared memory, and the executable when Windows allows access. Multiple measured active GPUs show separate percentages. Missing readings stay unknown. NVIDIA sensors are optional.
- **Local AI** · See inference processes, inspect loaded Ollama models and unload a confirmed Ollama session. Model inventory and process measurements are separate. A model's download size cannot establish where it is running.
- **Storage** · Scan a drive or folder for large files and allocated space. Inspect known model libraries and open the Windows Recycle Bin. Folder associations depend on available evidence.
- **Taskbar** · A small meter strip occupies free space over the primary taskbar. Click for details. It falls back to a taskbar button when space runs out. Floating mode and a tray icon are optional.

## Ask Pulse

| Provider | How to use it |
| --- | --- |
| Ollama | Start the local server on port 11434 with a downloaded chat model. |
| LM Studio | Enable the local server on port 1234 with a chat model available. |
| ChatGPT via Codex | Sign in to Codex for Windows with ChatGPT. Review each request before it goes to OpenAI. Plan limits apply. |
| Claude or ChatGPT in a browser | Review the text, choose **Copy & open**, then paste it in your signed-in browser. The reply stays there. |

Pulse checks local servers when you open the panel. **Refresh** repeats discovery. Local requests can cause a model to load. The assistant gives advice. It has no controls for ending processes, unloading models or deleting files. See [what a snapshot includes](docs/USER_GUIDE.md#ask-pulse).

## Preview limits

Immediate End can discard unsaved work. Unloading can interrupt inference. System and graphics components have extra protections. The optional Recycle Bin timer defaults to off and permanently removes eligible items when enabled. Leave cleanup and automatic deletion off until real transfer, restore and expiration are verified in a disposable Windows account. Live Ollama validation is also pending. See the [release checks](docs/ACCEPTANCE.md).

## Build and verify

Use a Windows 11 x64 desktop, PowerShell 7 and the x64 .NET SDK specified in [global.json](global.json). This build used 10.0.405. The scripts prefer a project-local SDK in `artifacts/sdk` when present. A clean restore needs access to NuGet for Microsoft framework packs. The app has no runtime dependency on NuGet. Run the following from the solution root with Pulse closed.

```powershell
. ./scripts/Env.ps1
dotnet --info
./scripts/Build.ps1 -Configuration Release
./scripts/Test.ps1 -Suite All -Configuration Release
./scripts/Publish.ps1 -Runtime win-x64
./scripts/BuildInstaller.ps1
./scripts/Measure.ps1
./scripts/Verify.ps1 -Runtime win-x64
```

- Build restores against the project locks. Test runs the repository's assertion executables. Use `-Suite Unit`, `Windows` or `UI` for a focused run. A test exit of zero can include a reported hardware block. Check each suite's totals.
- Publish stages a fresh self-contained build, creates the manifest and license files, then writes the portable archive and checksum. Measure takes just over five minutes and exercises a disposable Pulse profile.
- Record the current full run identifier, ZIP digest and each observed verdict in `artifacts/ACCEPTANCE.md` using [the acceptance contract](docs/ACCEPTANCE.md). Keep previous runs as evidence. Verify checks both copies, runs them with isolated profiles and returns 2 for incomplete sign-off, including a stale or missing report. It requires the Release UI test executable.
- Use `./scripts/CheckDisplays.ps1` to repeat the isolated widget check on two monitors with different scaling. The source is organized in [Pulse.slnx](Pulse.slnx).

## License

Pulse is available under the [MIT License](LICENSE). Self-contained packages include separate Microsoft runtime licenses and notices. No GPU drivers or model weights are bundled.
