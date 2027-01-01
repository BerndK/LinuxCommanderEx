# 04 – UI Analysis (Terminal.Gui v2)

Scope: [src/LinuxCommanderEx.Tui](../../../src/LinuxCommanderEx.Tui). Points marked ✔ were checked in the running app (Linux build in WSL, 80×24 and 100×30). No remote system was used.

The base is solid: common base classes (`ManagementView`, `TabbedManagementView`), sortable tables, trees, resizable panes, form dialogs and a review of file changes. The open points are mostly about feedback and convenience.

## 1. Navigation

| # | Finding | Suggestion |
|---|---------|------------|
| C7 | ✔ **Escape quits the app** on every main view that was tried (Users, Files), without a question | Ignore Escape in `MainWindow`, or ask. Always ask if there are unsaved SSH settings or a running change |
| C3 | ✔ The version is not visible in the app. The window title is `MainWindow` | *Help > About* with version, log folder and settings folder |
| – | ✔ No shortcuts for views, no status bar. Only `F9`, `F10` and hot keys exist, and nothing on the screen tells the user | Status bar with the keys of the current view, `F1` for help, and shortcuts for views |
| – | A view starts from the beginning when it is opened again: filter, selection, pane sizes and folders are lost | Remember them per view and system |

## 2. Feedback and long-running actions

| # | Finding | Suggestion |
|---|---------|------------|
| C9 | While an action runs, only the status text changes. Buttons look active but are ignored, and there is no way to cancel. This matters for installing Samba or sending a snapshot | Spinner, disabled buttons, elapsed time, *Cancel* where it is safe |
| C8 | System Info shows `0.00%` CPU or `0 B` memory if the command failed, as if it was measured | Show "not available" with the reason |
| B6 | *Test* in the list of remote systems shows no progress and can be started several times | Use the same popup as *Select* (`ConnectDialog`) |
| – | Each successful change of a remote system or setting needs an extra `OK` | Show the success in the status line |
| – | Executed commands are only visible in the log at level Debug | Command history, and optionally a preview of the command before a change |

## 3. Views

| View | Open points |
|------|-------------|
| System Info | ✔ One long text without graphics. Usage bars, tables and an automatic refresh would make it a real overview |
| Services | Status, logs and unit file open in dialogs instead of a split screen. Unit file is read-only. Only one unit at a time. Logs cannot be searched or followed |
| Users and Groups | Groups and shells are typed instead of selected. Home folder, UID, expiry and sudo rights cannot be changed |
| Btrfs | ✔ Shows "Loading failed" if `btrfs` is not installed, and buttons that have no function then |
| Snapper | Compare shows only file names. No restore of a file, no rollback, no settings of the configuration |
| Disks | Read-only. No SMART state |
| Files | No search, no editor, no archives, no comparison of folders. Copying shows no total progress or remaining time |
| Environment Variables | Changes are saved without the preview of the other views ([A15](02-Architecture.md#a15-two-ways-to-write-configuration-files-new)). It does not use `ManagementView`, so its behavior is duplicated |
| Special Folders | Always local, therefore of little use while a remote system is managed. *Files* or *Help > About* could take over its content |
| Text dialogs | Logs and files cannot be searched |
| Remote systems | The buttons have no hot keys, unlike in all other views |

## 4. Small terminals

- The dialog for remote systems needs exactly 24 rows ✔, so it just fits.
- The dialog for a Samba share needs 25 rows (calculated from the layout), so it is cut off in a terminal with 24 rows. `FormDialog` should scroll if there is not enough space.
