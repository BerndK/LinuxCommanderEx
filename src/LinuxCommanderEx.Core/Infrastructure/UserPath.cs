namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// Paths of local files that the user has entered, e.g. in a configuration file
/// </summary>
public static class UserPath
{
  /// <summary>
  /// Returns the full path. A leading ~ and environment variables (%NAME%) are replaced.
  /// </summary>
  /// <remarks>
  /// Normally the shell replaces the ~, so .NET takes it as the name of a folder, also on Linux.
  /// ~user is not supported.
  /// </remarks>
  public static string Resolve(string path)
  {
    path = Environment.ExpandEnvironmentVariables(path.Trim());
    if (path == "~" || path.StartsWith("~/") || path.StartsWith("~\\"))
    {
      var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
      path = Path.Combine(userProfile, path[1..].TrimStart('/', '\\'));
    }

    return Path.GetFullPath(path);
  }
}
