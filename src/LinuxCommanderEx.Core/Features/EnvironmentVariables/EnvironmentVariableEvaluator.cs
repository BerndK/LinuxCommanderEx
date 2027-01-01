using LinuxCommanderEx.Core.Infrastructure;

namespace LinuxCommanderEx.Core.Features.EnvironmentVariables;

/// <summary>
/// Compares definitions of variables with the current environment and creates the matching shell commands
/// </summary>
public static class EnvironmentVariableEvaluator
{
  /// <summary>
  /// Compares a definition with the current environment
  /// </summary>
  public static EnvironmentVariableState GetState(EnvironmentVariable variable, IReadOnlyDictionary<string, string> environment)
  {
    if (variable.File is not { } file)
      return EnvironmentVariableState.Matches; // taken from the environment itself
    if (!variable.IsEditable)
      return EnvironmentVariableState.Unknown;

    var current = environment.GetValueOrDefault(variable.Name);
    if (current is not null && IsMatch(variable.Name, variable.Value, file.Format, current, environment))
      return EnvironmentVariableState.Matches;
    if (file.IsInteractiveOnly)
      return EnvironmentVariableState.Unknown;
    return current is null ? EnvironmentVariableState.NotSet : EnvironmentVariableState.Differs;
  }

  /// <summary>
  /// Gets the value without references, e.g. for programs that do not expand them
  /// </summary>
  public static string Resolve(string name, string value, EnvironmentFileFormat format, IReadOnlyDictionary<string, string> environment)
  {
    if (format == EnvironmentFileFormat.PamEnvironment)
      return value;

    // Prefer the current value: expanding "$HOME/bin:$PATH" again would add the folder twice
    return environment.TryGetValue(name, out var current) && IsMatch(name, value, format, current, environment)
      ? current
      : ShellValue.Expand(value, environment.GetValueOrDefault);
  }

  /// <summary>
  /// Creates the command that sets the variable in a running shell
  /// </summary>
  public static string CreateExportCommand(EnvironmentVariableScope scope, string name, string value) =>
    $"export {name}={(scope == EnvironmentVariableScope.System ? ShellHelper.Quote(value) : ShellValue.Encode(value))}";

  private static bool IsMatch(string name, string value, EnvironmentFileFormat format, string current,
    IReadOnlyDictionary<string, string> environment)
  {
    if (format == EnvironmentFileFormat.PamEnvironment)
      return current == value;

    // The previous value in "$HOME/bin:$PATH" is not known, so only the parts around it can be compared
    var parts = ShellValue.Expand(value, n => n == name ? "\0" : environment.GetValueOrDefault(n)).Split('\0');
    return parts.Length == 1
      ? current == parts[0]
      : current.Length >= parts[0].Length + parts[^1].Length
        && current.StartsWith(parts[0], StringComparison.Ordinal)
        && current.EndsWith(parts[^1], StringComparison.Ordinal);
  }
}
