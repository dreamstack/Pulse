# Pulse

**Your GPU looks idle. Your next model won’t fit. Where did the VRAM go?**

Pulse puts the answer on your Windows 11 taskbar. Click the meters to see what’s holding memory, then pick a GPU to see which apps are working on it right now.

[Get Pulse](#try-it) · [User guide](docs/USER_GUIDE.md) · [Contribute](CONTRIBUTING.md) · [MIT license](LICENSE)

![The Pulse dashboard with app names, per-GPU memory use and live activity](docs/images/theme-mint.png)

*These are screenshots of the Windows app using synthetic examples. The readings, model names and settings come from an isolated test profile.*

## From taskbar to dashboard

### On the Windows 11 taskbar

Glance at GPU memory, CPU and RAM without leaving your work. Pulse fits into free space on the primary taskbar. The Windows Start button and File Explorer are visible on the right of this view.

![Pulse meters in the Windows 11 taskbar beside Start and File Explorer](docs/images/windows-taskbar.png)

### After one click

Click the strip to open the panel directly above it. Switch GPUs to see which apps hold the most VRAM, or choose **Open dashboard** for the full process list. Click outside or press Escape to dismiss.

![Pulse expanded above the same Windows 11 taskbar, showing memory history, temperature and the three biggest VRAM users](docs/images/windows-taskbar-open.png)

*Both views show the same section of a real Windows 11 taskbar with sample Pulse readings and a demo background.*

## Pick a card. See its apps.

In this example, Ollama holds 38 GiB on the PRO 6000. **Active engines only** narrows the list to processes doing measured work. Switch to the RTX 3080 to inspect that card separately.

![GPU tab with the PRO 6000 selected, five active apps and five minutes of memory history](docs/images/gpu.png)

## See what’s still loaded

**AI models** lists running Ollama sessions and their reported VRAM. Select one to unload it after confirmation. The weights stay on disk. Pulse keeps model names separate from GPU measurements when the provider cannot verify placement.

![AI models showing three running sample models and the selected model’s unload control](docs/images/models.png)

## Ask about the numbers

Press **Ctrl+J**, choose **+ Snapshot** and edit the readings before sharing. Try *Which GPU has room for another model?*

![Ask Pulse beside the dashboard with a simulated LM Studio reply](docs/images/ask-pulse.png)

## Make it yours

Keep Pulse in the taskbar, switch to a floating widget, adjust the sampling interval or set a VRAM warning for each GPU. Choose frosted glass, high contrast or a custom accent.

![Settings with all ten palettes, appearance controls, taskbar options and per-GPU warnings](docs/images/settings.png)

### Ten palettes, one workload

Select a screenshot to view it at full size.

| Mint | Lagoon |
| :---: | :---: |
| [![Mint dashboard](docs/images/theme-mint.png)](docs/images/theme-mint.png) | [![Lagoon dashboard](docs/images/theme-lagoon.png)](docs/images/theme-lagoon.png) |

| Sky | Iris |
| :---: | :---: |
| [![Sky dashboard](docs/images/theme-sky.png)](docs/images/theme-sky.png) | [![Iris dashboard](docs/images/theme-iris.png)](docs/images/theme-iris.png) |

| Orchid | Rose |
| :---: | :---: |
| [![Orchid dashboard](docs/images/theme-orchid.png)](docs/images/theme-orchid.png) | [![Rose dashboard](docs/images/theme-rose.png)](docs/images/theme-rose.png) |

| Coral | Amber |
| :---: | :---: |
| [![Coral dashboard](docs/images/theme-coral.png)](docs/images/theme-coral.png) | [![Amber dashboard](docs/images/theme-amber.png)](docs/images/theme-amber.png) |

| Citrus | Frost |
| :---: | :---: |
| [![Citrus dashboard](docs/images/theme-citrus.png)](docs/images/theme-citrus.png) | [![Frost dashboard](docs/images/theme-frost.png)](docs/images/theme-frost.png) |

## Try it

1. From [GitHub Releases](https://github.com/dreamstack/Pulse/releases), choose the **MSI** for a per-user install, or extract the entire **ZIP** and open **Pulse.exe**. Both builds include the .NET runtime. Check the matching SHA-256 file before opening. These preview builds are unsigned.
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
