namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// Turns a script into a command that behaves the same on all systems, and a failed result into an exception
/// </summary>
internal static class ShellScript
{
  /// <summary>
  /// Creates the command line for a script
  /// </summary>
  public static string CreateCommand(string script, ScriptOptions options)
  {
    // SSH sessions of normal users often have no sbin directories in the path
    var setEnvironment = options.KeepsEnvironment
      ? ":"
      : "PATH=\"$PATH:/usr/local/sbin:/usr/sbin:/sbin\"; LC_ALL=C.UTF-8; export PATH LC_ALL";
    var checkTool = options.RequiredTool is not { } tool
      ? ":"
      : $"command -v {tool} > /dev/null || {{ echo '{tool} is not installed on this system.' >&2; exit 127; }}";
    const string useSudo = "s=; [ \"$(id -u)\" = 0 ] || s='sudo -n'";
    var setPrefix = options.Root switch
    {
      RootAccess.Required => useSudo,
      RootAccess.Optional => $"{useSudo}\n[ -z \"$s\" ] || $s true 2> /dev/null || s=",
      _ => "s="
    };

    // sh is used because the login shell of the user may have another syntax
    var command = $"""
                   {setEnvironment}
                   {checkTool}
                   {setPrefix}
                   {script}
                   """;
    return $"sh -c {ShellHelper.Quote(command.ReplaceLineEndings("\n"))}";
  }

  /// <returns>The standard output</returns>
  /// <exception cref="CommandException">The script has failed</exception>
  public static string GetOutput(CommandResult result, string errorMessage)
  {
    if (result.IsSuccess)
      return result.StandardOutput;

    var details = result.StandardError.Trim();
    if (details.Length == 0)
      throw new CommandException($"{errorMessage} (exit code {result.ExitCode}). Is a system connected?", result);

    var hint = details.StartsWith("sudo:") ? "\nThis needs root or passwordless sudo." : string.Empty;
    throw new CommandException($"{errorMessage}:\n{details}{hint}", result);
  }
}
