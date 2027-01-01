using System.Text.Json.Nodes;
using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Core.Themes;

namespace LinuxCommanderEx.Core.Configuration;

/// <summary>
/// The folder with all files that belong to the user. It is separate from the program folder, so that updates do not touch it.
/// </summary>
public static class UserDataFolder
{
  public static string DefaultPath =>
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".linuxcommander");

  /// <summary>
  /// Takes over the data of earlier versions, which stored it next to appsettings.json.
  /// Existing files in the user folder are never changed, and the old files are kept.
  /// </summary>
  /// <param name="userFolder">The folder to create the files in</param>
  /// <param name="oldFolders">Folders to search. For each file, the first one that contains it is used.</param>
  /// <returns>Describes what could not be taken over. Never throws, so that the application can start anyway.</returns>
  public static IReadOnlyList<string> Migrate(string userFolder, params string[] oldFolders)
  {
    var errors = new List<string>();
    TryMigrate(CustomThemeStore.FileName, target => CopyFile(CustomThemeStore.FileName, target, oldFolders));
    TryMigrate(RemoteSystemConfigService.FileName, target => CopyPrivateFile(RemoteSystemConfigService.FileName, target, oldFolders));
    TryMigrate(AppSettingsStore.FileName, target => CopySettings(target, oldFolders));
    return errors;

    void TryMigrate(string fileName, Action<string> migrate)
    {
      try
      {
        var target = Path.Combine(userFolder, fileName);
        if (!File.Exists(target))
          migrate(target);
      }
      catch (Exception ex)
      {
        errors.Add($"Failed to take over '{fileName}' from an earlier version: {ex.Message}");
      }
    }
  }

  private static void CopyFile(string fileName, string target, string[] oldFolders)
  {
    if (FindFile(fileName, oldFolders) is not { } source) return;

    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
    File.Copy(source, target);
  }

  /// <summary>
  /// Copies a file that may contain passwords. Unlike <see cref="File.Copy(string, string)"/>, this does not keep the permissions.
  /// </summary>
  private static void CopyPrivateFile(string fileName, string target, string[] oldFolders)
  {
    if (FindFile(fileName, oldFolders) is { } source)
      PrivateFile.WriteAllText(target, File.ReadAllText(source));
  }

  private static string? FindFile(string fileName, string[] folders) =>
    folders.Select(folder => Path.Combine(folder, fileName)).FirstOrDefault(File.Exists);

  /// <summary>
  /// Copies only the settings that the application itself has written to appsettings.json. All others are defaults.
  /// </summary>
  private static void CopySettings(string target, string[] oldFolders)
  {
    foreach (var folder in oldFolders)
    {
      var section = JsonFile.Read(Path.Combine(folder, AppSettingsStore.DefaultsFileName))[AppSettingsStore.SectionName] as JsonObject;
      var theme = GetText(section, nameof(AppSettings.Theme));
      var startupScenario = GetText(section, nameof(AppSettings.StartupScenario));
      if (theme is null && startupScenario is null) continue;

      var store = new AppSettingsStore(target);
      if (theme != null) store.SaveTheme(theme);
      if (startupScenario != null) store.SaveStartupScenario(startupScenario);
      return;
    }
  }

  private static string? GetText(JsonObject? section, string key) =>
    section?[key] is JsonValue value && value.TryGetValue(out string? text) && !string.IsNullOrWhiteSpace(text) ? text : null;
}
