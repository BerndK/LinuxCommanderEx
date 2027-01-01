---
name: shell-script-conventions
description: Rules for every new or changed feature/service that runs commands through ICommandExecutor - quote values, "--" before operands, validate names, secrets only through Input
metadata:
  type: feedback
---

Scripts for `ICommandExecutor` are normal interpolated strings, so nothing enforces quoting (finding S1 in `doc/AI/Analysis/05-Security.md`). Apply these rules to every new or changed service in `src/LinuxCommanderEx.Core`:

- Insert every value that is not a constant with `ShellHelper.Quote`, also values read from the managed system (file names, mount points, service names).
- Put `--` before operands where the command supports it: quoting does not stop a value like `-rf` from being taken as an option.
- Quoting does not protect the format a command reads: check values for `:` and line breaks if they go into lines such as `user:password` for `chpasswd`. Check names of new users and groups with `AccountName.IsValid`.
- Pass secrets and file contents through `ScriptOptions.Input` with `IsSensitive = true`, never in the script, because command lines are visible in the process list. Write configuration files with `ConfigFileStore`.
- Add unit tests with hostile values (`'`, `$(...)`, `;`, leading `-`, line break).

**Why:** All values are quoted or checked today, but the app often runs as root, and one forgotten value in new code is a command injection. The user wants this kept in mind for future features and services.

**How to apply:** Check each `{...}` in a script before finishing a service. If an interpolated string handler that quotes automatically is introduced (the recommendation of S1), update this note.
