namespace LinuxCommanderEx.Core.Features.UserManagement;

/// <summary>
/// Service interface for user management operations.
/// All methods throw an <see cref="InvalidOperationException"/> with a readable message if a command fails.
/// </summary>
public interface IUserManagementService
{
  /// <summary>
  /// Lists all users
  /// </summary>
  Task<List<UserAccount>> GetAllUsersAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Gets details for a specific user
  /// </summary>
  Task<UserDetails> GetUserDetailsAsync(string username, CancellationToken cancellationToken = default);

  /// <summary>
  /// Creates a new user with a home directory. Without a password, the user cannot log in with a password.
  /// </summary>
  Task CreateUserAsync(string username, UserSettings settings, string? password = null, CancellationToken cancellationToken = default);

  /// <summary>
  /// Changes a user. Only the differences between the old and the new settings are written.
  /// </summary>
  Task UpdateUserAsync(string username, UserSettings oldSettings, UserSettings newSettings, CancellationToken cancellationToken = default);

  /// <summary>
  /// Deletes a user
  /// </summary>
  Task DeleteUserAsync(string username, bool removeHome = false, CancellationToken cancellationToken = default);

  /// <summary>
  /// Changes user password
  /// </summary>
  Task ChangePasswordAsync(string username, string password, CancellationToken cancellationToken = default);

  /// <summary>
  /// Locks the password of a user. Other ways to log in, e.g. SSH keys, still work.
  /// </summary>
  Task LockUserAsync(string username, CancellationToken cancellationToken = default);

  /// <summary>
  /// Unlocks the password of a user
  /// </summary>
  Task UnlockUserAsync(string username, CancellationToken cancellationToken = default);

  /// <summary>
  /// Lists all groups
  /// </summary>
  Task<List<GroupInfo>> GetAllGroupsAsync(CancellationToken cancellationToken = default);

  /// <summary>
  /// Creates a new group
  /// </summary>
  Task CreateGroupAsync(string groupName, CancellationToken cancellationToken = default);

  /// <summary>
  /// Deletes a group
  /// </summary>
  Task DeleteGroupAsync(string groupName, CancellationToken cancellationToken = default);

  /// <summary>
  /// Adds user to a group
  /// </summary>
  Task AddUserToGroupAsync(string username, string groupName, CancellationToken cancellationToken = default);

  /// <summary>
  /// Removes user from a group
  /// </summary>
  Task RemoveUserFromGroupAsync(string username, string groupName, CancellationToken cancellationToken = default);
}
