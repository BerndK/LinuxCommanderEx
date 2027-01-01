namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// Result of command execution
/// </summary>
public class CommandResult
{
  /// <summary>
  /// Exit code of the command
  /// </summary>
  public int ExitCode { get; set; }

  /// <summary>
  /// Standard output
  /// </summary>
  public string StandardOutput { get; set; } = string.Empty;

  /// <summary>
  /// Standard error
  /// </summary>
  public string StandardError { get; set; } = string.Empty;

  /// <summary>
  /// Whether the command was successful
  /// </summary>
  public bool IsSuccess => ExitCode == 0;

  /// <summary>
  /// Creates an error result
  /// </summary>
  public static CommandResult ErrorResult(string error)
  {
    return new CommandResult
    {
      ExitCode = -1,
      StandardError = error
    };
  }
}
