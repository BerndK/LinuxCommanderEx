using LinuxCommanderEx.Core.Infrastructure;

namespace LinuxCommanderEx.Core.Features.MountManagement;

/// <summary>
/// Service interface for mounts, both active ones and those in /etc/fstab.
/// All methods throw an <see cref="InvalidOperationException"/> with a readable message if a command fails.
/// </summary>
public interface IMountManagementService
{
  /// <summary>
  /// Reads all mounts. Does not access the mounted filesystems.
  /// </summary>
  Task<MountOverview> GetAllAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Reads usage and permissions
  /// </summary>
  Task<MountDetails> GetDetailsAsync(MountEntry mount, CancellationToken cancellationToken = default);

  /// <summary>
  /// Reads a folder that may become a target
  /// </summary>
  Task<FolderInfo> GetFolderAsync(string path, CancellationToken cancellationToken = default);

  /// <summary>
  /// Lists the devices that contain a filesystem
  /// </summary>
  Task<IReadOnlyList<BlockDevice>> GetDevicesAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Saves the password for a Windows share in a file that only root can read
  /// </summary>
  /// <returns>The path for the option credentials</returns>
  Task<string> SaveCredentialsAsync(string target, CifsCredentials credentials, CancellationToken cancellationToken = default);

  /// <summary>
  /// Adds a mount. If something fails, the previous steps are undone.
  /// </summary>
  Task AddAsync(NewMount mount, CancellationToken cancellationToken = default);

  /// <summary>
  /// Changes a mount
  /// </summary>
  /// <param name="mount">The mount to change</param>
  /// <param name="data">The new data</param>
  /// <param name="fstabChange">The new content of /etc/fstab, or null to keep it</param>
  /// <param name="applyNow">Whether to change the active mount, too</param>
  /// <param name="newFolder">Set if the new target has to be created</param>
  /// <param name="cancellationToken">Cancels the change</param>
  Task UpdateAsync(MountEntry mount, MountData data, FileChange? fstabChange, bool applyNow, FolderPermissions? newFolder,
    CancellationToken cancellationToken = default);

  /// <summary>
  /// Mounts an entry of /etc/fstab
  /// </summary>
  Task MountAsync(FstabEntry entry, CancellationToken cancellationToken = default);

  /// <param name="target">The target folder</param>
  /// <param name="isLazy">Whether to detach it now and to finish when it is no longer in use</param>
  /// <param name="cancellationToken">Cancels unmounting</param>
  /// <exception cref="MountBusyException">The target is in use</exception>
  Task UnmountAsync(string target, bool isLazy = false, CancellationToken cancellationToken = default);

  /// <summary>
  /// Checks and writes /etc/fstab
  /// </summary>
  Task SaveFstabAsync(FileChange change, CancellationToken cancellationToken = default);

  /// <summary>
  /// Deletes the target folder if it is empty
  /// </summary>
  Task DeleteFolderAsync(string path, CancellationToken cancellationToken = default);
}
