# 03 – Command Execution and Parsing

Scripts now run with `sh`, a fixed locale and a complete path, and failures contain the error text. The open points are about commands that take long, and about less common systems.

## 1. Executors

| Executor | Open issue | Recommendation |
|----------|------------|----------------|
| Local and SSH | **No timeout.** A command that hangs, e.g. on a dead NFS server, blocks its view | Default timeout in `ScriptOptions`, longer or none for installing and sending snapshots |
| [LocalCommandExecutor](../../../src/LinuxCommanderEx.Core/Infrastructure/LocalCommandExecutor.cs) | Cancelling only stops waiting. The process goes on | `process.Kill(entireProcessTree: true)` for commands that only read |
| [SshCommandExecutor](../../../src/LinuxCommanderEx.Core/Infrastructure/SshCommandExecutor.cs) | Without input, a running command is deliberately not aborted. **With** input, the cancellation token is passed on, so it can be aborted | Decide by the kind of command: reading may be aborted, changing never |
| SSH | `SshCommand` is not disposed | `using` |
| SSH | No keep-alive | Set `KeepAliveInterval`, e.g. 30 seconds |
| [SshConnection](../../../src/LinuxCommanderEx.Core/Infrastructure/SshConnection.cs) | No passphrase for private keys, no `ssh-agent`, no `~/.ssh/config`, no jump host. | Ask for a passphrase when it is needed |
| [TestDataCommandExecutor](../../../src/LinuxCommanderEx.Core/Infrastructure/TestDataCommandExecutor.cs) | Prefix matching depends on the order, and the exit code is always 0 | Exact keys, optional exit code |

## 2. `CommandParserHelper`

[CommandParserHelper.cs](../../../src/LinuxCommanderEx.Core/Infrastructure/CommandParserHelper.cs). At the moment only System Info uses it, and only for texts, so none of these issues has a visible effect today:

- Numbers and dates use the current culture. With `de-DE`, `"15.3"` becomes `153` (verified). The app itself uses the invariant culture.
- `int?` and other nullable types stay `null` (verified), and conversion errors are swallowed.
- The `Regex` and the property list are created again for each call.
- The `Raw`, `Single` and `Dictionary` variants of `ICommandExecutor` are not used by any service. Removing them would make the interface much smaller.

## 3. Rules for new commands

1. **Prefer machine-readable output:** `ip -j`, `lsblk --json`, `findmnt --json`, `systemctl show -p`, `journalctl -o json`, `snapper --csvout`, `/proc/*`.
2. **Quote every value** with `ShellHelper.Quote`, and put values that could look like an option behind `--`.
3. **Send secrets through the standard input** (`ScriptOptions.Input`) and set `IsSensitive`.
4. **Declare the needs** with `ScriptOptions`: `RootOptional` or `RootRequired`, and `RequiredTool`.
5. **Filter in C#, not with pipes.** In a pipe, only the exit code of the last command counts.
6. **Test the parser** with real output of several distributions.

## 4. Per-feature review

| Service | Command | Open problem |
|---------|---------|--------------|
| SystemInfo | `top -bn1` | The first output is based on the time since boot, not on the current load. Read `/proc/stat` twice instead |
| SystemInfo | `free -b \| grep Mem` | A line with only three columns causes an exception that hides **all** system information (verified) |
| SystemInfo | `ip -4 addr \| grep` | IPv6 addresses are missing. Use `ip -j addr` |
| SystemInfo | `df -hT` | Shows virtual filesystems, too. Sizes are texts, so usage cannot be compared or shown as a bar |
| SystemInfo | `uptime -p`, `ps aux --sort`, `top` pattern | Do not work with BusyBox (Alpine). Read `/proc/uptime`, `/proc/stat` and `/proc/[pid]` |
| Services | `journalctl` | Returns the formatted text. `-o json` would allow colors, filters and a follow mode |
