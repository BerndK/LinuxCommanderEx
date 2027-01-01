namespace LinuxCommanderEx.Core.Themes;

/// <summary>
/// Rules for the names of custom themes
/// </summary>
public static class ThemeName
{
  /// <summary>
  /// Returns an error message, or null if a theme can have this name
  /// </summary>
  /// <param name="name">The name to check</param>
  /// <param name="usedNames">The names of all other themes. Upper and lower case do not matter.</param>
  public static string? GetError(string name, IEnumerable<string> usedNames)
  {
    if (string.IsNullOrWhiteSpace(name))
      return "Please enter a name for the theme.";
    // Terminal.Gui uses the name as part of a configuration path
    if (name.Contains(':'))
      return "The name must not contain a colon.";
    if (usedNames.Contains(name, StringComparer.OrdinalIgnoreCase))
      return $"There is already a theme with the name '{name}'.";
    return null;
  }

  /// <summary>
  /// Suggests an unused name for the copy of a theme
  /// </summary>
  public static string GetCopyName(string name, IReadOnlyCollection<string> usedNames)
  {
    var copyName = $"My {name}";
    for (var i = 2; usedNames.Contains(copyName, StringComparer.OrdinalIgnoreCase); i++)
      copyName = $"My {name} {i}";
    return copyName;
  }
}
