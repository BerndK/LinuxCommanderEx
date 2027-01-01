namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// Writes files with secrets, which other users must not be able to read
/// </summary>
public static class PrivateFile
{
  private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite; // 0600

  /// <summary>
  /// Writes a file that only its owner can access, also if it already exists with other permissions.
  /// The folder is created if it does not exist.
  /// On Windows, the file inherits the permissions of its folder. In the user profile, these already exclude other users
  /// (except administrators, like root on Linux).
  /// </summary>
  public static void WriteAllText(string path, string content)
  {
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);

    var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
    if (!OperatingSystem.IsWindows())
    {
      // The create mode is only used for a new file. Restrict an existing one before the secrets are written.
      options.UnixCreateMode = OwnerOnly;
      if (File.Exists(path))
        File.SetUnixFileMode(path, OwnerOnly);
    }

    using var writer = new StreamWriter(path, options);
    writer.Write(content);
  }
}
