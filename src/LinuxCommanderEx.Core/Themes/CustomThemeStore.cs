using System.Text.Json.Nodes;
using LinuxCommanderEx.Core.Infrastructure;

namespace LinuxCommanderEx.Core.Themes;

/// <summary>
/// Loads and saves the themes of the user. Entries that cannot be read are kept in the file.
/// </summary>
/// <param name="filePath">Path of the file. It does not have to exist.</param>
public class CustomThemeStore(string filePath)
{
  public const string FileName = "themes.json";
  private const string SectionName = "Themes";

  /// <summary>
  /// Loads all valid themes. Never throws, so that a damaged file does not prevent the start of the application.
  /// </summary>
  /// <param name="errors">Describes what could not be loaded</param>
  public IReadOnlyList<ColorTheme> Load(out IReadOnlyList<string> errors)
  {
    var themes = new List<ColorTheme>();
    var messages = new List<string>();
    errors = messages;
    try
    {
      if (JsonFile.Read(filePath)[SectionName] is not JsonObject section) return themes;

      foreach (var (name, node) in section)
      {
        var error = ThemeName.GetError(name, themes.Select(t => t.Name));
        if (error is null && TryParse(name, node, out error) is { } theme)
          themes.Add(theme);
        else
          messages.Add($"Theme '{name}': {error}");
      }
    }
    catch (Exception ex)
    {
      messages.Add($"Failed to read '{filePath}': {ex.Message}");
    }

    return themes;
  }

  /// <summary>
  /// Adds a theme or replaces the one with the same name
  /// </summary>
  /// <param name="theme">The theme to save</param>
  /// <param name="oldName">The previous name of a renamed theme</param>
  public void Save(ColorTheme theme, string? oldName = null)
  {
    var root = JsonFile.Read(filePath);
    if (root[SectionName] is not JsonObject section)
      root[SectionName] = section = new JsonObject();

    if (oldName != null)
      section.Remove(oldName);
    // The name may differ in upper and lower case, but setting a value would keep the old one
    section.Remove(theme.Name);

    var colors = new JsonObject();
    foreach (var color in ColorTheme.AllColors)
      colors[color.ToString()] = theme[color].ToHex();
    section[theme.Name] = colors;
    JsonFile.Write(filePath, root);
  }

  public void Delete(string name)
  {
    var root = JsonFile.Read(filePath);
    if (root[SectionName] is JsonObject section && section.Remove(name))
      JsonFile.Write(filePath, root);
  }

  private static ColorTheme? TryParse(string name, JsonNode? node, out string? error)
  {
    var colors = new List<RgbColor>();
    foreach (var color in ColorTheme.AllColors)
    {
      if (node is not JsonObject values || values[color.ToString()] is not JsonValue value
          || !value.TryGetValue(out string? text) || !RgbColor.TryParse(text, out var rgb))
      {
        error = $"The color '{color}' is missing or not in the format #RRGGBB.";
        return null;
      }

      colors.Add(rgb);
    }

    error = null;
    return new ColorTheme(name, colors);
  }
}
