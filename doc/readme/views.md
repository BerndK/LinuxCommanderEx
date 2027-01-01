# The Views

[← Back to the overview](../../README.md) · [Configuration](configuration.md)

- [Basics](#basics)
- [Dashboard](#dashboard)
- [Server Overview](#server-overview)
- [System Info](#system-info)
- [Logs](#logs)
- [Processes](#processes)
- [Updates and Packages](#updates-and-packages)
- [Scheduled Tasks](#scheduled-tasks)
- [Containers](#containers)
- [Terminal](#terminal)
- [Files](#files)
- [Disk Usage](#disk-usage)
- [Mounts](#mounts)
- [Disks](#disks)
- [Services](#services)
- [Users and Groups](#users-and-groups)
- [Network](#network)
- [Firewall](#firewall)
- [SSH Server](#ssh-server)
- [Samba](#samba)
- [Btrfs](#btrfs)
- [Snapper](#snapper)
- [Environment Variables](#environment-variables)
- [Special Folders](#special-folders)
- [Remote Systems](#remote-systems)
- [Themes](#themes)

The pictures show a demo server with invented data and the theme "Catppuccin Mocha".

## Basics

![The Views menu](images/menu.png)

- Open the menu with `F10` or the mouse. Files and disks are in the menu `Storage`, the network and its servers in `Network`, and everything else in `Views`. Underlined letters are hot keys: press them together with `Alt`.
- The menu line shows the managed system and its distribution, e.g. `web1 root@10.0.0.5 Debian GNU/Linux 12 (bookworm)`, or `Local` and the computer name.
- Click the system in the menu line or press `F9` to switch directly to another configured remote system, or back to the local one if it is Linux. The current view stays open and shows the other system.
- The local system is always white on black. Each remote host has its own color, also in the list of remote systems. It is calculated from the host name or address, so it is always the same. There are 24 colors, so different hosts can have the same one: always check the name, too.
- Click a column header to sort a table: ascending (`▲`), descending (`▼`), and then in the original order again. Numbers and sizes are sorted by value.
- In trees, Right and Left expand and collapse the selected row, also a click on `▸` or `▾`. Left on a collapsed row goes to its parent. Sorting keeps the structure: only rows with the same parent are sorted.
- Drag the border between two panes to change their sizes. The sizes are reset when the view is opened again.

### Permissions

- The app has the rights of the user who runs it, or of the SSH user on a remote system. Changes to the system need root or passwordless `sudo`.
- Btrfs, Snapper, the settings of the SSH server and the Samba users need these rights for reading, too.

## Dashboard

The first view after the start, unless you choose [another one](configuration.md).

![Dashboard with the usage of the system and a list of problems](images/dashboard.png)

- Shows the usage of CPU, memory, swap and filesystems as bars, and everything that needs attention: failed units, filesystems that are almost full (from 85 %), available updates, a required reboot and the last errors of the day.
- Enter opens the view that helps: processes, disk usage, the service, the updates or the logs.
- The values are refreshed every 10 seconds. Updates are only checked when the view is opened and with `Refresh`, because this takes longer.

## Server Overview

![All stored systems with their state, usage and most important problem](images/server-overview.png)

- Shows all stored systems in one table: whether they can be reached, CPU, memory, the fullest disk, updates and the most important problem.
- The app connects to up to 8 systems at the same time. A system that does not respond does not delay the others.
- Enter connects to the system and opens its dashboard. `Details` shows all its problems, or why it cannot be reached.
- A system whose host key is not known yet is shown as failed. Connect to it once to confirm the key.

## System Info

![System Info with versions, disks, network and processes](images/system-info-full.png)

- Shows the uptime, CPU and memory usage, network traffic, IP addresses, and the processes that use the most CPU time and memory.
- The versions include the distribution, the kernel and important programs, e.g. systemd, OpenSSL, OpenSSH, Samba or Proxmox VE. Programs that are not installed are left out.
- The parts are loaded at the same time, and each one is shown as soon as it is available. `Refresh` loads them again.

## Logs

![Entries of the journal, with highlighted errors](images/logs.png)

- Searches the journal of systemd by time, least priority, unit and text. The newest entry is at the top, and errors are highlighted. Press Enter in a text field to search.
- The unit may contain wildcards, e.g. `ssh*`. Upper and lower case of the text do not matter.
- `Follow` shows new entries every 2 seconds.
- Enter shows the complete message. `Only This Unit` filters by the unit of the selected entry, and `Service` opens it in the view "Services".
- At most the newest 1000 entries are loaded. Without root or passwordless `sudo`, only the entries of your user may be visible.

## Processes

![Processes sorted by their CPU usage](images/processes.png)

- Shows the processes that use the most CPU time first, as a list or a tree. The filter searches the command, the user and the process number.
- The CPU usage is measured between two refreshes. 100 % is one processor core.
- `End` asks a process to end, `Kill` ends it immediately. `Signal` sends others, e.g. to reload the configuration. `Priority` changes the nice value.
- A process number that belongs to another process in the meantime is never used.

## Updates and Packages

![Available updates, those for security first](images/updates.png)

- Works with apt, dnf, zypper and pacman.
- **Updates**: Shows available updates, those for security first if the distribution marks them (apt and dnf). `Check Now` loads the package lists. Install all updates, only those for security, or the selected one. Arch Linux only supports updating everything.
- **Packages**: Type to filter the installed packages. Enter in the search field searches the repositories. Install or remove the selected package.
- **Restart Needed**: Shows services that still use old versions of files, and restarts them.
- Before each change, the app shows what the package manager is going to do.
- Changes run in the background on the managed system. They are completed even if the connection is lost or you close the window with the output.
- Changed configuration files are kept if a package contains a new version of them.

## Scheduled Tasks

![Timers of systemd with their next and last run](images/scheduled-tasks.png)

- **Timers**: Shows the timers of systemd with their next and last run. Create a timer, change its schedule, run it now, enable or disable it, or open its logs. The schedule is checked first, and the next runs are shown. A changed schedule is saved as an addition in `/etc/systemd/system`, so that updates do not replace it.
- **Cron Jobs**: Shows the crontabs of all users, `/etc/crontab` and `/etc/cron.d`. Create, edit and delete jobs; the changed lines are shown before they are saved. `Run Now` shows the output.
- Without root or passwordless `sudo`, only your own crontab and the readable files are shown.

## Containers

![Containers with their status, usage and ports](images/containers.png)

- Manages containers, images and volumes of docker and podman. If there are several engines, choose one in the status line: with podman, root and each user have their own containers.
- Start, stop, restart and remove containers, and show their logs. CPU and memory are refreshed automatically.
- `Shell` opens a shell in a running container. It uses the whole window, like the view [Terminal](#terminal).
- Enter shows the complete configuration. It may contain passwords.
- Pull and remove images, or remove all images without a name that are not used. Remove volumes with their data.

## Terminal

- Opens a shell on the managed system with the existing connection, so you do not have to log in again. The app continues when you close the shell with `exit`.
- The shell starts in the given folder. The last folder of the view "Files" is suggested, and `Terminal` in that view opens its current folder directly.
- The shell uses the whole window of the app.

## Files

![Two panes with marked files](images/files.png)

`Storage > Files` shows a folder in one pane or, with `One/Two Panes`, two folders next to each other. Each pane can show the local system, which may also be Windows, or any configured remote system: select it with `System`. Files are copied directly between the systems of both panes, also from one remote system to another.

| Key | Action |
|-----|--------|
| Enter, Backspace | Open the selected folder or view the file; go to the parent folder |
| Tab | Switch to the other pane |
| Insert, Space, Ctrl+click | Mark or unmark an entry. The actions apply to all marked entries (shown with `*`), otherwise to the selected one. |
| Shift+Up, Down, Page Up, Page Down, Home, End; Shift+click | Mark a range of entries. Some terminals use Shift+click for their own text selection. |
| Ctrl+A | Mark all entries, or unmark them if all are marked |
| Left, Right | Scroll horizontally if the pane is too narrow |
| Letters | Select the next entry whose name starts with them |
| F2 | Show and change permissions, owner and group. Choose an owner or group from the list (F4) or type a name or number. The content of folders is not changed. |
| F3 | View a text file |
| F5, F6 | Copy, rename or move. With two panes, the folder of the other pane is suggested. |
| F7, F8 | Create a folder, delete (after a confirmation) |

- Sizes and dates are shortened: `1.2 M` means 1.2 MB, and dates that are more than a year ago have the year instead of the time. Point at a date with the mouse to see the exact values, the owner and, if the system provides it, the creation date.
- Remote files are accessed with SFTP and the rights of the SSH user. Only for showing folders, viewing files and changing owners, passwordless `sudo` is used if access is denied; for folders, the title then shows `(sudo)`.
- Moving works within one system only. Copy and delete the files to move them to another one.
- A file that is overwritten keeps its owner and permissions. A new file gets the permissions of the original, but not the owner.
- Links to files are copied as files. Links to folders inside a copied folder are skipped and listed at the end. Deleting or renaming a link never affects its target.
- Do not copy between two panes that show the same computer under different names or addresses: overwriting a file with itself is only detected if host and port are the same.

![Copying the marked entries to the folder of the other pane](images/files-copy.png)

![Viewing a text file](images/files-view.png)

## Disk Usage

![The largest folders and files of a disk](images/disk-usage.png)

- Shows folder by folder what fills a disk, the largest entries first. Choose a filesystem, open a folder with Enter and go back with Backspace.
- Other filesystems that are mounted in a folder are not included. Measuring a large disk may take some minutes; folders that were already measured are shown at once until you use `Refresh`.
- `Delete` deletes a file, or a folder with its content, after a confirmation. Folders that the system needs, like `/etc` or `/usr/lib`, cannot be deleted here.
- `Show in Files` opens the folder in the view "Files".

## Mounts

![Active mounts and the entries of /etc/fstab](images/mounts.png)

- Lists active mounts and the entries of `/etc/fstab`. "mounted, differs" means that the active mount has another source or other options than `/etc/fstab`. Virtual filesystems like `/proc` are hidden by default.
- The details show usage, all options with a short explanation, and owner and permissions of the target.
- A new or changed mount can be temporary, persistent (`/etc/fstab`) or both. If the target folder does not exist, the app asks for its owner and permissions and creates it. If mounting fails, the entry and the folder are removed again.
- If a target is in use, the processes are listed, and it can be detached anyway.
- Passwords of Windows shares are saved in `/etc/cifs-credentials`, readable by root only.
- Mounts of systemd units and swap are read-only, and `/` cannot be unmounted.
- Changes of `/etc/fstab` are saved safely, see [Changes of configuration files](#changes-of-configuration-files).

![Editing a mount](images/mount-edit.png)

### Changes of configuration files

Changes of `/etc/fstab`, `sshd_config` and `smb.conf` are always shown line by line, together with warnings, before they are saved. The new file is checked first, and the old one is kept with the suffix `.lxc-bak`. Comments and other lines are not changed. All changes need root or passwordless `sudo`; the settings of the SSH server and the Samba users cannot be read without it either.

## Disks

![Disks, partitions and logical volumes as a tree](images/disks.png)

- Shows which partitions, logical volumes and filesystems are on which disk, with their size, usage and mount points. The view is read-only.
- A device that is based on several others, e.g. an LVM thin pool, is shown below each of them, but only the first one is expanded.
- The details show the model and connection of a disk, and all attributes from `blkid`, e.g. the UUIDs. Without root or passwordless `sudo`, some of them may be missing.
- Enter expands or collapses the selected device.

## Services

![systemd services](images/services.png)

- Shows systemd units of all types, also those that are not loaded.
- Start, stop, restart, enable and disable units, or show their status, logs and unit file. Enter shows the status.
- The filter searches all columns, e.g. `failed` or `ssh running`.
- `Search Logs` opens the view "Logs" for the selected unit.
- Without root or passwordless `sudo`, logs may be incomplete.

## Users and Groups

![Users and groups](images/users.png)

- Shows users with their password state and groups, and groups with their members.
- Add, edit (full name, shell, groups) and delete users, change and lock passwords, add and delete groups. Enter edits the selected user.
- Locking a user locks the password only. SSH keys still work.
- Without root or passwordless `sudo`, the password state is shown as `?`.

## Network

![Network interfaces with their addresses](images/network.png)

- **Interfaces** with their IPv4 and IPv6 addresses, and the data they have received and sent. Enter shows all addresses.
- **Routes** and **DNS** with name servers and search domains.
- **Open Ports** with their process, and whether other computers can reach them. A firewall may still block them. Enter opens the process. Without root or passwordless `sudo`, only your own processes are known.
- `Ping` and `Lookup` test a connection or a name from the managed system. The view does not change any settings.

![Open ports with their processes](images/network-ports.png)

## Firewall

![Rules of ufw](images/firewall.png)

- Shows the rules of ufw, firewalld or nftables, whichever is active, and adds and deletes rules for incoming connections. ufw can also be turned on and off.
- **Protection against lock-out**: After each change, the app tests a new SSH connection and asks whether to keep the change. Without an answer, the system restores the old rules itself after about 90 seconds, even if the connection is lost. This does not work if the system is restarted within this time.
- Rules of firewalld are stored permanently only after you have confirmed them.
- Changes of nftables are lost at the next boot. Add them to `/etc/nftables.conf` to keep them. ufw and firewalld do not have this limit.
- Some rules, e.g. those created by docker, cannot be restored, so they cannot be deleted here.
- Needs root or passwordless `sudo`, also for reading.

![Confirming a new firewall rule before the old rules are restored](images/firewall-confirm.png)

## SSH Server

![Settings of the SSH server](images/ssh.png)

- **Settings**: Edit changes the value only in the app (marked with `*`). `Review & Save` shows the changes and writes them to the file that defines the setting, also if it is included by `sshd_config`. `Match` blocks are not changed.
- **Protection against lock-out**: After saving, the app tests a new login if it is connected via SSH, and asks whether to keep the configuration. Without an answer, the server restores the old one after about 90 seconds, even if the connection is lost. With systemd, this also works after a reboot.
- **Connections**: Shows who is connected, disconnects clients and shows the log.
- **Users**: Shows who can log in and why. `Add user` gives an existing user access, optionally with a public key; new accounts are created in "Users and Groups". Changes of access lists have to be saved in the settings, keys are saved immediately.

![Connected SSH clients](images/ssh-connections.png)

## Samba

![Samba shares and their options](images/samba.png)

- If the server is missing, it can be installed with apt, dnf, zypper or pacman.
- **Shares**: The usual options have a dialog, any other option can be set in the list below. Shares from included files or the registry are read-only.
- **Users**: Samba has its own passwords for existing Linux users.
- **Connections**: Shows clients, their shares and open files, and disconnects clients.
- **Server**: Edits the global settings and controls the services. If a setting needs a restart, the app offers it.

![Connected Samba clients and open files](images/samba-connections.png)

## Btrfs

![Btrfs filesystems, usage, subvolumes and snapshots](images/btrfs.png)

- Shows filesystems, their disk usage, subvolumes and snapshots.
- Create and delete subvolumes; create, send and receive snapshots. Enter creates a snapshot of the selected subvolume.
- The tree shows each subvolume below the one that contains it, not below the source of a snapshot.
- Subvolumes can only be changed if they are part of the directory tree. Mount the top level of the filesystem to reach all of them.

## Snapper

![Snapper configurations and snapshots](images/snapper.png)

- Shows the configurations, their settings and their snapshots.
- Create, compare and delete snapshots, add and delete configurations. Enter compares the selected snapshot; the other one can be selected by date or entered by number.
- Enter on a setting changes it, e.g. how many hourly or daily snapshots are kept (`TIMELINE_LIMIT_...`) and their minimum age. When snapshots are created and deleted is set by the timers `snapper-timeline.timer` and `snapper-cleanup.timer`, see [Scheduled Tasks](#scheduled-tasks).
- Snapper must support CSV output (`--csvout`).

## Environment Variables

![System-wide, user and session variables](images/environment-variables.png)

`Views > Environment Variables` shows the variables of the managed (local or remote) system:

| Scope | Defined in | Editable |
|-------|------------|----------|
| System | `/etc/environment` (all users) | Yes, needs root or passwordless `sudo` |
| User | `export` lines in the login profile (`~/.bash_profile`, `~/.bash_login` or `~/.profile`, the first one that exists) and in `~/.bashrc` | Yes |
| Session | Anything else that is set at login, e.g. by `/etc/profile.d` | No |

- Changes take effect at the next login. Open terminals and running programs keep their environment. After saving, the matching `export` or `unset` command for an open shell is shown and can be copied.
- Optionally, a change is also applied to services started from now on (`systemctl set-environment`, for user variables with `--user`), until the reboot or the end of the user's systemd instance.
- The column "Current" compares each definition with the output of `env` in a login shell: `=` as defined, `≠` different or not applied yet, `?` cannot be checked. That shell inherits the environment of the app or SSH connection, so system-wide changes show up only after logging in or connecting again.
- "User" is the user the app runs as, or the SSH user.
- User values expand `$NAME` and `${NAME}`; use `\$` for a literal dollar sign. System values are always literal and cannot contain `#`.
- Lines that are more complex, e.g. with `$(command)`, are shown but must be edited in the file.
- Before each change, the previous file is saved next to it with the suffix `.lxc-bak`.

## Special Folders

Shows the .NET special folders and their paths, e.g. the application data folder. This view always shows the computer the app runs on, not the remote system.

## Remote Systems

![Stored remote systems](images/remote-systems.png)

- `Settings > Remote System` lists the stored systems. Add, edit, copy and delete them, or check the connection with `Test`.
- `Select`, Enter or a double-click connects to the selected system.
- Log in with a private key or a password. A password is stored as plain text in [remotesystems.yaml](configuration.md#remotesystemsyaml), so prefer a key. The app warns you before it saves a password.
- The app checks the host key of a server with `~/.ssh/known_hosts` (on Windows `%USERPROFILE%\.ssh\known_hosts`), like the `ssh` command. Servers that you already use with `ssh` are known.
- If a server is not known yet, the app shows the fingerprint of its key and asks whether you trust it. On the server, `ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub` shows the fingerprint to compare. The confirmed key is added to `known_hosts`.
- If a server has another key than the known one, the connection is refused. If you know the reason, e.g. a new installation, remove the old key with `ssh-keygen -R server.example.com`, or `ssh-keygen -R "[server.example.com]:2222"` for another port than 22.
- To accept only a certain key, enter its fingerprint or the public key as `Host Key`. Then `known_hosts` is not used for this system. Leave the field blank otherwise.
- Later, `F9` switches directly between the systems:

![Switching to another system with F9](images/system-selection.png)

## Themes

![Choosing a theme](images/themes.png)

`Settings > Themes` shows the available themes, best with a true-color terminal. `See extended themes` adds more than 350 others. The selected theme is immediately shown in the whole app, but only kept with `Use` or Enter.

- Search by name, or show only dark, light or your own themes. `Random` picks one of the shown themes.
- `Copy & Edit` opens the theme designer with a copy of the selected theme. Select a color in the list, press Enter and change it with the sliders for hue (H), saturation (S) and brightness (V), or enter a hex value. `Undo Color` restores the selected color.
- `Edit` changes one of your own themes. The other themes cannot be changed, so a copy is created instead.
- The 19 colors of a theme are used for all parts of the app. Copies of Terminal.Gui themes take over the main colors, but not special borders or symbols.
- The colors of the managed systems in the menu line do not depend on the theme.

The extended themes were converted from the [base16 schemes of Tinted Theming](https://github.com/tinted-theming/schemes) (MIT License). The license is included in [themes-extended.txt](../../src/LinuxCommanderEx.Core/Themes/themes-extended.txt).

![The theme designer](images/theme-designer.png)
