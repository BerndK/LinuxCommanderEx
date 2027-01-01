using System.Text.Json.Nodes;
using LinuxCommanderEx.Core.Infrastructure;

namespace LinuxCommanderEx.Core.Configuration;

/// <summary>
/// Writes the settings that were changed in the application to the settings.json file of the user.
/// It overrides the defaults in appsettings.json, which is replaced by updates and therefore never written.
/// All other content of the file is kept, except comments, which are lost.
/// </summary>
public class AppSettingsStore
{
  public const string FileName = "settings.json";
  public const string DefaultsFileName = "appsettings.json";
  public const string SectionName = "AppSettings";

  private readonly string _filePath;

  public AppSettingsStore(string filePath)
  {
    _filePath = filePath;
  }

  public void SaveTheme(string theme) => Save(nameof(AppSettings.Theme), theme);

  public void SaveStartupScenario(string scenarioId) => Save(nameof(AppSettings.StartupScenario), scenarioId);

  private void Save(string key, string value)
  {
    var root = JsonFile.Read(_filePath);
    if (root[SectionName] is not JsonObject section)
      root[SectionName] = section = new JsonObject();

    section[key] = value;
    JsonFile.Write(_filePath, root);
  }
}
