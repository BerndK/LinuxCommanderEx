namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// Helper for building shell commands
/// </summary>
public static class ShellHelper
{
  /// <summary>
  /// Quotes a value, so that the shell takes it literally as a single argument
  /// </summary>
  public static string Quote(string value) => "'" + value.Replace("'", "'\\''") + "'";
}
