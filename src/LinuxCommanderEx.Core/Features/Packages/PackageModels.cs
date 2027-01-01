namespace LinuxCommanderEx.Core.Features.Packages;

/// <summary>
/// A new version of an installed package
/// </summary>
/// <param name="Name">Name of the package, for some systems with its architecture</param>
/// <param name="InstalledVersion">Empty if it is not known, or for an additional package that an update needs</param>
/// <param name="NewVersion">The available version</param>
/// <param name="Source">The repository</param>
/// <param name="IsSecurity">Whether it fixes a security problem</param>
public record PackageUpdate(string Name, string InstalledVersion, string NewVersion, string Source, bool IsSecurity);

/// <param name="Updates">The updates, those for security first</param>
/// <param name="KnowsSecurity">Whether the package manager can tell which updates fix security problems</param>
public record PackageUpdates(IReadOnlyList<PackageUpdate> Updates, bool KnowsSecurity);

/// <summary>
/// An installed or available package
/// </summary>
/// <param name="Name">Name of the package</param>
/// <param name="Version">Empty if it is not known</param>
/// <param name="Summary">Short description, may be empty</param>
/// <param name="Size">Installed size in bytes, or null if it is not known</param>
/// <param name="IsInstalled">Whether it is installed</param>
public record Package(string Name, string Version, string Summary, long? Size, bool IsInstalled);

/// <param name="Services">Services that still use files of an older version</param>
/// <param name="IsRebootRequired">Whether an update, e.g. of the kernel, needs a reboot</param>
public record RestartState(IReadOnlyList<string> Services, bool IsRebootRequired);

public enum PackageAction
{
  /// <summary>Loads the lists of available packages</summary>
  Refresh,
  UpdateAll,
  UpdateSecurity,

  /// <summary>Updates only the given packages</summary>
  Update,
  Install,
  Remove
}
