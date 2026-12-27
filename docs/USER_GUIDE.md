# Pulse for Windows 11 x64

## Start and exit

Open **Pulse-win-x64.msi** to install under `%LOCALAPPDATA%\Programs\Pulse` for your Windows account. Use **Start → Pulse** to open the dashboard. Enable **Settings → Launch at sign-in** to start with just the meters. For taskbar mode, leave **Floating widget** and **Extra tray icon** off and keep **Keep running on close** on. Opening Pulse again restores the dashboard. If meters are missing, check that Pulse is enabled in Windows **Startup apps** and that there is free space on the main taskbar.

For portable use, extract the complete ZIP to a writable local folder. Start **Pulse.exe** as a standard user. Keep the DLLs, language folders and runtime files together. The local build is unsigned. See the [release notes](https://github.com/dreamstack/Pulse/releases) for outstanding checks.

Pulse displays a compact row of meters within the main taskbar area. It measures unused space between Windows controls and places a separate borderless window there. It does not patch Explorer or change the taskbar layout. The meters use the largest available gap, can move when other buttons appear and yield to full-screen apps. On a crowded bar they show fewer metrics. If there is no usable space, closing the dashboard minimizes it to a taskbar button. Launch Pulse again to restore it from any layout.

- **Read the meters** for dedicated VRAM on up to two GPUs, ranked by capacity. CPU and physical RAM are percentages. Hover to see full adapter names and totals. A dash indicates an unavailable reading. A warning border highlights Temp or a recent VRAM crossing.
- **Click the readings or chevron** to expand the widget above the taskbar. Click away, press Escape or use the down arrow to dismiss it. The GPU selector, other device readings, local runtime summary and Temp warning are available here.
- **Open dashboard** takes you straight to the full window. Right-click the meters for dashboard, temporary files, Settings or Exit.
- **Settings → Floating widget** restores the movable compact and expanded layouts. Clear it to return to taskbar mode. Taskbar mode preserves your floating size and position. The Settings **Open widget** button previews the current mode.

**Settings → Extra tray icon** adds the previous notification-area shortcut. It is off by default. **Keep running on close** lets the sampler continue after you close the dashboard. When you unlock your PC or wake it from sleep, Pulse refreshes the meters and checks where they fit. It also checks again after Explorer restarts or a monitor changes. If Windows is still loading the taskbar, Pulse retries automatically. Full-screen apps and a crowded taskbar can temporarily hide the meters.

**Exit Pulse** stops the app for the rest of this session. Unlocking alone does not reopen an app you deliberately exited. With **Launch at sign-in** enabled, Pulse starts quietly the next time you sign in, including after a restart.

## Resize the dashboard

Pulse opens at **1280 × 720**. Drag the bottom edge down to see more rows or drag any corner to change the width and height together. The restored dashboard ranges from **854 × 480** to **1280 × 1280** physical pixels, including the title bar. The limits follow the window across monitors with different scaling. On a screen with less room, Pulse fits within the available work area. Scroll the page or the app list to see more information at smaller sizes.

Double-click the title bar or select **Maximize** to use the full work area. Select **Restore** to return to a smaller window. **Minimize** hides the window on the taskbar.

## Read the dashboard

- **Overview** starts in descending dedicated VRAM order. Click another column to sort, click again to reverse and use Reset to clear search and filters. Unknown readings sort last. Use a specific GPU for process ranking or All GPUs for the sum of available dedicated observations. A partial label means some observations were missing. Shared memory stays separate. The summary card, GPU detail and widget use the selected device. The app table has its own scope.
- Expand a process group for its PIDs. Single-row details and the context menu provide executable location, I/O rates and footprint scope. CPU is normalized by logical processor count. RAM is the working set. Process read and write counters can include network and other non-disk activity. On-disk attribution uses a registered estimate where the install matches, otherwise the executable alone when measurable. Components can be shared. Other libraries and model assets may be outside that estimate.
- Prefer **Close gracefully**. A red × requests immediate End. **Unsaved work can be lost.** Confirmation is on initially. To allow one-click End for a single process, clear **Confirm every immediate End** in Settings and accept the warning. A group always requires explicit member selection. Pulse verifies the target again and refuses protected, foreign, critical, unknown or changed identities.
- A **gray lock** replaces the × for protected or unverified processes. Hover to see why. Pulse also disables **Close gracefully** for these rows. The rules cover Windows components, Explorer, known security and graphics components including NVIDIA, AMD and Intel helpers, and processes Windows marks as critical or protected. They still apply with confirmation off. If a group includes a protected process, expand it to review the individual rows. An ordinary app using a GPU can still have a red ×.
- **GPU** shows per-adapter capacity, history and the busiest measured engine. DXGI, Windows counters and optional installed NVIDIA NVML supply readings. Individual applications can share allocations. Their sum may differ from the device total. A dash means no trustworthy reading. Leave the app running for at least two samples to establish rates. Gaps indicate missing data. History is kept in memory for five minutes. Graphics and RAM sizes use binary units. Storage and Temp use decimal GB.
- In floating mode use the diagonal arrow to expand and the chevron or Escape to collapse. Drag the header, resize at the edges or use Ctrl+arrow keys and Ctrl+Shift+arrow keys. The pin keeps it above ordinary windows. Exclusive full screen and secure Windows surfaces can cover it. Settings includes opacity, high contrast and reset. Ctrl+1 through Ctrl+5 navigate dashboard tabs.
- Settings also controls sampling (0.5, 1, 2 or 5 seconds), optional per-device VRAM warnings and tray behavior. VRAM alerts default to 90% when enabled and rearm five percentage points below the threshold. Launch at sign-in is opt-in for this account. **Installed apps** shows registry estimates. Windows handles any uninstall you choose to start.

## Check which GPU an app is using

Look under an app's name in **Running apps**.

- **Active** identifies the GPU where Windows measured engine work in the latest interval. The label can include the busiest engine, such as 3D, Compute or Copy. If several GPUs worked in that interval, each appears with its percentage. The GPU column gives the highest measured engine value across the selected scope. Brief work between samples can go unobserved.
- **VRAM** or **Most VRAM** identifies where the app holds dedicated memory when no engine work was observed. **Shared** refers to shared memory when there is no measured dedicated allocation. **Idle** means the measured load was zero in that sample. **Activity unknown** means Windows lacked an engine reading for at least one memory holder. Equal allocations are labeled as a tie. A stale sample cannot claim current activity.
- The **VRAM** total and its colored bar include all measured allocations in the selected scope. A short breakdown shows up to two leading allocations. When one GPU holds over 99% of measured VRAM, Pulse shows that explicitly. Smaller allocations remain in the total. Hover over the name or the figures for each GPU's dedicated and shared memory, engine activity and sample time. Expand a group to inspect individual process IDs.

Pulse matches Windows adapter identities and process lifetimes. GPU numbers follow the card order in Pulse and may differ from other utilities. The selected GPU filter limits all labels and totals to that device. With incomplete counters the breakdown shows only measured data. A GPU holding memory may be waiting between jobs, and another GPU can do work in the meantime.

In **GPU**, select a card. The list immediately below it shows one row per matching process. Hover for its full executable path when available. A resident allocation can remain between jobs. **Active engines only** limits the list to processes with a positive engine reading in the latest sample. A dash means the counter was unavailable. The same process can appear on more than one GPU with different figures. Pulse identifies executables, so the list cannot establish which document is open or which model weights are resident.

## Appearance

Open the gear and choose **Appearance**. Select a palette for coordinated chart colors, tags and tinted surfaces, or use **Custom color…** for an accent of your own. Very dark accents are lightened for contrast. **Mint** is the default. Changes apply immediately and are saved in the local profile.

**Frosted glass** uses Windows desktop acrylic on supported systems. Windows controls the actual blur and can suppress it. Turn off the option for a solid background. **High contrast** uses system colors and takes precedence over the palette and glass. See [Microsoft’s system backdrop reference](https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/ne-dwmapi-dwm_systembackdrop_type) for supported Windows builds.

## Storage and file recovery

Choose a drive and click **Start scan** in the map or **Scan** in the toolbar. For a quicker check, **Folder…** starts indexing the local folder you choose. **Whole drive** returns to the drive root. A full-drive scan runs only on request. If another scan is active, the map shows a waiting message. Once files are found it shows a running file count, allocated bytes and the largest allocated files so far. **Cancel** stops the scan. An interrupted first scan can show partial results. Cancelling a rescan keeps existing results when possible. An empty or unreadable location has a separate message and a retry button.

Check the completion status, skipped count and scan scope before interpreting totals. File size is logical length. Allocated size is storage consumed on disk. Hard-link names may appear more than once but totals count their identity once. Reparse points, offline placeholders and unsupported paths are excluded. Free space comes from the volume. Unindexed areas can account for differences.

Choose a map tile to drill down, use breadcrumbs to go back, and type a name or extension to filter. The folder review command expands the current view into a list of files. Review every path. Filters clear hidden selections. **Find duplicates** compares equal-length candidates byte for byte. Identical content can still be required at both locations. Pulse never removes duplicates automatically.

**Move** supports one eligible file and an existing local folder on the same volume. No overwrite or cross-volume source removal is performed. **Move to Recycle Bin** requires a separate final confirmation. If an identity, timestamp, lock, root, workload or protection check fails, inspect the outcome and rescan. Cancellation stops remaining work. A file already transferred may remain in the Bin. Never infer reclaimed space from bytes moved.

**Real Recycle Bin transfer and restore have not been exercised in an isolated Windows account.** The recycle adapter requires NTFS. It uses a private adjacent folder named `.Pulse-review-<unique id>` to keep replacement files out of the Shell request. If the Shell refuses, Pulse attempts to put the original back without overwriting anything. If an operation is interrupted, look for the file in its original location, the private folder next to it and the Recycle Bin before retrying. To restore a recycled file, choose Restore in Windows, allow its temporary parent to be recreated, then move the recovered file up one level. Resolve name conflicts manually. Do not empty the Bin as part of recovery.

## Recycle Bin

At the top of **Storage**, select **Recycle Bin** to open it in Windows. The Windows icon changes when the Bin contains items. The size and item count cover your account across all drives, even when you select a single drive for the storage map. Hover over the card for the exact byte count. It refreshes when you open Storage, when you return to it and about every 15 seconds while it is visible. **Unavailable** means Windows could not report the size.

### Optional timer

The timer starts **off**. Viewing or opening the Bin has no effect on its contents.

1. Open **Settings → Recycle Bin**. Enter a whole number from 1 to 3,650 in **Keep files for**. The suggested 30 days has no effect until you enable the timer.
2. Leave **Include files already in the Recycle Bin** unchecked to protect files recycled before you first enabled this timer. Checking it includes those files. Files already over the limit could then be deleted at the first check.
3. Select **Enable timer…** and read the confirmation. Confirm only if you want Pulse to **permanently delete** eligible files without asking about each one. You cannot restore them from the Bin afterward.
4. To change the duration, choose **Save changes…** and confirm. A shorter duration can make more files eligible at the next check. **Turn off timer** stops future checks and cancels remaining work. It cannot reverse a deletion already in progress.

Pulse uses the date Windows moved each file into the Bin. A day is a full 24 hours. For example, a file recycled at noon on Monday with a two-day timer becomes eligible at noon on Wednesday, assuming no time change. Pulse checks about a minute after launch or saving, then hourly while running. Closing the dashboard alone can leave Pulse running. Exiting Pulse stops the checks until it next starts. Windows or another cleanup tool can empty the Bin sooner.

The timer only considers verified individual files in your own Recycle Bin on local fixed drives. Folders and their contents, linked files and items with missing or changed identifying details are skipped. The displayed total includes those items. The timer cannot select files from your drive map or temporary folder list.

The timer choice is stored separately in `%LOCALAPPDATA%\Pulse\bin-retention.json`. A missing or invalid timer file disables automatic deletion. Restoring an old profile can restore its timer choice. To keep the timer off during a profile restore, leave that file out of the restored profile while Pulse is closed. This build was tested with read-only Windows data and simulated expiry. Permanent removal has not been tested on real files.

## Temporary files

Use **Storage → Temporary files** even when there is no alert. A red dashboard button, compact warning and expanded widget row all lead to the same review. The default is strictly above 10 decimal GB. Enter 1–10,000 whole GB or use the stepper. Turning alerts off leaves manual review available. Partial results may show a lower bound or a stale warning. The threshold compares exact bytes before display rounding.

Pulse checks user Temp and readable Windows Temp after startup, by default every 15 minutes, on demand and after cleanup. The default minimum age is 24 hours. Settings lets you change scan interval, age, exclusions and opt-in roots. Tracked bytes include qualifying locked and recent files. Open each category for age, path and restrictions. Each fresh scan starts with nothing selected. **Review & delete** opens a preview. No file moves until you confirm the exact list.

**Extra cleanup folders (optional)** can stay empty. These folders have no effect on monitoring, installation or startup. A scratch folder holds temporary work. A cache saves results an app can reuse. For example, a game may save compiled shaders so it starts faster. Removing those files can make it spend hours rebuilding them. Adding a folder only makes its eligible files available for review. Pulse never clears it automatically. Never add projects, original artwork, models or personal folders.

Choose the app and use **Add folder for review** only if you recognize its temporary folder. Examples include NVIDIA DXCache, GLCache, VkCache, NV_Cache and ComputeCache, Unreal DerivedDataCache, Unity GI Cache or ShaderCache, BlenderTemp or BlenderScratch, ai-temp or ai-scratch and ComfyUI’s temp subfolder. For Installer, only older NVIDIA DisplayDriver extraction files with a recognized version and layout under the Windows drive’s NVIDIA folder are considered. The installed NVIDIA library must corroborate a newer version. Unknown layouts, the Windows Installer cache, model stores, protected personal directories and recovery assets are excluded. Review every selection.

## AI models

The **Local AI processes** section in AI models works independently of Ollama. It recognizes llama-server, whisper-server and sherpa-onnx helpers, including Vulkan variants. A parent such as OpenWhispr is shown when its process identity, account, session and earlier creation time match. Each helper stays separate in Running apps so a stop request targets the selected executable only. Windows can restrict access. The table covers the current Windows session and some processes have no GPU counters. Open a row's details to see dedicated and shared memory by adapter. Near-zero GPU activity can coexist with resident memory.

A model marked active can be selected before inference starts. The size in a model picker describes a package. Actual GPU allocation can span cards and include runtime buffers and context. System RAM, shared GPU memory, dedicated VRAM and file size are separate measurements. A Windows process counter cannot tell which weights are loaded. Pulse displays the recognized helper and its measured allocations without guessing the model name or attributing all its memory to one model.

Ollama model names are discovered by an HTTP GET to `127.0.0.1:11434/api/ps` without a proxy or redirects. Pulse never starts a server. VRAM is server-reported and placement can be unknown. **Unload model** only applies to confirmed Ollama sessions and can interrupt active work. Pulse checks the exact name before requesting zero keep-alive and verifies absence afterward. No weights are deleted.

In Settings, choose optional Ollama, Hugging Face or ComfyUI libraries. Select **Scan libraries** in AI models. Files on disk are separate from running instances. Managed libraries stay read-only. Large model scans and duplicate comparisons can take time.

## Ask Pulse

Open **Ask Pulse** in the upper right or press **Ctrl+J**. At small sizes, look for the sparkle icon. Try *Why is VRAM high while GPU activity is low?* Press Enter to continue, Shift+Enter to start a new line, or **Stop** to cancel a pending answer. Escape dismisses the panel. **New chat** clears the conversation in Pulse.

### Choose a provider

- **Ollama** and **LM Studio** are discovered on 127.0.0.1, ports 11434 and 1234. Use a local server you trust. Pulse lists available local chat candidates, skips known embeddings and rechecks availability before sending. If a model is missing, make a chat model available in its own app, enable the local server and click **Refresh**. Inference can load weights and change the readings you see. Pulse does not download models for you.
- **ChatGPT · Codex** uses the installed Codex Windows client. [Sign in with ChatGPT](https://developers.openai.com/codex/auth/) in that client. Click **Review & send** and inspect the full request. Only confirm if you want to send it to OpenAI and use your plan allowance. API key mode is disabled. A missing client, expired sign-in or usage limit can prevent an answer.
- **Claude · browser** and **ChatGPT · browser** work with a browser session. Review, then copy and open the destination. Paste and submit when ready. Your text may remain in clipboard history. Replies stay in the browser. This route lets you use Claude directly under [Anthropic's account rules](https://code.claude.com/docs/en/legal-and-compliance).

### What goes into a question

**+ Snapshot** prepares a point-in-time summary. It can include a timestamp, CPU, memory, GPU names and loads, top app names and their measured use, Ollama names and drive space. It omits file listings, executable paths and command lines. Read it, remove anything private and confirm inclusion. A snapshot attaches to one request. Attach a new sample for a current answer.

The last four successful exchanges can be included for follow-ups, including anything a reply quoted from an earlier snapshot. Switch providers or use **New chat** to clear that context. Pulse keeps the conversation in memory. External providers have their own data policies. Use a trusted local server for sensitive questions. Check advice against the dashboard before acting.

## Privacy, reset and removal

The local profile is `%LOCALAPPDATA%\Pulse`. Settings contain folder choices and widget placement. Bounded provider logs contain state changes and timestamps. Monitoring works offline. Optional assistant requests follow the sharing choices above. No driver or elevated service is installed. Access denied means the current account cannot supply a required reading or operation. Refer to Settings for provider diagnostics.

For an offscreen desktop widget, open Pulse again and choose **Settings → Reset widget** while in floating mode. For a full reset, exit Pulse and rename the profile folder. Relaunch to create defaults. To undo the reset, exit again and restore the previous folder name. To uninstall, turn off sign-in launch first and exit. For the installed copy choose **Windows Settings → Apps → Installed apps → Pulse → Uninstall**. For the portable copy remove the extracted folder. Both versions keep your preferences separately in the profile.
