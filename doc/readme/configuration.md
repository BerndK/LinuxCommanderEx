# Configuration

[← Back to the overview](../../README.md) · [The views](views.md)

- [Command line](#command-line)
- [Files](#files)
- [appsettings.json and settings.json](#appsettingsjson-and-settingsjson)
- [themes.json](#themesjson)
- [remotesystems.yaml](#remotesystemsyaml)

## Command line

The examples are for Linux. On Windows, the program is called `LinuxCommanderEx.Tui.exe`.

```bash
# Manage the local system (Linux), or choose a remote system (Windows)
./LinuxCommanderEx.Tui

# Connect to a remote system (short: -h, -u, -p, -i)
./LinuxCommanderEx.Tui remote --host server.example.com --user root --port 22 --privkeyfile ~/.ssh/id_rsa

# Use a stored system, selected by its name
./LinuxCommanderEx.Tui remote --config server1

# Explicit options override the stored values
./LinuxCommanderEx.Tui remote --config server1 --user admin
```

Choose the first view with `--scenario` (short: `-s`), before or after `remote`:

```bash
./LinuxCommanderEx.Tui --scenario environmentVariables
./LinuxCommanderEx.Tui remote --config server1 --scenario systemInfo
```

Available scenarios (not case-sensitive): `dashboard` (default), `serverOverview`, `systemInfo`, `logs`, `processes`, `services`, `scheduledTasks`, `updates`, `containers`, `users`, `environmentVariables`, `terminal`, `specialFolders`, `files`, `diskUsage`, `disks`, `mounts`, `btrfs`, `snapper`, `network`, `firewall`, `ssh`, `samba`. The option overrides the setting `StartupScenario`. If a remote system has to be selected first, the scenario is shown after the selection.

## Files

| File | Folder | Content |
|---|---|---|
| `appsettings.json` | program folder | Lists the built-in logging defaults as a hint. Replaced by updates and never changed by the app |
| `settings.json` | `~/.linuxcommander` | Your settings. They override the defaults |
| `themes.json` | `~/.linuxcommander` | Your own themes |
| `remotesystems.yaml` | `~/.linuxcommander` | Your remote systems |

On Windows, `~` is `%USERPROFILE%`. The settings are stored per user, so `sudo` may use the ones of root.

**Updating from a version without `settings.json`:** The first start copies `themes.json` and `remotesystems.yaml` from the current directory or the program folder, and takes over the theme and the startup view from the old `appsettings.json`. Existing files in `~/.linuxcommander` are not changed. The old files are kept; delete the old `remotesystems.yaml` if it contains passwords. If the update has already replaced `appsettings.json`, select the theme and the startup view again.

## appsettings.json and settings.json

Both files have the same format. `settings.json` only needs the values that differ from the defaults. Make your own changes there, because updates replace `appsettings.json`.

```json
{
  "AppSettings": {
    "Theme": "Dark",
    "StartupScenario": "dashboard",
    "Logging": {
      "Directory": "",
      "MaxFiles": 5,
      "MaxFileSizeMB": 1
    }
  },
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "LinuxCommanderEx.Core.Infrastructure.SshCommandExecutor": "Debug"
    }
  }
}
```

- `AppSettings:Theme`: Theme of the user interface. It can be selected in the TUI with `Settings > Themes`.
- `AppSettings:StartupScenario`: View that is shown at startup and after connecting to a remote system, see [Command line](#command-line). It can be selected in the TUI with `Settings > Settings`.
- `AppSettings:Logging`: Settings of the log files. If `Directory` is empty, `~/.linuxcommander/logs` is used. A leading `~` and environment variables (`%NAME%`) are supported.
- `Logging:LogLevel`: Minimum log level, for all categories (`Default`) or by category name prefix: `Trace`, `Debug`, `Information`, `Warning`, `Error`, `Critical` or `None`.

Changes in the files take effect after a restart.

## themes.json

Contains the themes that were created with the theme designer, see [Themes](views.md#themes). To share a theme, copy its entry to the file of another installation. Each theme needs all colors in the format `#RRGGBB`. Changes in the file take effect after a restart.

## remotesystems.yaml

Configure remote SSH connections:

```yaml
RemoteSystems:
  - Name: "server1"
    Host: "server1.example.com"
    Username: "admin"
    Port: 22
    PrivateKeyPath: "~/.ssh/id_rsa"
    HostKey: "SHA256:..."   # optional
```

The easiest way is `Settings > Remote System`, see [Remote Systems](views.md#remote-systems). Instead of `PrivateKeyPath`, a `Password` can be set. It is stored as plain text, so prefer a key. The app warns you before it saves a password. If both are set, only the key is used.

A leading `~` in `PrivateKeyPath` stands for the home directory of the user who runs the app, on Linux and on Windows. `~otheruser` is not supported.

On Linux, the app saves the file with the permissions `0600`, so that only you (and root) can read it. If you create it yourself, or if it was last saved by an earlier version, run `chmod 600 ~/.linuxcommander/remotesystems.yaml`. On Windows, the file inherits the permissions of your user profile, which other users cannot read, except administrators.

`HostKey` is the SHA256 fingerprint of the server's host key, or its public key. If it is set, only this key is accepted. If it is missing, the app uses `~/.ssh/known_hosts` and asks you to confirm the key of an unknown server, see [Remote Systems](views.md#remote-systems).

Each system needs a unique `Name` (not case-sensitive). Several systems can have the same `Host`, e.g. with different users.
