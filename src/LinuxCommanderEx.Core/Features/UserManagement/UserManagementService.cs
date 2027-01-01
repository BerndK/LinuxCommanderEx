using System.Globalization;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;
using static LinuxCommanderEx.Core.Infrastructure.ShellHelper;

namespace LinuxCommanderEx.Core.Features.UserManagement;

/// <summary>
/// Implementation of user management service
/// </summary>
public class UserManagementService : IUserManagementService
{
  private readonly ICommandExecutor _executor;
  private readonly ILogger<UserManagementService> _logger;

  public UserManagementService(ICommandExecutor executor, ILogger<UserManagementService> logger)
  {
    _executor = executor;
    _logger = logger;
  }

  public async Task<List<UserAccount>> GetAllUsersAsync(CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Retrieving all users");

    // getent also returns users of directory services
    var users = await _executor.ExecuteOrThrowAsync("getent passwd || cat /etc/passwd", "Failed to read the users", ScriptOptions.NoRoot, cancellationToken);

    // Only the first two characters of a password hash are read: they tell the state.
    // Without root there is no output.
    var passwords = await _executor.ExecuteOrThrowAsync(
      @"$s cat /etc/shadow 2> /dev/null | sed -n 's/^\([^:]*:[^:]\{0,2\}\).*/\1/p'",
      "Failed to read the password states", ScriptOptions.RootOptional, cancellationToken);
    var passwordStates = SplitLines(passwords)
      .Select(line => line.Split(':'))
      .Where(parts => parts.Length == 2)
      .ToLookup(parts => parts[0], parts => ParsePasswordState(parts[1]));

    return SplitLines(users)
      .Select(line => line.Split(':'))
      .Where(parts => parts.Length >= 7)
      .Select(parts => new UserAccount
      {
        Username = parts[0],
        Uid = ParseId(parts[2]),
        Gid = ParseId(parts[3]),
        FullName = parts[4],
        HomeDirectory = parts[5],
        Shell = parts[6],
        PasswordState = passwordStates[parts[0]].FirstOrDefault()
      })
      .OrderBy(u => u.Uid)
      .ToList();
  }

  public async Task<UserDetails> GetUserDetailsAsync(string username, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Retrieving details for user: {Username}", username);

    var user = Quote(username);
    var groups = await _executor.ExecuteOrThrowAsync($"id -nG -- {user}", $"Failed to read the groups of {username}", ScriptOptions.NoRoot, cancellationToken);
    var lastLogin = await _executor.ExecuteOrThrowAsync(
      $$"""
        if command -v lastlog > /dev/null; then lastlog -u {{user}} | tail -n 1
        elif command -v lastlog2 > /dev/null; then lastlog2 -u {{user}} | tail -n 1
        fi
        """, $"Failed to read the last login of {username}", ScriptOptions.NoRoot, cancellationToken);
    var passwordAging = await _executor.ExecuteOrThrowAsync($"$s chage -l -- {user} 2> /dev/null || true",
      $"Failed to read the password expiry of {username}", ScriptOptions.RootOptional, cancellationToken);

    return new UserDetails
    {
      Groups = groups.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList(),
      LastLogin = ParseLastLogin(username, lastLogin),
      PasswordAging = passwordAging.Trim()
    };
  }

  public async Task CreateUserAsync(string username, UserSettings settings, string? password = null, CancellationToken cancellationToken = default)
  {
    // Check everything before the user is created
    ValidateNewName(username);
    if (!string.IsNullOrEmpty(password))
      ValidatePassword(password);

    _logger.LogInformation("Creating user: {Username}", username);

    var options = "-m";
    if (settings.FullName.Length > 0)
      options += $" -c {Quote(settings.FullName)}";
    if (settings.Shell.Length > 0)
      options += $" -s {Quote(settings.Shell)}";
    if (settings.Groups.Count > 0)
      options += $" -G {Quote(string.Join(',', settings.Groups))}";
    await _executor.ExecuteOrThrowAsync($"$s useradd {options} -- {Quote(username)}", $"Failed to create the user {username}", ScriptOptions.RootRequired, cancellationToken);

    if (!string.IsNullOrEmpty(password))
      await SetPasswordAsync(username, password, $"The user {username} was created, but setting the password failed", cancellationToken);
  }

  public async Task UpdateUserAsync(string username, UserSettings oldSettings, UserSettings newSettings, CancellationToken cancellationToken = default)
  {
    var options = string.Empty;
    if (newSettings.FullName != oldSettings.FullName)
      options += $" -c {Quote(newSettings.FullName)}";
    if (newSettings.Shell != oldSettings.Shell)
      options += $" -s {Quote(newSettings.Shell)}";
    if (!newSettings.Groups.ToHashSet().SetEquals(oldSettings.Groups))
      options += $" -G {Quote(string.Join(',', newSettings.Groups))}"; // replaces all groups except the primary group
    if (options.Length == 0) return;

    _logger.LogInformation("Changing user: {Username}", username);
    await _executor.ExecuteOrThrowAsync($"$s usermod{options} -- {Quote(username)}", $"Failed to change the user {username}", ScriptOptions.RootRequired, cancellationToken);
  }

