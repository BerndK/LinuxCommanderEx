# LinuxCommanderEx – Solution Analysis

Analysis date: 2026-12-31 · Base commit: `d7fbaad` ("Fix for command injection").
It replaces the analysis of 2026-12-22 (commit `c59100a`). These documents only contain **open** issues; [09-fixed-summary.md](09-fixed-summary.md) lists what was solved since then.

## Goal of the application

LinuxCommanderEx is a Terminal UI (TUI) that manages a Linux system **locally or remotely via SSH**.
It runs **standard Linux commands**, **parses their text output** into C# models, and shows the results in views for **mouse and keyboard** (Terminal.Gui v2).
New features follow the same pattern: *command → parser → model → view*.

## Documents

| # | Document | Content |
|---|----------|---------|
| 1 | [01-Solution-Overview.md](01-Solution-Overview.md) | Projects, build/test status, gaps compared with the requirements |
| 2 | [02-Architecture.md](02-Architecture.md) | Structure and open architecture issues |
| 3 | [03-Command-Execution-and-Parsing.md](03-Command-Execution-and-Parsing.md) | Open issues of executors and parsers, rules for new commands |
| 4 | [04-UI-Analysis.md](04-UI-Analysis.md) | Open issues of navigation, feedback and views |
| 5 | [05-Security.md](05-Security.md) | Remaining security issues |
| 6 | [06-Findings-Bugs.md](06-Findings-Bugs.md) | Concrete open defects with severity, location and verification status |
| 7 | [07-Code-Quality-Build-Tests.md](07-Code-Quality-Build-Tests.md) | Dead code, documentation drift, build, tests |
| 8 | [08-Recommendations-Roadmap.md](08-Recommendations-Roadmap.md) | Roadmap, **views and features for a fully happy user**, blueprint for new views |
| 9 | [09-fixed-summary.md](09-fixed-summary.md) | Short summary of the solved issues |

The IDs of the earlier analysis are kept (A3, S5, ...), so there are gaps in the numbering. Findings marked **new** were not in it. R1–R3 in document 02 are design topics, not defects.

## Executive summary

The app has grown from 2 to 12 feature views, and no defect with high severity is open. The remaining work is mostly about **robustness of long-running commands**, **comfort**, and **unfinished leftovers**.

**Open issues, most important first**

1. **Escape ends the app** on every main view without asking. One Escape too many after a dialog is enough, and unsaved changes of the SSH settings are lost ([C7](06-Findings-Bugs.md#c-ui)).
2. **Commands can hang forever.** There is no timeout and no SSH keep-alive, and most actions cannot be cancelled ([A11](06-Findings-Bugs.md#a-infrastructure--core), [C9](06-Findings-Bugs.md#c-ui)).
3. **Leaving a view during a change has different effects.** Local and most SSH commands go on unnoticed, while SSH commands with input, e.g. saving `/etc/fstab`, can be aborted in the middle ([A12](06-Findings-Bugs.md#a-infrastructure--core)).
4. **SSH login options are limited:** no key passphrase, no `ssh-agent` and no jump host ([03](03-Command-Execution-and-Parsing.md)).
5. **Secrets:** SSH passwords are still stored as plain text, and changed environment files are visible in the process list while they are written ([05](05-Security.md)).
6. **Unfinished requirements:** configurable shortcuts, test-data mode, version in the title, icon themes, editing unit files ([01](01-Solution-Overview.md#gaps-compared-with-the-requirements)).
7. **Housekeeping:** `BUILD.md` describes a project that no longer exists, a 28 MB archive is tracked in Git, and tests do not run automatically for each push ([07](07-Code-Quality-Build-Tests.md)).
