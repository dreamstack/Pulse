# Test and release contract

The acceptance matrix is a list of required checks. It contains no passing results at handoff. Mirror the cases in tests/fixtures/acceptance.json. Build actual assertions for rules and integration paths. Document an observed result for visual, hardware and performance checks. Associate a test name or evidence file with each ID.

## Execution order

1. Inspect the Windows host, installed SDKs, available restore sources and interactive desktop. Set up the solution and pin a supported .NET 10 SDK. Build in the existing root. A non-Windows host may run portable rule tests, compile supported targets or prepare Windows scripts. Never label those activities an actual Windows run.
2. Write scripts/Build.ps1, Test.ps1, Publish.ps1 and Verify.ps1. Resolve paths relative to the script directory. Use noninteractive operation, check every native exit code, fail on test failure and make reruns safe. Keep generated data in artifacts/ and owned temporary roots. Do not change global execution policy.
3. Run the commands below from the project root. Support the script arguments shown. A clean restore creates the initial package locks and repeat restores verify them. Separate portable, Windows and UI suites to avoid hidden skips. Use a real child test harness and isolated WPF host. No package step may erase previous evidence.
4. Fix failures before sign-off. Rerun targeted tests, then all appropriate suites and reverify the final build. If a host capability is absent, preserve every runnable result. Include exact commands to finish the blocked case on a compatible host.

```powershell
dotnet --info
./scripts/Build.ps1 -Configuration Release
./scripts/Test.ps1 -Suite All -Configuration Release
./scripts/Publish.ps1 -Runtime win-x64
./scripts/Verify.ps1 -Runtime win-x64
```

Implement the equivalent of these baseline commands. Use an explicit solution file and a compatible test runner. Adapt logging arguments to the pinned runner if needed.

```powershell
dotnet restore ./Pulse.slnx
dotnet build ./Pulse.slnx -c Release --no-restore
dotnet test ./Pulse.slnx -c Release --no-build --logger trx --results-directory ./artifacts/test-results
dotnet publish ./src/Pulse.App/Pulse.App.csproj -c Release -r win-x64 --self-contained true -p:PublishTrimmed=false -o ./artifacts/publish/win-x64
```

## Isolation requirements

The test harness owns a unique temporary root, synthetic profile and manifest of created files and child processes. Refuse any test action whose target cannot be proven to belong to that run. Use real locked files and tiny disposable files, never the example gigabyte counts on disk. Use injected faults where real OS changes are unsafe. Do not clear any user's Recycle Bin, close real apps, change the live startup entry, run uninstallers or unload real models. Only read live metrics. Use fixture-only UI evidence without third-party windows. Keep sensitive raw results local.

## Required checks