  public async Task DeleteUserAsync(string username, bool removeHome = false, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Deleting user: {Username}", username);

    await _executor.ExecuteOrThrowAsync($"$s userdel {(removeHome ? "-r " : "")}-- {Quote(username)}",
      $"Failed to delete the user {username}", ScriptOptions.RootRequired, cancellationToken);
  }

  public async Task ChangePasswordAsync(string username, string password, CancellationToken cancellationToken = default)
  {
    ValidatePassword(password);
    ValidatePasswordUser(username);
    _logger.LogInformation("Changing password for user: {Username}", username);
    await SetPasswordAsync(username, password, $"Failed to change the password of {username}", cancellationToken);
  }

  public async Task LockUserAsync(string username, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Locking user: {Username}", username);
    await _executor.ExecuteOrThrowAsync($"$s usermod -L -- {Quote(username)}", $"Failed to lock {username}", ScriptOptions.RootRequired, cancellationToken);
  }

  public async Task UnlockUserAsync(string username, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Unlocking user: {Username}", username);
    await _executor.ExecuteOrThrowAsync($"$s usermod -U -- {Quote(username)}", $"Failed to unlock {username}", ScriptOptions.RootRequired, cancellationToken);
  }

  public async Task<List<GroupInfo>> GetAllGroupsAsync(CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Retrieving all groups");

    var output = await _executor.ExecuteOrThrowAsync("getent group || cat /etc/group", "Failed to read the groups", ScriptOptions.NoRoot, cancellationToken);
    return SplitLines(output)
      .Select(line => line.Split(':'))
      .Where(parts => parts.Length >= 4)
      .Select(parts => new GroupInfo
      {
        GroupName = parts[0],
        Gid = ParseId(parts[2]),
        Members = parts[3].Split(',', StringSplitOptions.RemoveEmptyEntries).ToList()
      })
      .OrderBy(g => g.GroupName, StringComparer.OrdinalIgnoreCase)
      .ToList();
  }

  public async Task CreateGroupAsync(string groupName, CancellationToken cancellationToken = default)
  {
    ValidateNewName(groupName);
    _logger.LogInformation("Creating group: {GroupName}", groupName);
    await _executor.ExecuteOrThrowAsync($"$s groupadd -- {Quote(groupName)}", $"Failed to create the group {groupName}", ScriptOptions.RootRequired, cancellationToken);
  }

  public async Task DeleteGroupAsync(string groupName, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Deleting group: {GroupName}", groupName);
    await _executor.ExecuteOrThrowAsync($"$s groupdel -- {Quote(groupName)}", $"Failed to delete the group {groupName}", ScriptOptions.RootRequired, cancellationToken);
  }

  public async Task AddUserToGroupAsync(string username, string groupName, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Adding user {Username} to group {GroupName}", username, groupName);
    await _executor.ExecuteOrThrowAsync($"$s usermod -aG {Quote(groupName)} -- {Quote(username)}",
      $"Failed to add {username} to the group {groupName}", ScriptOptions.RootRequired, cancellationToken);
  }

  public async Task RemoveUserFromGroupAsync(string username, string groupName, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Removing user {Username} from group {GroupName}", username, groupName);
    await _executor.ExecuteOrThrowAsync($"$s gpasswd -d {Quote(username)} -- {Quote(groupName)}",
      $"Failed to remove {username} from the group {groupName}", ScriptOptions.RootRequired, cancellationToken);
  }

  private Task SetPasswordAsync(string username, string password, string errorMessage, CancellationToken cancellationToken) =>
    _executor.ExecuteOrThrowAsync("$s chpasswd", errorMessage,
      ScriptOptions.RootRequired with { Input = $"{username}:{password}\n", IsSensitive = true }, cancellationToken);

  private static void ValidatePassword(string password)
  {
    // chpasswd reads one user per line, so a line break would change the password of another user
    if (password.Length == 0 || password.Any(char.IsControl))
      throw new ArgumentException("The password must not be empty or contain control characters.");
  }

  private static void ValidatePasswordUser(string username)
  {
    // chpasswd reads lines like "user:password", so these characters would change the password of another user.
    // Everything else is allowed, because directory services may have unusual names.
    if (username.Length == 0 || username.Any(c => c == ':' || char.IsControl(c)))
      throw new ArgumentException("The user name must not be empty or contain colons or control characters.");
  }

  private static void ValidateNewName(string name)
  {
    if (!AccountName.IsValid(name))
      throw new ArgumentException($"The name '{name}' is not valid. Use letters, digits and _ . - and do not start with a dot or hyphen.");
  }

  private static PasswordState ParsePasswordState(string hashStart) => hashStart switch
  {
    "" => PasswordState.Empty,
    "!" or "!!" or "!*" => PasswordState.None,
    ['!', ..] => PasswordState.Locked,
    ['*', ..] or "x" => PasswordState.None,
    _ => PasswordState.Set
  };

  /// <summary>
  /// Removes the name from a line like "root   pts/0   192.168.1.5   Mon Jan  1 10:00:00 +0100 2026"
  /// </summary>
  private static string ParseLastLogin(string username, string line)
  {
    var words = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    return string.Join(' ', words.FirstOrDefault() == username ? words.Skip(1) : words);
  }

  private static int ParseId(string id) =>
    int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : -1;

  private static string[] SplitLines(string output) =>
    output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
