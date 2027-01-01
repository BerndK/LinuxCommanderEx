using System.Text.Json.Nodes;
using LinuxCommanderEx.Core.Configuration;
using LinuxCommanderEx.Core.Themes;
using Terminal.Gui.Configuration;

namespace LinuxCommanderEx.Tui.Theme;

/// <summary>
/// Where a theme comes from. The names are shown to the user.
/// </summary>
public enum ThemeOrigin
{
  /// <summary>Created by the user</summary>
  Custom,

  /// <summary>Delivered with this application</summary>
  App,

  /// <summary>Delivered with this application, but only shown on request because there are so many</summary>
  Extended,

  /// <summary>Part of Terminal.Gui, or of its own configuration files</summary>
  TerminalGui,
}

/// <summary>
/// A theme that can be selected
/// </summary>
/// <param name="Name">Unique name</param>
/// <param name="Origin">Where the theme comes from</param>
/// <param name="Colors">The colors; null for themes of Terminal.Gui</param>
public sealed record ThemeEntry(string Name, ThemeOrigin Origin, ColorTheme? Colors);

/// <summary>
/// Provides all themes and applies them. Terminal.Gui only gets to know the active theme, because
/// its configuration would become very slow with hundreds of them.
/// </summary>
public class ThemeService(CustomThemeStore customThemes, AppSettingsStore settings)
{
  private IReadOnlyList<ThemeEntry> _terminalGuiThemes = [];

  /// <summary>
  /// All themes: first the ones of the user, then the others by name
  /// </summary>
  public IReadOnlyList<ThemeEntry> Themes { get; private set; } = [];

  /// <summary>
  /// Describes custom themes that could not be loaded
  /// </summary>
  public IReadOnlyList<string> LoadErrors { get; private set; } = [];

  /// <summary>
  /// The name of the theme that is used after leaving the preview
  /// </summary>
  public string SavedTheme { get; private set; } = ThemeManager.DEFAULT_THEME_NAME;

  /// <summary>
  /// Loads the themes and applies the configured one. Must be called after the initialization of Terminal.Gui.
  /// </summary>
  /// <param name="theme">Name of the theme. If it is empty or unknown, Terminal.Gui decides.</param>
  public void Initialize(string? theme)
  {
    _terminalGuiThemes = ThemeManager.GetThemeNames().Select(name => new ThemeEntry(name, ThemeOrigin.TerminalGui, null)).ToList();
    LoadThemes();

    if (Find(theme) is { } entry)
      Preview(entry);
    else
      Apply(new JsonObject());
    SavedTheme = ThemeManager.Theme;
  }

  public ThemeEntry? Find(string? name) =>
    Themes.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));

  /// <summary>
  /// Shows a theme until <see cref="DiscardPreview"/> is called
  /// </summary>
  public void Preview(ThemeEntry entry)
  {
    if (entry.Colors is { } colors)
      Preview(colors);
    else
      Apply(new JsonObject { ["Theme"] = entry.Name });
  }

  /// <inheritdoc cref="Preview(ThemeEntry)"/>
  public void Preview(ColorTheme theme) => Apply(new JsonObject
  {
    ["Theme"] = theme.Name,
    ["Themes"] = new JsonObject { [theme.Name] = new JsonObject { ["Schemes"] = ThemeSchemes.ToJson(theme) } },
  });

  public void DiscardPreview()
  {
    if (ThemeManager.Theme != SavedTheme && Find(SavedTheme) is { } entry)
      Preview(entry);
  }

  /// <summary>
  /// Uses a theme from now on, also after a restart
  /// </summary>
  public void Use(ThemeEntry entry)
  {
    settings.SaveTheme(entry.Name);
    SavedTheme = entry.Name;
    Preview(entry);
  }

  /// <summary>
  /// Returns the colors of a theme as a starting point for a new one. The theme must be active.
  /// </summary>
  public static ColorTheme GetColors(ThemeEntry entry) => entry.Colors ?? ThemeSchemes.FromActiveTheme(entry.Name);

  /// <summary>
  /// Saves a custom theme and uses it
  /// </summary>
  /// <param name="theme">The new or changed theme</param>
  /// <param name="oldName">The previous name of a changed theme</param>
  public void SaveCustom(ColorTheme theme, string? oldName)
  {
    customThemes.Save(theme, oldName);
    LoadThemes();
    Use(Find(theme.Name)!);
  }

  public void DeleteCustom(ThemeEntry entry)
  {
    customThemes.Delete(entry.Name);
    LoadThemes();
    if (entry.Name == SavedTheme)
      Use(Find(ThemeManager.DEFAULT_THEME_NAME)!);
  }

  private void LoadThemes()
  {
    var defaults = ThemeLibrary.Themes.Select(t => new ThemeEntry(t.Name, ThemeOrigin.App, t))
      .Concat(_terminalGuiThemes)
      .Concat(ThemeLibrary.ExtendedThemes.Select(t => new ThemeEntry(t.Name, ThemeOrigin.Extended, t)))
      .DistinctBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
      .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
      .ToList();
    var defaultNames = defaults.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    var custom = customThemes.Load(out var errors).ToLookup(t => defaultNames.Contains(t.Name));
    LoadErrors = [.. errors, .. custom[true].Select(t => $"Theme '{t.Name}': {ThemeName.GetError(t.Name, defaultNames)}")];
    Themes = [.. custom[false].Select(t => new ThemeEntry(t.Name, ThemeOrigin.Custom, t)), .. defaults];
  }

  /// <summary>
  /// Applies a configuration, adds a border to the menus and removes the shadow of the buttons in all themes
  /// </summary>
  private static void Apply(JsonObject config)
  {
    config["Menu"] = CreateMenuSettings();
    config["Button"] = CreateButtonSettings();
    if (config["Themes"] is not JsonObject themes)
      config["Themes"] = themes = new JsonObject();
    // The only theme of Terminal.Gui that overrides the default for all themes with "no border"
    GetOrAddTheme(themes, "8-Bit")["Menu"] = CreateMenuSettings();
    // The only themes of Terminal.Gui that override the default for all themes with a shadow
    GetOrAddTheme(themes, "Dark")["Button"] = CreateButtonSettings();
    GetOrAddTheme(themes, "Light")["Button"] = CreateButtonSettings();

    TuiConfigurationBuilder.Shared.RuntimeConfig = config.ToJsonString();
    TuiConfigurationBuilder.Shared.ApplyToStaticFacades();
  }

  private static JsonObject GetOrAddTheme(JsonObject themes, string name)
  {
    if (themes[name] is not JsonObject theme)
      themes[name] = theme = new JsonObject();
    return theme;
  }

  private static JsonObject CreateMenuSettings() => new() { ["DefaultBorderStyle"] = "Single" };

  /// <summary>
  /// The shadow of a button is cut off if there is no free row below it
  /// </summary>
  private static JsonObject CreateButtonSettings() => new() { ["DefaultShadow"] = "None" };
}
