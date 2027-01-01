namespace LinuxCommanderEx.Core.Features.MountManagement;

/// <summary>
/// Knowledge about mount options
/// </summary>
public static class MountOptions
{
  // Each option and the one that switches it off. The second one is the default.
  private static readonly (string Option, string Opposite)[] Flags =
  [
    ("ro", "rw"), ("noexec", "exec"), ("nosuid", "suid"), ("nodev", "dev"), ("sync", "async"), ("dirsync", "nodirsync"),
    ("noatime", "atime"), ("nodiratime", "diratime"), ("strictatime", "nostrictatime"), ("lazytime", "nolazytime")
  ];

  private static readonly Dictionary<string, string> Descriptions = new()
  {
    ["defaults"] = "rw, suid, dev, exec, auto, nouser, async",
    ["ro"] = "read-only",
    ["rw"] = "read and write",
    ["exec"] = "programs can be started",
    ["noexec"] = "programs cannot be started",
    ["suid"] = "set-user-ID bits have an effect",
    ["nosuid"] = "set-user-ID bits are ignored",
    ["dev"] = "device files can be used",
    ["nodev"] = "device files are ignored",
    ["sync"] = "writes without a cache (slow)",
    ["async"] = "writes with a cache",
    ["atime"] = "saves the time of the last access",
    ["noatime"] = "does not save the time of the last access",
    ["relatime"] = "saves the time of the last access, but not for each one",
    ["nodiratime"] = "does not save the time of the last access of folders",
    ["lazytime"] = "keeps changed times in memory for a while",
    ["auto"] = "mounted at boot and by 'mount -a'",
    ["noauto"] = "not mounted at boot",
    ["nofail"] = "a missing device does not stop the boot",
    ["user"] = "any user can mount it",
    ["users"] = "any user can mount and unmount it",
    ["nouser"] = "only root can mount it",
    ["owner"] = "the owner of the device can mount it",
    ["_netdev"] = "waits for the network",
    ["bind"] = "shows a folder at another place",
    ["rbind"] = "shows a folder with its nested mounts at another place",
    ["discard"] = "tells the SSD about free blocks immediately",
    ["errors"] = "what to do after a filesystem error",
    ["data"] = "how file contents are written to the journal",
    ["uid"] = "owner of all files",
    ["gid"] = "group of all files",
    ["umask"] = "permissions that are removed from all files",
    ["fmask"] = "permissions that are removed from files",
    ["dmask"] = "permissions that are removed from folders",
    ["file_mode"] = "permissions of all files",
    ["dir_mode"] = "permissions of all folders",
    ["credentials"] = "file with user name and password",
    ["username"] = "user name on the server",
    ["password"] = "password in plain text: use a credentials file instead",
    ["vers"] = "protocol version",
    ["hard"] = "waits until the server responds again",
    ["soft"] = "reports an error if the server does not respond",
    ["subvol"] = "path of the Btrfs subvolume",
    ["subvolid"] = "ID of the Btrfs subvolume",
    ["compress"] = "compresses new files",
    ["size"] = "maximum size",
    ["mode"] = "permissions of the top folder",
    ["usrquota"] = "limits per user",
    ["grpquota"] = "limits per group",
    ["acl"] = "supports extended permissions",
    ["seclabel"] = "supports SELinux labels",
    ["x-systemd.automount"] = "mounted on the first access",
    ["x-systemd.idle-timeout"] = "unmounted if it is not used for this time",
    ["x-systemd.device-timeout"] = "how long to wait for the device",
  };

  /// <summary>
  /// Returns a short explanation, or an empty text for less common options
  /// </summary>
  public static string Describe(string option) => Descriptions.GetValueOrDefault(option.Split('=')[0], string.Empty);

  /// <summary>
  /// Checks whether an active mount has the general options that are set in /etc/fstab.
  /// Options of the filesystem are not compared, as the kernel may show them in another way.
  /// </summary>
  public static bool Matches(MountData fstab, MountData active) =>
    Flags.All(flag => !fstab.OptionList.Contains(flag.Option) || active.OptionList.Contains(flag.Option))
    && (!active.OptionList.Contains("ro") || fstab.OptionList.Contains("ro"));

  /// <summary>
  /// Options for changing an active mount. Flags that are no longer set must be switched off explicitly.
  /// </summary>
  public static string GetRemountOptions(MountData active, MountData changed)
  {
    var options = changed.OptionList.ToList();
    foreach (var (option, opposite) in Flags)
    {
      if (active.OptionList.Contains(option) && !options.Contains(option) && !options.Contains(opposite))
        options.Add(opposite);
    }

    return string.Join(',', options);
  }
}
