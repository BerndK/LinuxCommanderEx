---
name: tui-test
description: Build, run and drive the LinuxCommanderEx terminal UI (Terminal.Gui) in tmux inside WSL, and read its screen as text. Use when asked to run, try or check the TUI, or to verify a change to a view, menu, dialog, key binding or theme in the real app.
---

# Drive the TUI

Run from the repository root with the Bash tool (Git Bash). `tui.sh` handles WSL and tmux.

```bash
T=.claude/skills/tui-test/tui.sh
bash $T build                 # self-contained linux-x64 build, written outside the repository
bash $T start 100x30          # fresh start, prints the full screen; app arguments may follow
bash $T keys F10 Down Enter   # sends keys, prints the changed lines (or the new screen)
bash $T type "some text"      # literal text
bash $T click 10 4            # left click at column, row (1-based); a third argument 2 double-clicks
bash $T drag 10 15 10 20      # drags with the left button from column, row to column, row
bash $T wait "Kernel" 15      # waits for text that loads asynchronously
bash $T screen                # full screen (--color adds ANSI codes, much larger)
bash $T stop                  # always do this at the end
```

- Rebuild after every code change; `start` does not build.
- Prefer the diff from `keys` and `type`; call `screen` only when the layout matters.
- Key names are tmux names: `Up Down Left Right Home End PageUp PageDown Enter Escape Tab BTab Space BSpace DC` (Delete), `F1`..`F12`, `C-x` (Ctrl), `M-x` (Alt).
- `F10` opens the menu bar. Menu order is defined in `src/LinuxCommanderEx.Tui/MainWindow.cs`.
- If the app ends, the script prints its exit status and stderr.

## Safety

- In WSL the app manages the **WSL system itself** as the local machine. Do not trigger actions that change it.
- Do not connect to a remote system (`remote ...` or the Remote System view) unless the user asked for that system.
- Each `start` uses a new working directory and an empty home directory (`HOME`), so saved settings and remote systems are discarded and the
  user's own files are not touched.

- To test actions that change the system, use a disposable WSL distribution: set `TUI_DISTRO` to its name.
  It needs `tmux`. Create and remove it only if the user has agreed.

## Limits

- This checks a Linux build without native AOT, not the AOT build and not rendering or keys in Windows Terminal.
- Report what the screen showed. A check that was not run is not a pass.

## Other apps

Set `TUI_PROJECT` (csproj path relative to the repository root) and `TUI_RUNFILES` (files to copy to the working
directory). The script expects to be in `<repo>/.claude/skills/<name>/`.

## Requirements

WSL with `tmux`, and a Windows .NET SDK that can build the project. WSL needs no .NET, as the build is self-contained.
