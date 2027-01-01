# 08 – Recommendations and Roadmap

- [Part 1: Fix what is open](#part-1-fix-what-is-open)
- [Part 2: Views and features for a fully happy user](#part-2-views-and-features-for-a-fully-happy-user)
- [Recommended order](#recommended-order)
- [Blueprint: adding a new view](#blueprint-adding-a-new-view)

## Part 1: Fix what is open

### Quick fixes

| # | Action | Fixes |
|---|--------|-------|
| 1 | Escape must not end the app without a question | C7 |
| 2 | System Info: show failed parts as "not available", check for 4 columns | C8, D1 |
| 3 | Report an unreadable `remotesystems.yaml` in the view and in the log | B3 |
| 4 | *Test* with progress and cancel, like *Select* | B6 |
| 5 | Pass environment files through the standard input | S9 |
| 6 | Correct the log rotation | A10 |
| 7 | Rewrite `BUILD.md`, remove unused settings, dead code and `old_projects.7z` | 07 |

### Foundation

1. **Reliable commands:** timeout, keep-alive, clear rules for cancelling, visible progress (A11, A12, C9).
2. **Capabilities of the system:** detect root, `sudo`, systemd, package manager and installed tools once per connection. Many features below need this (02 › R2).
3. **Login options:** `sudo` password per session, key passphrase, `ssh-agent`, password on request instead of saved (S3, S5).
4. **One way to change files:** `ConfigFileStore` for environment variables, too (A15).
5. **CI** for each push (the release workflow already tests on Windows and Linux), and recorded output of several distributions (07).

## Part 2: Views and features for a fully happy user

What makes an administrator happy: *see at once what is wrong, fix it in the same place, never be afraid of breaking something, and not have to leave the app.* The proposals are sorted by this goal.

Effort: **S** = small, uses existing parts · **M** = a view like the existing ones · **L** = several views or new infrastructure.

### 2.1 New views

> **Status (2027-01-01):** All views of "Must have" and "Should have" exist, see [views.md](../../readme/views.md). "Nice to have" is open.

**Must have.** These are daily tasks for which users still need another tool:

| View | What the user can do | Commands | Effort |
|------|----------------------|----------|--------|
| **Dashboard** (new start view) | See the health of the system: usage bars for CPU, memory and disks, failed units, full filesystems, pending updates, required reboot, last errors. Enter opens the matching view | existing services, `/proc/stat`, `/proc/meminfo`, `/run/reboot-required` | M |
| **Logs** | Search the whole journal by time, priority, unit and text. Follow it live, jump to the unit | `journalctl -o json --since -p -g`, `-f` | M |
| **Processes** | Sort, filter and show as a tree. End, kill or change the priority. Automatic refresh | `ps -eo`, `/proc/[pid]`, `kill`, `renice` | M |
| **Updates and packages** | See and install updates, security updates first. Search, install and remove packages. See which services need a restart | `apt`, `dnf`, `zypper`, `pacman`, `needrestart -b` | L |
| **Network** | Interfaces with IPv4 and IPv6, routes, DNS. Open ports **with their process**. Ping and name lookup | `ip -j addr/route`, `ss -tulpn`, `resolvectl` | M |
| **Firewall** | See, add and delete rules. Restore them automatically if the connection is lost, as in the SSH view | `ufw`, `firewall-cmd`, `nft -j list ruleset` | L |

**Should have:**

| View | What the user can do | Commands | Effort |
|------|----------------------|----------|--------|
| **Scheduled tasks** | Timers with next and last run, crontabs of all users. Create, edit, run now | `systemctl list-timers`, `crontab -l -u` | M |
| **Containers** | Start, stop, logs, resource usage, images and volumes, shell | `docker` or `podman` with `--format json` | L |
| **Disk usage** | Find what fills a disk, folder by folder, and delete it | `du -x --block-size=1 -d 1` | M |
| **Terminal** | Open a shell on the managed system without a new login, in the current folder | SSH shell stream, or start `ssh` and pause the app | S–L |
| **Server overview** | All stored systems in one table: reachable, load, disks, updates, failed units | dashboard data over parallel connections | M |

**Nice to have, shown only if the tools are installed:**

| View | Content | Effort |
|------|---------|--------|
| **Proxmox VE** | VMs and containers: start, stop, snapshots, backups, storage, tasks (`pvesh get /cluster/resources --output-format json`) | L |
| **Disk health and RAID** | SMART state (`smartctl --json`), mdadm, LVM | M |
| **ZFS** | Pools, datasets, snapshots, scrub | M |
| **NFS exports** | Same comfort as for Samba | M |
| **Certificates** | Expiry dates of the certificates on the system, renewal with certbot | M |
| **Security check** | Root login, users without password, failed logins, fail2ban, open ports, missing updates | M |
| **System settings** | Host name, time zone, time synchronization, locale, reboot and shutdown | S |

### 2.2 Better existing views

| View | Improvement | Effort |
|------|-------------|--------|
| System Info | Usage bars, automatic refresh, IPv6. Can become part of the dashboard | S |
| Services | **Split screen** with status and live logs. **Edit the unit** as an override with preview and `systemd-analyze verify`. Mark several units. Show dependencies and why a unit has failed | M |
| Files | **Text editor** with backup. Search by name and content. Copy with total progress and remaining time. Archives, compare and synchronize folders. Favorites. Move between systems. Upload with `sudo` | L |
| Users and Groups | Select groups and shells from a list. Change home folder, UID and expiry. Grant `sudo` rights. Edit SSH keys here, too. Show the last logins | M |
| Snapper | **Show the changed content of a file, restore single files**, roll back. Edit the settings of a configuration | M |
| Btrfs | Send to **another stored system**, incrementally. Scrub and balance with progress. Progress when sending | L |
| Disks | Usage bar, SMART state, open the mount or folder directly. Format and partition only much later, as the risk is high | S–M |
| Mounts | Browse for the target folder, find NFS and SMB shares on a server | M |
| SSH server | Generate a key pair and install it on the server ("copy ID") | S |
| Environment Variables | Preview and undo like the other views | S |

### 2.3 Comfort in the whole app

| Feature | Why it makes users happy | Effort |
|---------|--------------------------|--------|
| **Command palette** (e.g. `Ctrl+P`) | Type a few letters to reach any view, system or action | M |
| **Status bar and `F1` help** | Keys of the current view are always visible, and nobody has to read the documentation | S |
| **Configurable shortcuts** | Requirement; `shortcuts.yaml` already exists | S |
| **Filter in every table** (`/`) | Today only Services has a filter. Put it into `ListTable`, so all views get it | S |
| **Search in texts** | For logs, files and unit files in `TextDialog` | S |
| **Mark several rows** | Restart five services or delete ten snapshots at once. The file browser already does it | M |
| **Copy and export** | Copy a cell or row to the clipboard, save a table as CSV or JSON | S |
| **Automatic refresh** | Optional per view, with a visible interval | S |
| **Remember the state** | Last system, view, filter, sorting, pane sizes and folders | S |
| **Show the command** | "What will be executed?" before a change, and a history with result and duration. Builds trust, and users learn Linux on the way | M |
| **Undo** | List of the `.lxc-bak` backups with comparison and restore | M |
| **Background tasks** | Updates and long copies go on while the user works in another view, with a message at the end | L |
| **Groups and import of systems** | Folders or tags for many servers, import from `~/.ssh/config`, jump hosts | M |
| **Same action on several systems** | For example, install updates or restart a service on all web servers | L |
| **Read-only mode** | Per system, so that nothing can happen by accident in production. Alternatively, a warning color | S |
| **Demo mode** | Try the app without a server. Uses the test data, which is a requirement anyway, and also helps with tests and screenshots | M |
| **First start** | Short guide on Windows: add a system, create a key, connect. `WelcomeView` could be the start | S |
| **Installation** | Packages for `winget`, `deb`, `rpm`, and a note about new versions | M |

## Recommended order

| Step | Content | Result for the user |
|------|---------|---------------------|
| 1 | Quick fixes, status bar with help, filter and search everywhere, remember the state | The existing app feels finished |
| 2 | Reliable commands, capabilities, `sudo` password and key passphrase | It works with every server, and nothing hangs |
| 3 | Dashboard, Logs, Processes, Services with split screen and editor | Finding and fixing a problem without another tool |
| 4 | Network, Updates and packages, Scheduled tasks, text editor in Files | All daily tasks in one app |
| 5 | Command palette, command history, undo, background tasks | Fast and safe for experienced users |
| 6 | Server overview, Firewall, Containers, Proxmox VE, actions on several systems | From one server to the whole environment |

If only three things are possible: **Dashboard**, **Logs** and the **`sudo` password**. The first two answer "What is wrong?", and the third opens the app for users who do not want passwordless `sudo`.

## Blueprint: adding a new view

```mermaid
flowchart LR
  A[Script + ScriptOptions] --> B[ICommandExecutor]
  B --> C[Parser<br/>text → model]
  C --> D[Feature service<br/>throws CommandException]
  D --> E[ManagementView<br/>ListTable, TreeTable, FormDialog]
  F[ScenarioRegistry] --> E
```

1. **Choose the command.** Follow the [rules for new commands](03-Command-Execution-and-Parsing.md#3-rules-for-new-commands).
2. **Record real output** of at least two distributions as test data.
3. **Write model, parser and service** in `Core/Features/<Feature>/`, with tests. `ServiceManagementService` is a simple example, `MountManagementService` one with changes and undo.
4. **Change configuration files only with `ConfigFileStore`**, and show the change with `ChangePreviewDialog`.
5. **Write the view:** derive from `ManagementView` or `TabbedManagementView`, use `ListTable<T>` or `TreeTable<T>`, `ResizablePanes` and `FormDialog`.
6. **Register** the service with `AddTransient` and the view with `AddScenario` in `Program.cs`. Menu, `--scenario` and the startup setting then work automatically.
7. **Check it in the real app** with the `tui-test` skill, also at 80×24, and describe it in [views.md](../../readme/views.md).
