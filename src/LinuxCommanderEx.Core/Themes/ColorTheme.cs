using LinuxCommanderEx.Core.Infrastructure;

namespace LinuxCommanderEx.Core.Themes;

/// <summary>
/// The colors of a theme. The order is used in themes.txt, the names in the file of the custom themes.
/// </summary>
public enum ThemeColor
{
  Background,
  Text,
  Muted,
  HotKey,
  Field,
  Selection,
  SelectionText,
  Dialog,
  DialogText,
  DialogHotKey,
  Menu,
  MenuText,
  MenuHotKey,
  Red,
  Green,
  Yellow,
  Orange,
  Purple,
  Cyan,
}

/// <summary>
/// A named set of colors for the whole user interface. It cannot be changed; <see cref="With"/> creates a copy.
/// </summary>
public sealed class ColorTheme
{
  public static IReadOnlyList<ThemeColor> AllColors { get; } = Enum.GetValues<ThemeColor>();

  private readonly RgbColor[] _colors;

  /// <param name="name">Name of the theme</param>
  /// <param name="colors">One color for each value of <see cref="ThemeColor"/>, in this order</param>
  public ColorTheme(string name, IEnumerable<RgbColor> colors)
  {
    Name = name;
    _colors = colors.ToArray();
    if (_colors.Length != AllColors.Count)
      throw new ArgumentException($"The theme '{name}' has {_colors.Length} instead of {AllColors.Count} colors.", nameof(colors));
  }

  public string Name { get; }

  public RgbColor this[ThemeColor color] => _colors[(int)color];

  /// <summary>
  /// Whether the text is brighter than the background
  /// </summary>
  public bool IsDark
  {
    get
    {
      var black = new RgbColor(0, 0, 0);
      return this[ThemeColor.Text].GetContrast(black) > this[ThemeColor.Background].GetContrast(black);
    }
  }

  public ColorTheme With(ThemeColor color, RgbColor value)
  {
    var colors = _colors.ToArray();
    colors[(int)color] = value;
    return new ColorTheme(Name, colors);
  }

  public ColorTheme WithName(string name) => new(name, _colors);

  public bool HasSameColors(ColorTheme other) => _colors.SequenceEqual(other._colors);
}
