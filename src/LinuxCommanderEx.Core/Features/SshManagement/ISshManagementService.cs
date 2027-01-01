using LinuxCommanderEx.Core.Infrastructure;

namespace LinuxCommanderEx.Core.Features.SshManagement;

/// <summary>
/// Service interface for managing the SSH server.
/// All methods throw an <see cref="InvalidOperationException"/> with a readable message if a command fails.
/// </summary>
public interface ISshManagementService
{
  /// <summary>
  /// Reads the configuration files and the effective settings
  /// </summary>
  Task<SshdState> GetStateAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Lists the connected clients
  /// </summary>
  Task<IReadOnlyList<SshConnection>> GetConnectionsAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Lists the users that can log in to the system
  /// </summary>
  Task<IReadOnlyList<SshUser>> GetUsersAsync(SshdState state, CancellationToken cancellationToken = default);

  /// <summary>
  /// Saves and activates a changed configuration. The server restores the old one at the deadline,
  /// unless <see cref="KeepAsync"/> is called before. An invalid configuration is restored immediately.
  /// </summary>
  Task<PendingSshdChange> ApplyAsync(IReadOnlyList<FileChange> changes, CancellationToken cancellationToken = default);

  /// <summary>
  /// Tests whether a new connection is possible, if the system is managed via SSH
  /// </summary>
  /// <param name="port">The changed port, or null</param>
  /// <param name="cancellationToken">Cancels the test</param>
  /// <returns>An error message, or null if it works or the system is managed locally</returns>
  Task<string?> TestConnectionAsync(int? port, CancellationToken cancellationToken = default);

  /// <summary>
  /// Keeps a changed configuration
  /// </summary>
  /// <param name="change">The change</param>
  /// <param name="port">The changed port for the next connections of this application, or null</param>
  /// <param name="cancellationToken">Cancels it</param>
  /// <exception cref="InvalidOperationException">The old configuration was already restored</exception>
  Task KeepAsync(PendingSshdChange change, int? port, CancellationToken cancellationToken = default);

  /// <summary>
  /// Restores the old configuration now
  /// </summary>
  Task UndoAsync(PendingSshdChange change, CancellationToken cancellationToken = default);

  Task DisconnectAsync(SshConnection connection, CancellationToken cancellationToken = default);

  /// <summary>
  /// Gets the newest log entries of the SSH server
  /// </summary>
  /// <param name="lines">Number of entries, or null for all</param>
  /// <param name="cancellationToken">Cancels reading</param>
  Task<string> GetLogAsync(int? lines, CancellationToken cancellationToken = default);

  /// <summary>
  /// Reads the keys of a user
  /// </summary>
  Task<AuthorizedKeysFile> GetKeysAsync(SshdState state, SshUser user, CancellationToken cancellationToken = default);

  /// <summary>
  /// Writes the keys of a user. Missing folders are created with the permissions that sshd requires.
  /// </summary>
  Task SaveKeysAsync(SshUser user, FileChange change, CancellationToken cancellationToken = default);
}
