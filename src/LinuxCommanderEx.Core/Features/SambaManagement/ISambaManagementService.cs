using LinuxCommanderEx.Core.Infrastructure;

namespace LinuxCommanderEx.Core.Features.SambaManagement;

/// <summary>
/// Service interface for managing the Samba server.
/// All methods throw an <see cref="InvalidOperationException"/> with a readable message if a command fails.
/// </summary>
public interface ISambaManagementService
{
  /// <summary>
  /// Reads the configuration, or finds out that Samba is not installed
  /// </summary>
  Task<SambaState> GetStateAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Installs the server with the package manager of the system
  /// </summary>
  Task InstallAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Checks a new content of smb.conf
  /// </summary>
  /// <returns>The problems that the old content did not have. Samba ignores most of them, e.g. unknown options.</returns>
  Task<IReadOnlyList<string>> CheckAsync(FileChange change, CancellationToken cancellationToken = default);

  /// <summary>
  /// Writes and activates smb.conf. Connected clients stay connected.
  /// </summary>
  /// <param name="change">The new content</param>
  /// <param name="newFolder">A folder to create for a share, or null</param>
  /// <param name="cancellationToken">Cancels the change</param>
  Task SaveAsync(FileChange change, (string Path, FolderPermissions Permissions)? newFolder = null, CancellationToken cancellationToken = default);

  /// <summary>
  /// Reads the folder of a share
  /// </summary>
  Task<FolderInfo> GetFolderAsync(string path, CancellationToken cancellationToken = default);

  Task<IReadOnlyList<SambaUser>> GetUsersAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Adds an existing Linux user, or changes the password if it was already added
  /// </summary>
  Task SetPasswordAsync(string username, string password, CancellationToken cancellationToken = default);

  Task EnableUserAsync(string username, bool isEnabled, CancellationToken cancellationToken = default);

  /// <summary>
  /// Removes a user from Samba. The Linux user is kept.
  /// </summary>
  Task DeleteUserAsync(string username, CancellationToken cancellationToken = default);

  Task<SambaConnections> GetConnectionsAsync(CancellationToken cancellationToken = default);

  Task DisconnectAsync(SambaSession session, CancellationToken cancellationToken = default);
}
