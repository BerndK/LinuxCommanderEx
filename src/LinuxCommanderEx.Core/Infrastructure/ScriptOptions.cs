namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// Whether the commands with the prefix <c>$s</c> in a script run as root
/// </summary>
public enum RootAccess
{
  /// <summary>Root is not needed: <c>$s</c> is always empty</summary>
  None,

  /// <summary>Uses root if possible. Without it the script also works, but may return less.</summary>
  Optional,

  /// <summary>Commands with <c>$s</c> fail if the user is not root and has no passwordless sudo</summary>
  Required
}

/// <summary>
/// Options for executing a script with an <see cref="ICommandExecutor"/>
/// </summary>
public record ScriptOptions
{
  public static readonly ScriptOptions NoRoot = new();
  public static readonly ScriptOptions RootOptional = new() { Root = RootAccess.Optional };
  public static readonly ScriptOptions RootRequired = new() { Root = RootAccess.Required };

  public RootAccess Root { get; init; }

  /// <summary>
  /// Text for the standard input of the script, or null. Unlike the script, it is not visible in the process list,
  /// and it is never logged.
  /// </summary>
  public string? Input { get; init; }

  /// <summary>Whether the script or its output may contain secrets: neither of them is logged</summary>
  public bool IsSensitive { get; init; }

  /// <summary>Command that must be installed on the managed system, or null</summary>
  public string? RequiredTool { get; init; }

  /// <summary>
  /// Whether the script gets the environment of the user unchanged. Its output then depends on the language of the
  /// system, so this is only for scripts that read the environment itself.
  /// </summary>
  public bool KeepsEnvironment { get; init; }
}
