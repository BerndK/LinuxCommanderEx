# LinuxCommanderEx

**Manage your Linux servers in the terminal (locally or via SSH): files, mounts, services, users, SSH, Samba, snapshots and more.**

LinuxCommanderEx brings common administration tasks into one clear terminal interface, with menus, tables, trees and mouse support. It runs on Linux and Windows, and there is no agent to install on the servers you manage: a login via SSH is enough.

![Two folders next to each other in the file browser](doc/readme/images/files.png)

## Highlights

- **One app for many servers**: press `F9` to jump to another system and keep the same view open. Each host has its own color.
- **Changes you can check first**: before `/etc/fstab`, `sshd_config` or `smb.conf` is saved, you see every changed line. The new file is tested, and the old one is kept as a backup.
- **No lock-out**: if you do not confirm new settings of the SSH server or firewall in time, the server restores the old ones by itself, even if the connection is lost.
- **Keyboard or mouse**: sort tables with a click, drag the borders of panes, or use the hot keys.
- **Your colors**: 19 own themes, more than 350 extended ones, and a designer for your own.

## A Quick Tour

### Dashboard

See at once what needs attention, and press Enter to open the view that helps.

![Dashboard](doc/readme/images/dashboard.png)

### Server Overview

All your servers in one table, with the most important problem of each one.

![Server Overview](doc/readme/images/server-overview.png)

### System Info

Versions, CPU, memory, disks, network and the busiest processes at a glance.

![System Info](doc/readme/images/system-info.png)

### Files

Two panes, on any two systems: copy directly between your computer and a server, or from one server to another. Mark several entries, view text files, and change permissions and owners.

![Copying marked files](doc/readme/images/files-copy.png)

### Mounts

Active mounts and `/etc/fstab` in one list, with every option explained. You see at once if a mount differs from its definition.

![Mounts](doc/readme/images/mounts.png)

### Switch Systems

Press `F9` and choose the next server.

![Switching to another system](doc/readme/images/system-selection.png)

### Themes

![The same view in four themes](doc/readme/images/theme-collage.png)
\+ 380 more themes !!!

## All Views

| View | What you can do |
|------|-----------------|
| [Dashboard](doc/readme/views.md#dashboard) | See at once what needs attention, and open the right view |
| [Server Overview](doc/readme/views.md#server-overview) | Check all stored systems in one table |
| [System Info](doc/readme/views.md#system-info) | See versions, usage, network and top processes |
| [Logs](doc/readme/views.md#logs) | Search the journal and follow it live |
| [Processes](doc/readme/views.md#processes) | Sort, filter, end and prioritize processes, also as a tree |
| [Updates and Packages](doc/readme/views.md#updates-and-packages) | Install updates, search, install and remove packages |
| [Scheduled Tasks](doc/readme/views.md#scheduled-tasks) | Manage systemd timers and cron jobs |
| [Containers](doc/readme/views.md#containers) | Control containers, images and volumes of docker and podman |
| [Terminal](doc/readme/views.md#terminal) | Open a shell without a new login |
| [Files](doc/readme/views.md#files) | Browse, view, copy, move and delete files, locally and via SSH |
| [Disk Usage](doc/readme/views.md#disk-usage) | Find out what fills a disk |
| [Mounts](doc/readme/views.md#mounts) | Manage active mounts and `/etc/fstab` |
| [Disks](doc/readme/views.md#disks) | See disks, partitions, logical volumes and filesystems as a tree |
| [Services](doc/readme/views.md#services) | Control systemd units and read their logs |
| [Users and Groups](doc/readme/views.md#users-and-groups) | Manage accounts, passwords and groups |
| [Network](doc/readme/views.md#network) | See interfaces, routes, DNS and open ports, ping and look up names |
| [Firewall](doc/readme/views.md#firewall) | Manage rules of ufw, firewalld and nftables, with protection against lock-out |
| [SSH Server](doc/readme/views.md#ssh-server) | Edit settings, manage keys and see who is connected |
| [Samba](doc/readme/views.md#samba) | Manage shares, users, connections and server settings |
| [Btrfs](doc/readme/views.md#btrfs) | Manage subvolumes and snapshots |
| [Snapper](doc/readme/views.md#snapper) | Create, compare and delete snapshots, edit the settings of the configurations |
| [Environment Variables](doc/readme/views.md#environment-variables) | Edit system-wide and user variables |
| [Special Folders](doc/readme/views.md#special-folders) | See the special folders of your own computer |

**[See all views in detail, with pictures →](doc/readme/views.md)**

## Getting Started

1. Download the file for the computer on which you start the app from the releases page of this repository, and unpack it. The managed servers can have any processor.

   | Your computer | File |
   |---------------|------|
   | Windows | `LinuxCommanderEx-<version>-win-x64.zip` |
   | Linux, Intel or AMD | `LinuxCommanderEx-<version>-linux-x64.tar.gz` |
   | Linux, ARM 64-bit, e.g. Raspberry Pi | `LinuxCommanderEx-<version>-linux-arm64.tar.gz` |

2. Start it in a terminal, best one with true color:

   ```bash
   # Linux: manages this computer
   ./LinuxCommanderEx.Tui
   ```

   ```powershell
   # Windows: first choose or add a remote Linux system
   .\LinuxCommanderEx.Tui.exe
   ```

3. Open the menu with `F10`, or with the mouse.

Connect directly to a server:

```bash
./LinuxCommanderEx.Tui remote --host server.example.com --user root --privkeyfile ~/.ssh/id_rsa
```

More options, stored servers and all settings: **[Configuration](doc/readme/configuration.md)**

## Build for Linux

The native Linux version must be built on Linux. On Windows, WSL is enough. It needs the .NET 10 SDK and, once:

```bash
sudo apt update && sudo apt install clang zlib1g-dev
```

Then build in WSL or on Linux:

```bash
bash scripts/publish-linux-aot.sh
```

The result is in `artifacts/linux-x64`, and as a package in `artifacts/linux-x64.tar.gz`. It runs on x64 systems with the same or a newer glibc than the build system, so an older distribution is the better choice for building.

## Good to Know

- The managed system must be Linux. Services need systemd, and views like Btrfs, Snapper or Samba need the corresponding programs there.
- Changes to the system need root or passwordless `sudo`.
- On the first connection to a server, you confirm its host key. It is added to `~/.ssh/known_hosts`, like with `ssh`, and a server with another key is refused. See [Remote Systems](doc/readme/views.md#remote-systems).
- Your settings are stored in `~/.linuxcommander`, on Windows in `%USERPROFILE%\.linuxcommander`.

## Credits

Built with [Terminal.Gui](https://github.com/gui-cs/Terminal.Gui). The extended themes are based on the [base16 schemes of Tinted Theming](https://github.com/tinted-theming/schemes) (MIT License).

The screenshots show a demo server with invented data.
