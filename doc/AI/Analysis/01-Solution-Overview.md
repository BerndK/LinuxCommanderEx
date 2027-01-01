# 01 – Solution Overview

## Projects

| Project | Path | Purpose |
|---------|------|---------|
| `LinuxCommanderEx.Core` | [src/LinuxCommanderEx.Core](../../../src/LinuxCommanderEx.Core) | Feature services, executors, parsers, configuration, logging. No dependency on a UI library |
| `LinuxCommanderEx.Tui` | [src/LinuxCommanderEx.Tui](../../../src/LinuxCommanderEx.Tui) | The app (Terminal.Gui 2.6.0, native AOT) |
| `LinuxCommanderEx.Tests` | [tests/LinuxCommanderEx.Tests](../../../tests/LinuxCommanderEx.Tests) | NUnit, Moq, FluentAssertions 7.2 (pinned). Tests Core only |
| `TestApp` | [TestApp](../../../TestApp) | Playground for Terminal.Gui, still part of the solution |

All projects target .NET 10.

## Build and test status (verified on Windows)

- `dotnet build`: succeeds with **2 warnings** (CS8602, possible null reference): [TuiHelper.cs:47](../../../src/LinuxCommanderEx.Tui/Infrastructure/TuiHelper.cs#L47) and [RemoteSystemEditDialog.cs:52](../../../src/LinuxCommanderEx.Tui/Views/RemoteSystemEditDialog.cs#L52).
- `dotnet test`: **504 passed, 0 failed, 3 skipped**. Tests marked `[Explicit]` were not run; they need Linux or a real SSH server.
- `dotnet list package --vulnerable`: no findings.
- The AOT publish was not checked in this analysis.

## Gaps compared with the requirements

Source: [BuildApp.prompt.md](../../../BuildApp.prompt.md). Requirements that are not listed here are fulfilled.

### Features

| Area | What is missing |
|------|-----------------|
| Service management | Run an editor to change the unit file (it is only shown). Split screen with list, status and logs (both are shown in dialogs) |
| Btrfs | Send or receive snapshots to or from **another system**. Only local directories and files work |
| Snapper | Details of a configuration (`get-config`), and changing them. Comparing lists the changed files, but not the changed content |
| User management | Direct commands to add or remove one group for a user. It works by editing the comma-separated group list |

### Cross-cutting

| Requirement | Status |
|-------------|--------|
| Shortcuts to jump to a function, configurable in `shortcuts.yaml` | ❌ The file is delivered but never read. F1 and F3 do nothing in System Info (verified) |
| Version number in the title | ❌ Only shown by the command-line help. The window title is `MainWindow` |
| Test data on Windows | ❌ `UseTestData` and `testdata.yaml` exist but are not connected. See [E1–E5](06-Findings-Bugs.md#e-test-data) |
| Simple and advanced terminals (icons) | 🟡 Icon themes are registered, but no view uses them |
| Unit tests with high coverage | 🟡 Good for Core, none for the UI |
