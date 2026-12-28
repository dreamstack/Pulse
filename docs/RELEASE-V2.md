## Pulse 2.0 preview 1 for Windows 11 x64

### Choose your download
* **Pulse-win-x64.msi** installs for the current user and upgrades an existing Pulse MSI installation. Exit Pulse from the tray first.
* **Pulse-win-x64.zip** lets you test without replacing your installed program. Extract the entire ZIP and run Pulse.exe. Exit the old instance first. Both versions use the same normal user profile. Back up %LOCALAPPDATA%\Pulse before testing.
* Both packages include .NET, are unsigned and have matching SHA-256 files. No additional drivers or models are bundled.
* [Keep or download Pulse 1.3.1](https://github.com/dreamstack/Pulse/releases/tag/v1.3.1-preview.1). No automatic upgrade. To roll back an MSI upgrade, uninstall v2 before reinstalling 1.3.1.

### What changed
* GPU now has two autosaved defaults. AI inference supports App default, All supported GPUs, or a selected set of NVIDIA GPUs with stable UUIDs. All other apps supports System default or one graphics preference. Undo restores the previous change.
* Right-click an executable in Overview or GPU, or click its Active GPU cell. Pick a workload and save a per-app exception. Choose Use global default to remove that exception. GPU rules live in gpu-routing-v2.json in your Pulse profile.
* Use Add app to register a trusted CUDA executable, Ollama server or ComfyUI Python interpreter plus main.py. Choose Apps and Launch through Pulse. Selected device UUIDs are passed to the child through CUDA_VISIBLE_DEVICES. Missing or ambiguous selected hardware blocks launch. No global environment edits.
* The GPU view displays measured engine activity. Hover a row for observed cards. Pulse monitors the managed process, which may be different from its inference workers. No automatic restarts or migration of running jobs.

### Preview limits
* External launches bypass Pulse. CUDA visibility is a preference for compatible runtimes, not isolation or guaranteed parallel inference. App default preserves the inherited environment. Close an existing Ollama server before starting a managed one. Custom launch arguments and per-model placement are not supported.
* Graphics preferences require manual setup in Windows or the application. Pulse opens Graphics settings. Blender Cycles, Unreal and Unity may require their own device settings. Pulse does not switch display cables or force an adapter.
* The experimental GPU detection patch is excluded. A busy card can still have no identified active process. Live multi-GPU workloads and display layouts need hardware testing. As in 1.3.1, leave Recycle Bin automation off pending independent validation.
* Tested on a clean GitHub Windows runner with Release build, unit checks, package checksums, MSI install, application startup and uninstall. Hardware-specific and interactive acceptance tests remain outstanding.