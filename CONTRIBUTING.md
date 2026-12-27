# Contributing to Pulse

Try the [build and test commands](README.md#build-and-verify) on a Windows 11 x64 desktop. Open a focused pull request with the observed problem, the change and a way to reproduce it. For UI work, include a screenshot from the synthetic test host at both the standard and minimum sizes.

## Where changes belong

- `Pulse.Core` defines shared measurements, selections and diagnostic summaries.
- `Pulse.Windows` reads Windows and GPU counters.
- `Pulse.Storage` handles scans and cleanup safeguards.
- `Pulse.Integrations` talks to optional providers.
- `Pulse.App` is the WPF dashboard and taskbar UI.

## Test boundaries

Use disposable data and test child processes. Keep unknown measurements distinct from zero. Check per-process readings against process lifetime and adapter identity. A memory allocation alone cannot prove active work.

Use test doubles for chat, recycle operations and process actions. The normal test suite does not submit cloud prompts. A live provider check requires a willing account owner. Run real Recycle Bin tests only in an isolated disposable Windows account. Record missing hardware and blocked checks in the test summary.

Keep prompts, logs, file lists, personal paths, real screenshots, local configuration and credentials out of contributions. Remove identifying details from bug reports. Include the Windows build, relevant GPU models, app version and a small synthetic reproduction when possible.