| ID | Suite | Exercise | Expected outcome |
| --- | --- | --- | --- |
| A01 | Unit | Load dashboard.json and change sort and minimum size. | A shows Ollama first, disk sort puts ComfyUI first, minimum 100 GB leaves ComfyUI and Unreal Engine. Clear restores default. |
| A02 | Unit | Reverse numeric sort, add unknowns, tied names and multiple PIDs. | Unknown stays last, tie order is stable and an installation is counted once. Search and GPU filters compose. |
| A03 | Unit | Swap device enumeration order and include shared resources, missing counters and a sentinel. | Adapter A shows 32 GiB free. B ranks Blender then Chrome. Device totals remain independent. No false zero or enormous sentinel value. |
| A04 | Unit | Replay zero interval, counter reset, resume, stale samples and high combined engine activity. | No divide-by-zero, impossible utilization or fabricated chart line. Gaps and stale readings have labels. |
| A05 | Unit | Replay the cleanup boundaryCases and toggle the threshold, alerts and units. | Equality and one byte below are quiet. One byte above warns. Disabling hides the warning. Manual review remains available. |
| A06 | Unit | Apply cleanup.json from a fresh scan through selection and rescan. | Start empty. Show 18.6 GB tracked, 8.6 GB over, 15 GB eligible, 12.6 GB selected and 3.6 GB locked. After success 6 GB remains and warning clears. |
| A07 | Unit | Simulate partial scans, one failed move, cancellation during scan and confirmed action submitted twice. | A partial result cannot falsely clear the warning. Only one action runs. Counts match actual outcomes and a later scan reconciles them. |
| A08 | Unit | Use storage.json to test totals, aliases, size filters and selection after a sort. | 1.4 TB used. Aliases count once at 6,144 bytes total. Above 20 GB selects the three expected rows. Selection follows file identity. |
| A09 | Unit | Inject PID reuse, pointer-down reorder, unknown owner, critical, protected, self and foreign targets. | No action is issued for ineligible or changed identities. A group cannot silently end other members. |
| A10 | Unit | Mock a busy or offline model server, concurrent model exit, successful unload and a rejected request. | Only the intended model is targeted. No deleted files, external calls or invented memory breakdown. Success requires a fresh list. |
| A11 | Unit | Try old and corrupt settings, an orphan monitor, rescaled display, startup denied and invalid threshold. | Settings recover safely, bounds stay visible, alerts persist and sign-in stays opt-in. No real profile is changed. |
| A12 | Unit | Test duplicate detection with equal sizes, distinct bytes, equal content and aliases. Simulate move conflicts. | Only distinct identical files count. No forced overwrite, automatic removal, or mutation of a managed model. |
| A13 | Unit | Inject file age, changed identity, protected root, excluded recovery file, unsupported recycle and interrupted actions. | Skip every unsafe candidate. No permanent-delete fallback, successful false report or directory-wide deletion. |
| A14 | Unit | Simulate high and low VRAM readings, missing temperature, unavailable power and a provider restart. | Only one notification per crossing, separate per device. Re-arm below the reset point. No false Temp notification. |
| W01 | Windows | Sample live CPU, RAM, process I/O and at least one adapter under the current user. Compare timestamped observations with Windows. | Source, units, stable identity and trend make sense. Record discrepancies, permissions and sampling windows without exporting private process lists. |
| W02 | Windows | Launch an owned harmless helper. Test graceful close, explicit immediate End, exited PID and access denied via injected failure. | Only the registered child can be stopped. Exit is observed. Handle count stabilizes. Never use the user's software. |
| W03 | Windows | Enumerate a generated tree with spaces, Unicode, long paths, empty files, hard links, unavailable paths and a loop fixture. | No traversal outside the root. No double count. Cancellation returns promptly. Handle unsupported link creation in a separate double and report the gap. |
| W04 | Windows | In an isolated disposable Windows test profile, recycle a tiny owned fixture and confirm its exact Recycle Bin item. Inject full or unavailable recycle conditions. | Only the test file moves. No bin emptying, overwrite or permanent fallback. Skip real recycle if isolation or safety cannot be verified. |
| W05 | Windows | Use an owned locked file and replace another after preview, then simulate a parent swap. Cancel an eligible move and try an existing destination. | Outdated, locked and escaped items survive. No file outside the manifest changes. The partial report and refreshed totals agree. |
| W06 | Windows | Exercise Ollama through a local stub for listing, unload, busy, timeout and redirects. Test offline model inventory with small fixture roots. | Verify method, target, keep_alive zero and refresh. Disallow redirects and external traffic. No real model unload. Missing provider leaves the app usable. |
| W07 | Windows | Inspect installed app inventory read-only. Use fakes for startup, Windows Settings navigation and uninstall handoff. | No real registry writes in tests, arbitrary uninstall commands or elevated helper. On-disk estimate is traceable and cannot include an unrelated root. |
| U01 | UI | Capture normal and warning overviews. Exercise keyboard navigation, search, columns, reset, missing readings and row expansion. | Native controls work, mint order indicator is visible, End has the correct accessible name and focus remains stable on refresh. |
| U02 | UI | Drag, resize, pin, collapse and expand the same widget over a test window. Change opacity, monitor and DPI, then relaunch. | One window remembers state and stays above an ordinary window while pinned. It remains recoverable after a display disappears. |
| U03 | UI | Close the dashboard, reopen it from the widget, launch a second instance, then use tray Exit. | One process and widget remain until Exit. No duplicate sampler or window. Tray, timers and child resources are released. |
| U04 | UI | Open Temp from each warning surface. Change and persist the threshold. Deselect all, select the two sample categories, cancel, then confirm against the fake adapter. | All routes open one panel. Review is disabled for an empty plan. Locked items cannot be selected. No changes on cancel. Alert disappears only after a valid rescan. |
| U05 | UI | Drill into treemap and breadcrumbs, filter files, inspect selection, open model and GPU tabs and exercise provider absence. | File list, device scope and enabled actions follow selections. Unknowns have explanations. Every visible command works or explains why disabled. |
| U06 | UI | Compare five reference states at 100%, 150% and 200% scale. Include a 1366 × 768 work area and a large display. | No clipping, inaccessible confirmation, focus theft or overlapping text. Capture only synthetic Pulse UI. Record any emulated versus physical display tests. |
| H01 | Hardware | On a Windows GPU host compare busy and idle process readings and temperature with available independent read-only tools. | Document adapter ID, driver, sample times and direction of change. Investigate material mismatches. Do not require the process sum to equal the device total. |
| H02 | Hardware | With two physical GPUs, change selection and observe a workload on each. Test loss or absence of one via simulated enumeration. | No cross-assignment. A fixture cannot pass the physical check. Record blocked if the second card or workload is missing. |
| H03 | Hardware | If a local Ollama service is already active, perform a read-only running-model check. | List agrees with the local service and no generation, model load or unload occurs. Record unavailable live verification separately from the stub. |
| P01 | Performance | Measure cold launch, five-minute idle resource usage and a long bounded-history run. Repeat opening and closing the dashboard 30 times. | Report time, normalized CPU, private bytes and handles against section 2. No sustained leak or duplicate sampling. Investigate regressions and rerun. |
| P02 | Performance | Use a generated metadata set of 100,000 files. Filter, scroll, update GPU data and cancel a scan during work. | No frozen UI. Progress and live samples continue. Target cancellation acknowledgment within 1 s. Record actual duration and data scale. |
| R01 | Release | Perform clean restore, Release build, tests, self-contained publish and inspect contents. | No unaddressed build or test errors, sample data, developer files, credentials or missing runtime assets. Log versions and counts. |
| R02 | Release | Extract the published ZIP into a new directory containing spaces. Verify SHA-256. Run offline as a standard user on Windows x64. | The extracted app opens, updates live readings, restores from widget and exits cleanly. Record signing state and exact paths. No SDK needed at runtime. |

