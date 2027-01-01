# 05 – Security Analysis

The app runs administrative commands, often as root. All critical and high findings of the first analysis are fixed, except the encryption of stored passwords.

| ID | Open finding | Severity |
|----|--------------|----------|
| S3 | SSH passwords are stored as plain text | Medium (mitigated) |
| S9 | Environment files are visible in the process list while they are written (new) | Medium |
| S5 | No support for `sudo` with a password, which leads to weaker setups | Medium |
| S1 | Quoting relies on discipline | Low (hardening) |
| S10 | Command output is logged at level Debug (new) | Low |
| S6 | Personal host name, user name and key path in the repository | Low |

## S3. Plain-text SSH passwords

`remotesystems.yaml` contains passwords without encryption. The file is in the user folder with permissions `0600`, and the app warns before saving a password. A file that was saved by an earlier version keeps its permissions until the next save.

**Recommendation:** offer *Ask when connecting* as an alternative to saving. Then use the storage of the system: DPAPI on Windows, Secret Service (libsecret) on Linux. Support for `ssh-agent` and key passphrases makes passwords unnecessary for most users.

## S9. Environment files are visible in the process list (new)

`EnvironmentVariableService.WriteFileAsync` puts the complete new content of `/etc/environment` or `~/.bashrc` Base64-encoded **into the command line**. Base64 is no protection: during the write, every local user of the managed system who can see the process list can read it, and such files often contain tokens. The same applies to values passed to `systemctl set-environment`, but systemd makes those readable anyway.

**Recommendation:** pass the content through `ScriptOptions.Input`, as `ConfigFileStore` does. See [A15](02-Architecture.md#a15-two-ways-to-write-configuration-files-new).

## S5. Privileges

Commands use `sudo -n`, and a failure explains that root or passwordless `sudo` is needed. Users whose `sudo` asks for a password cannot change anything. They have to log in as root or allow passwordless `sudo`, and both are less secure.

**Recommendation:** ask for the password once per session, keep it only in memory, and pass it to `sudo -S` through the standard input. Commands that already use the input need care: run `sudo -S -v` first, and note that the cached permission may not apply to other sessions without a terminal (`timestamp_type`).

## S1. Quoting (hardening)

All values are quoted or checked today. New code can still forget it, because scripts are normal strings.

**Recommendation:** an interpolated string handler for scripts that quotes every inserted value automatically, with an explicit exception for trusted parts.

**Comment:** kind of 'fixed' - added that to memory to make sure that future implementations will respect this.

## S10. Command output in the log (new)

At level Debug, the output of all commands that are not marked as sensitive is written to the log, e.g. the process list with its arguments, which may contain passwords. The log files have the default permissions of the user.

**Recommendation:** shorten the output in the log, and create the log folder with permissions `0700`.

**Comment:** there are already sensitive actions, the remaining should not contain passwords or keys!

## S6. Personal data in the repository

- [SshClientTests.cs](../../../tests/LinuxCommanderEx.Tests/Infrastructure/SshClientTests.cs): host, users and the path of a private key. Read them from environment variables instead.
- [appsettings.json](../../../src/LinuxCommanderEx.Tui/appsettings.json): the host name is delivered with the app, although the key is unused.
