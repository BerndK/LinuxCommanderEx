# 09 – Summary of the Fixed Issues

Compared: analysis of 2026-12-22 (`c59100a` plus uncommitted changes) with `d7fbaad` of 2026-12-31. The IDs are those of the first analysis.
Fixes were confirmed by reading the code, by the tests, and partly in the running app. SSH was not tested against a real server.

| | 2026-12-22 | 2026-12-31 |
|---|---|---|
| Views for managing the system | 2 (1 of 7 required areas) | 12 (all 7 areas) |
| Tests | 17 passed, 1 failed | 504 passed, 0 failed, 3 skipped |
| Known vulnerable packages | 1 | 0 |
| Open defects with severity H | 7 | 0 (6 fixed, D1 rated lower) |

## Fixed

- **Switching systems (A1, A5, B4, C1):** services always use the selected system, old connections are closed, and views are switched on the UI thread. `F9` switches directly, and the current system is shown in the menu line.
- **Startup (A2, A3 partly):** no hard-coded host. The command line (`remote`, `--scenario`) and the stored systems work, and `-p` is no longer used twice.
- **Command execution (A6 partly, A9, D12):** safe passing of commands, fixed locale and path, optional `sudo -n`, standard input for data. Errors contain the reason and reach the user.
- **Security:** command injection (S1), passwords in the log and in the process list (S2, S8), host key check with `known_hosts` (S4), vulnerable package (S7). Stored passwords are better protected (S3), but not encrypted.
- **Parsers:** units with status symbol and units that are not loaded (D4–D6), Snapper as CSV (D7, D8), users with `getent` (D9, D10), Btrfs devices, usage and snapshots (D11).
- **Remote systems (B1, B2, B5):** identified by name, stored in the user folder, name and host shown in the list.
- **Key path (A13, fixed after `d7fbaad`):** a leading `~` in `PrivateKeyPath` and `--privkeyfile` is replaced by the home directory. The stored value is not changed.
- **UI (C2, C4–C6):** debugging leftovers removed, loading and closing of views corrected, themes with a designer, sortable tables, resizable panes.
- **Tests (E4):** tests that need a real server no longer run by default. All feature services have tests.
- **Project:** the old UI projects are removed from the source tree, AOT is active with generated YAML code, and README and user documentation are rewritten.
- **Release (07, fixed after `d7fbaad`):** a GitHub workflow, started manually, tests, builds and releases the app for Windows (x64) and Linux (x64 and ARM64).

## Not or only partly fixed

- **Partly fixed**, the open part remains in the other documents: A3 (`remote -h`), A4 (`SshCommand`), A6 (timeout, stopping processes; now A11), A8, B3, C3 (title and version), S1 (hardening), S3 (encryption), S5 (`sudo` with password), S6 (test and `appsettings.json`).
- **Unchanged:** A7, A10, D1–D3, E1–E3, E5. D1 was a crash with severity H. It is now L, because only unusual output of `free` triggers it.