## Evidence and final package

- Write artifacts/ACCEPTANCE.md with host OS and build, SDK, GPU and driver capability, command log and exit codes, actual test counts, each case ID, status, observed result and evidence path. Allowed statuses are PASS, FAIL, BLOCKED and NOT RUN. Reconcile the full list to acceptance.json and list automated test counts separately. Skips cannot count as passed.
- Store test logs, synthetic screenshots, performance numbers and any differences in the paths shown in PROJECT_TREE.md. Compare real hardware only when available. Describe known limitations for data sources, cache safety, high DPI, alerts and missing devices.
- Produce a portable self-contained win-x64 folder and ZIP from a fresh publish directory. Include launch, uninstall, privacy, recovery and license notices. Do not bundle tests, mocks, personal data, private logs or reference images. Compute a SHA-256 checksum of the ZIP and recheck it. Never claim a signature without a verified signing step.
- Verify.ps1 must check the manifest, archive, checksum, actual published app launch and every case status. Any unresolved check must produce an incomplete report. Keep an unverified build labeled as such. Give precise recovery steps. A working build can be shared locally for inspection without claiming that all hardware checks passed.
- Only report full completion after all specified checks pass on the appropriate host. Otherwise identify working features, failures, blockers, impact and minimum remaining verification. Return the actual paths of the EXE, ZIP, checksum, report, screenshots and user guide. Do not upload externally.
