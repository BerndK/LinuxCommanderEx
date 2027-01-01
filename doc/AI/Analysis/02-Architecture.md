# 02 – Architecture

## Structure

```mermaid
flowchart TB
  subgraph Tui["LinuxCommanderEx.Tui"]
    P[Program] --> MW[MainWindow]
    REG[ScenarioRegistry] -->|menu, settings, --scenario| MW
    MW --> V[Feature views<br/>ManagementView / TabbedManagementView]
    MW --> F9[System selection F9]
  end
  subgraph Core["LinuxCommanderEx.Core"]
    FS[Feature services, transient]
    CEP[CommandExecutorProvider]
    EX{{ICommandExecutor}}
    SCR[ShellScript<br/>sh, LC_ALL, PATH, sudo -n]
    HK[HostKeyVerifier]
    CFS[ConfigFileStore<br/>check, backup, write]
  end
  V --> FS --> EX
  FS --> CFS --> EX
  F9 --> CEP -->|current executor| EX
  EX --> SCR
  EX -.Local / SSH / TestData / Null.- CEP
  CEP --> HK
```

A view is resolved from DI for each display, together with its services, so it always works with the current system. `ScenarioRegistry` is the single list of views for the menu, the settings and the command line.

## Open findings

### R1. Connection lifetime

- No keep-alive (`SshClient.KeepAliveInterval`). A connection that was dropped silently is only noticed when a command fails, or not at all, see [A11](06-Findings-Bugs.md#a-infrastructure--core).
- There is no *Disconnect* action.
- The file browser opens its own SFTP connection per pane and a further SSH connection if it needs commands. This is simple and robust, but each one needs a new login.

### R2. The capabilities of the system are unknown

The menu line shows the system and its distribution, but the app does not know what the system can do. The user finds out by opening a view:

- Btrfs, Snapper and Samba are always in the menu, also if the programs are missing. Btrfs then shows "Loading failed" (verified).
- Whether root or passwordless `sudo` is available is only noticed when an action fails.

**Recommendation:** probe once after connecting (`id -u`, `sudo -n true`, `command -v ...`, systemd, package manager) and keep the result with the managed system. Mark unavailable views in the menu, and show the rights in the menu line. This is also the base for a sudo password dialog.

### R3. Unused configuration

| Item | Status |
|------|--------|
| `appsettings.json` | `SshHost`, `SshPort`, `SshUsername`, `SshPassword`, `TestDataFile` belong to no property. `UseTestData` is bound but never read |
| `AppSettings.RemoteHost`, `AppSettings.UseTestData` | Never read |
| `ShortcutsConfig`, `shortcuts.yaml` | Never loaded |
| `testdata.yaml`, `CommandExecutorProvider.UseTestData` | Never used |

Either connect these parts or remove them.

### A14. Closed views stay in memory (new)

Views and executors are disposable transients that are resolved from the **root** container. The container keeps a reference to each of them until the app ends, also after `Dispose` (verified with a small program). Each change of the view therefore keeps the old view with its data, e.g. a long list of units.

**Recommendation:** create views with `ActivatorUtilities.CreateInstance`, which does not track them, or in a DI scope per view that is disposed with the view. With a scope, the shared `ICommandExecutor` must not be disposed; a comment in [Program.cs](../../../src/LinuxCommanderEx.Tui/Program.cs) already warns about this.

### A15. Two ways to write configuration files (new)

`EnvironmentVariableService` has its own reading, writing and backup code instead of `ConfigFileStore`. It therefore lacks advantages of the other views: no preview of the changed lines, no check whether the file was changed in the meantime, and the content is part of the command line ([S9](05-Security.md#s9-environment-files-are-visible-in-the-process-list-new)).

**Recommendation:** extend `ConfigFileStore` with an option for files that do not need root, and use it here, too.
