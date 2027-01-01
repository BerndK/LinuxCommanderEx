namespace LinuxCommanderEx.Core.Features.EnvironmentVariables;

/// <summary>
/// Defines who gets an environment variable
/// </summary>
public enum EnvironmentVariableScope
{
  /// <summary>All users (/etc/environment)</summary>
  System,

  /// <summary>The current user (shell startup files in the home directory)</summary>
  User,

  /// <summary>Set at login by something else, e.g. /etc/profile.d or sshd. Read-only.</summary>
  Session
}

/// <summary>
/// Syntax of a file that defines environment variables
/// </summary>
public enum EnvironmentFileFormat
{
  /// <summary>/etc/environment, read by pam_env: literal values without any expansion</summary>
  PamEnvironment,

  /// <summary>Shell startup file with export statements</summary>
  Shell
}

/// <summary>
/// Result of comparing the definition of a variable with the current environment
/// </summary>
public enum EnvironmentVariableState
{
  /// <summary>The current value is the defined one</summary>
  Matches,

  /// <summary>Not applied yet, or overridden elsewhere</summary>
  Differs,

  /// <summary>Not part of the current environment, e.g. because it was added after the login</summary>
  NotSet,

  /// <summary>Cannot be checked: too complex, or only set in interactive shells</summary>
  Unknown
}

/// <summary>
/// A file that defines environment variables
/// </summary>
/// <param name="IsInteractiveOnly">Whether login shells without a terminal may ignore the file</param>
public record EnvironmentFile(string Path, EnvironmentVariableScope Scope, EnvironmentFileFormat Format, bool IsInteractiveOnly = false);

/// <summary>
/// An environment variable and the place where it is defined
/// </summary>
public record EnvironmentVariable
{
  public required string Name { get; init; }

  /// <summary>
  /// The value as defined. In shell files $NAME is a reference, \$ a literal dollar sign and \\ a literal backslash.
  /// </summary>
  public required string Value { get; init; }

  public required EnvironmentVariableScope Scope { get; init; }

  /// <summary>
  /// The defining file, or null for session variables
  /// </summary>
  public EnvironmentFile? File { get; init; }

  /// <summary>
  /// Zero-based index of the defining line
  /// </summary>
  public int LineIndex { get; init; }

  /// <summary>
  /// The defining line. Used to detect that the file was changed in the meantime.
  /// </summary>
  public string RawLine { get; init; } = string.Empty;

  /// <summary>
  /// Whether the variable can be changed and deleted
  /// </summary>
  public bool IsEditable { get; init; }

  /// <summary>
  /// The value in a login shell started by the app, or null if it is not set there.
  /// Such a shell inherits the environment of the app or SSH connection, so system-wide changes show up after reconnecting.
  /// </summary>
  public string? CurrentValue { get; init; }

  /// <summary>
  /// Whether the current value corresponds to the definition
  /// </summary>
  public EnvironmentVariableState State { get; init; }
}
