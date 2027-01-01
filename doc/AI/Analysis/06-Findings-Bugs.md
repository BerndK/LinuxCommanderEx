# 06 – Findings: Open Defects

Severity: **H** = wrong result, crash or feature broken · **M** = problem in common situations · **L** = minor or cosmetic.
Verification: ✔ = reproduced with a scratch program or in the running app · 👁 = by code reading only.

There is no open defect with severity H.

## A. Infrastructure / Core

| # | Sev | Ver | Location | Finding |
|---|-----|-----|----------|---------|
| A11 (new) | M | 👁 | [SshCommandExecutor.cs](../../../src/LinuxCommanderEx.Core/Infrastructure/SshCommandExecutor.cs), [LocalCommandExecutor.cs](../../../src/LinuxCommanderEx.Core/Infrastructure/LocalCommandExecutor.cs) | No timeout and no SSH keep-alive. If the network fails silently, a command can wait for a very long time, and the view stays at "Loading...", also for *Refresh*. Opening the view again helps only if the connection is recognized as lost |
| A12 (new) | M | 👁 | same, [ManagementView.cs](../../../src/LinuxCommanderEx.Tui/Views/ManagementView.cs) | Leaving a view cancels its action. A local command and an SSH command without input go on, but their result is never shown. An SSH command **with** input gets the cancellation, so saving a configuration file can be aborted. The backup `.lxc-bak` remains in this case |
| A14 (new) | L | ✔ | [Program.cs](../../../src/LinuxCommanderEx.Tui/Program.cs), [MainWindow.cs](../../../src/LinuxCommanderEx.Tui/MainWindow.cs) | Closed views and old executors stay in memory until the app ends. See [02 › A14](02-Architecture.md#a14-closed-views-stay-in-memory-new) |
| A3 | L | ✔ | [CommandLine.cs](../../../src/LinuxCommanderEx.Core/CommandLine.cs) | `remote -h` reports a missing argument instead of showing the help, because `-h` means `--host` |
| A4 | L | 👁 | `SshCommandExecutor` | `SshCommand` is not disposed |
| A7, A8 | L | ✔ | [CommandParserHelper.cs](../../../src/LinuxCommanderEx.Core/Infrastructure/CommandParserHelper.cs) | Culture-dependent numbers, no nullable types. Without effect at the moment, see [03](03-Command-Execution-and-Parsing.md#2-commandparserhelper) |
| A10 | L | ✔ | [FileLoggerProvider.cs](../../../src/LinuxCommanderEx.Core/Logging/FileLoggerProvider.cs) | The size limit does not hold: rotations within the same second continue the same file, and characters are counted instead of bytes. In a test with a limit of 1 MB, one file got 6.1 MB. The cleanup sorts by creation time, which is unreliable on Linux |

## B. Remote systems

| # | Sev | Ver | Location | Finding |
|---|-----|-----|----------|---------|
| B3 | M | ✔ | [RemoteSystemConfigService.cs](../../../src/LinuxCommanderEx.Core/Configuration/RemoteSystemConfigService.cs) | An unreadable `remotesystems.yaml` looks like an empty list. The reason goes to `Console.WriteLine`, which can also damage the screen. Show it in the view and write it to the log. The file itself is not overwritten |
| B6 (new) | M | 👁 | [RemoteSystemListView.cs](../../../src/LinuxCommanderEx.Tui/Views/RemoteSystemListView.cs) `OnTestConnection` | `async void`, not cancelled when the view is closed. The result is then shown with `this.App!` of a removed view. If `App` is null there, the exception is unhandled and can end the app. The reaction was not tested |

## C. UI

| # | Sev | Ver | Location | Finding |
|---|-----|-----|----------|---------|
| C7 (new) | M | ✔ | [MainWindow.cs](../../../src/LinuxCommanderEx.Tui/MainWindow.cs) | Escape on a main view ends the app without a question. Unsaved SSH settings are lost |
| C8 (new) | M | 👁 | [SystemInfoView.cs](../../../src/LinuxCommanderEx.Tui/Views/SystemInfoView.cs) | Parts that failed are marked as loaded. CPU then shows `0.00%`, memory `0 B / 0 B` |
| C9 (new) | M | 👁 | `ManagementView` | No way to cancel a running action, and buttons are ignored silently while it runs |
| C3 | L | ✔ | `MainWindow` | Title `MainWindow`, no version |
| C10 (new) | L | 👁 | [FormDialog.cs](../../../src/LinuxCommanderEx.Tui/Views/FormDialog.cs) | Dialogs do not scroll. The one for Samba shares needs 25 rows and is cut off in a terminal with 24 |

## D. Feature services

| # | Sev | Ver | Location | Finding |
|---|-----|-----|----------|---------|
| D2 | M | 👁 | [SystemInfoService.cs](../../../src/LinuxCommanderEx.Core/Features/SystemInfo/SystemInfoService.cs) | The CPU usage comes from the first output of `top`, which is based on the time since boot |
| D3 | L | 👁 | `SystemInfoService` | Uptime, CPU and processes do not work with BusyBox (Alpine) |
| D13 (new) | L | 👁 | `SystemInfoService` | IPv6 addresses are not shown |
| D1 | L | ✔ | `SystemInfoService.LoadMemoryInfoAsync` | Checks for 3 columns but reads the 4th. Normal output has more, but if it does not, the whole view fails. The check must be `>= 4` |

## E. Test data

The test-data mode cannot be started, so these defects have no effect until it is connected.

| # | Sev | Ver | Finding |
|---|-----|-----|---------|
| E3 | M | 👁 | [testdata.yaml](../../../src/LinuxCommanderEx.Tui/testdata.yaml) is never loaded by the app |
| E1 | L | ✔ | The key `df -h` does not match the command `df -hT`: no disks |
| E2 | L | ✔ | The lines for `ip` lack the leading spaces that the pattern needs: no addresses |
| E6 (new) | L | ✔ | No data for the versions of the programs, and none for Btrfs, Snapper, SSH, Samba, mounts and environment variables |
| E5 | L | 👁 | Prefix matching depends on the order, and errors cannot be simulated |
