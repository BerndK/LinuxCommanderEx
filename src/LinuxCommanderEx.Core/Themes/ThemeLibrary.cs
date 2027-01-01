using LinuxCommanderEx.Core.Infrastructure;

namespace LinuxCommanderEx.Core.Themes;

/// <summary>
/// The themes that are delivered with the application
/// </summary>
public static class ThemeLibrary
{
  private static readonly Lazy<IReadOnlyList<ColorTheme>> LazyThemes = new(() => Load("themes.txt"));
  private static readonly Lazy<IReadOnlyList<ColorTheme>> LazyExtendedThemes = new(() => Load("themes-extended.txt"));

  /// <summary>
  /// A small selection
  /// </summary>
  public static IReadOnlyList<ColorTheme> Themes => LazyThemes.Value;

  /// <summary>
  /// A large collection of other themes
  /// </summary>
  public static IReadOnlyList<ColorTheme> ExtendedThemes => LazyExtendedThemes.Value;

  private static IReadOnlyList<ColorTheme> Load(string fileName)
  {
    var resourceName = $"LinuxCommanderEx.Core.Themes.{fileName}";
    using var stream = typeof(ThemeLibrary).Assembly.GetManifestResourceStream(resourceName)
                       ?? throw new InvalidOperationException($"The resource '{resourceName}' is missing.");
    using var reader = new StreamReader(stream);

    var themes = new List<ColorTheme>();
    while (reader.ReadLine() is { } line)
    {
      if (line.Length > 0 && line[0] != '#')
        themes.Add(Parse(line));
    }

    return themes;
  }

  private static ColorTheme Parse(string line)
  {
    var parts = line.Split('|');
    return new ColorTheme(parts[0], parts[1].Split(' ').Select(RgbColor.Parse));
  }
}
