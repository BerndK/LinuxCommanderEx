using System.Text.Json.Nodes;
using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Core.Themes;
using Terminal.Gui.Configuration;
using Terminal.Gui.Drawing;

namespace LinuxCommanderEx.Tui.Theme;

/// <summary>
/// Converts between the colors of a theme and the schemes of Terminal.Gui
/// </summary>
public static class ThemeSchemes
{
  private const double MinContrast = 3;

  /// <summary>
  /// Creates the schemes in the configuration format of Terminal.Gui
  /// </summary>
  public static JsonObject ToJson(ColorTheme t) => new()
  {
    ["Base"] = CreateScheme(t, ThemeColor.Background, ThemeColor.Text, ThemeColor.HotKey, ThemeColor.Field),
    ["Accent"] = CreateScheme(t, ThemeColor.Dialog, ThemeColor.DialogText, ThemeColor.DialogHotKey, ThemeColor.Background),
    ["Dialog"] = CreateScheme(t, ThemeColor.Dialog, ThemeColor.DialogText, ThemeColor.DialogHotKey, ThemeColor.Background),
    ["Menu"] = CreateScheme(t, ThemeColor.Menu, ThemeColor.MenuText, ThemeColor.MenuHotKey, ThemeColor.Background),
    ["Error"] = CreateScheme(t
      .With(ThemeColor.HotKey, t[ThemeColor.Red])
      .With(ThemeColor.Selection, t[ThemeColor.Red])
      .With(ThemeColor.SelectionText, t[ThemeColor.Background]),
      ThemeColor.Dialog, ThemeColor.DialogText, ThemeColor.Red, ThemeColor.Background),
  };

  /// <summary>
  /// Reads the colors of the active theme, also if it was not created by this class. Such a theme can have more
  /// different colors, so the result may look slightly different.
  /// </summary>
  public static ColorTheme FromActiveTheme(string name)
  {
    var main = SchemeManager.GetScheme(Schemes.Base);
    var dialog = SchemeManager.GetScheme(Schemes.Dialog);
    var menu = SchemeManager.GetScheme(Schemes.Menu);

    var theme = new ColorTheme(name, ColorTheme.AllColors.Select(color => color switch
    {
      ThemeColor.Background => GetBackground(main, VisualRole.Normal),
      ThemeColor.Text => GetForeground(main, VisualRole.Normal),
      ThemeColor.Muted => GetForeground(main, VisualRole.Disabled),
      ThemeColor.HotKey => GetForeground(main, VisualRole.HotNormal),
      ThemeColor.Field => GetBackground(main, VisualRole.Editable),
      ThemeColor.Selection => GetBackground(main, VisualRole.Focus),
      ThemeColor.SelectionText => GetForeground(main, VisualRole.Focus),
      ThemeColor.Dialog => GetBackground(dialog, VisualRole.Normal),
      ThemeColor.DialogText => GetForeground(dialog, VisualRole.Normal),
      ThemeColor.DialogHotKey => GetForeground(dialog, VisualRole.HotNormal),
      ThemeColor.Menu => GetBackground(menu, VisualRole.Normal),
      ThemeColor.MenuText => GetForeground(menu, VisualRole.Normal),
      ThemeColor.MenuHotKey => GetForeground(menu, VisualRole.HotNormal),
      ThemeColor.Red => GetForeground(SchemeManager.GetScheme(Schemes.Error), VisualRole.Normal),
      ThemeColor.Green => GetForeground(main, VisualRole.CodeString),
      ThemeColor.Yellow => GetForeground(main, VisualRole.CodeType),
      ThemeColor.Orange => GetForeground(main, VisualRole.CodeNumber),
      ThemeColor.Purple => GetForeground(main, VisualRole.CodeKeyword),
      ThemeColor.Cyan => GetForeground(main, VisualRole.CodeOperator),
      _ => throw new ArgumentOutOfRangeException(nameof(color), color, null),
    }));

    // Fields of Terminal.Gui themes can have their own text color, which may be the only one that is readable there
    if (theme[ThemeColor.Text].GetContrast(theme[ThemeColor.Field]) < MinContrast)
      theme = theme.With(ThemeColor.Field, GetFieldColor(theme[ThemeColor.Background], theme[ThemeColor.Text]));
    if (theme[ThemeColor.HotKey].GetContrast(theme[ThemeColor.Field]) < MinContrast)
      theme = theme.With(ThemeColor.HotKey, theme[ThemeColor.Text]);
    return theme;
  }

  /// <summary>
  /// Returns a variant of the background with more contrast to the text
  /// </summary>
  private static RgbColor GetFieldColor(RgbColor background, RgbColor text)
  {
    var target = text.GetReadableTextColor();
    return new RgbColor(Mix(background.R, target.R), Mix(background.G, target.G), Mix(background.B, target.B));

    static byte Mix(byte a, byte b) => (byte)((a * 2 + b) / 3);
  }

  public static Color ToColor(RgbColor color) => new(color.R, color.G, color.B);

  public static RgbColor ToRgb(Color color) => new(color.R, color.G, color.B);

  private static RgbColor GetForeground(Scheme scheme, VisualRole role)
  {
    var color = scheme.GetAttributeForRole(role).Foreground;
    // No color: the default of the terminal, which is unknown
    return color.A != 0 ? ToRgb(color) : GetBackground(scheme, role).GetReadableTextColor();
  }

  private static RgbColor GetBackground(Scheme scheme, VisualRole role)
  {
    var attribute = scheme.GetAttributeForRole(role);
    if (attribute.Background.A != 0) return ToRgb(attribute.Background);

    return attribute.Foreground.A != 0 ? ToRgb(attribute.Foreground).GetReadableTextColor() : new RgbColor(0, 0, 0);
  }

  private static JsonObject CreateScheme(ColorTheme t, ThemeColor background, ThemeColor text, ThemeColor hotKey, ThemeColor field)
  {
    return new JsonObject
    {
      ["Normal"] = Colors(text, background),
      ["HotNormal"] = Colors(hotKey, background, "Underline"),
      ["Focus"] = Colors(ThemeColor.SelectionText, ThemeColor.Selection),
      ["HotFocus"] = Colors(ThemeColor.SelectionText, ThemeColor.Selection, "Underline"),
      // Text and HotKey belong to the backgrounds that are used for fields
      ["Active"] = Colors(ThemeColor.HotKey, field, "Bold"),
      ["HotActive"] = Colors(ThemeColor.HotKey, field, "Bold, Underline"),
      ["Highlight"] = Colors(hotKey, background, "Italic"),
      ["Disabled"] = Colors(ThemeColor.Muted, background),
      ["Editable"] = Colors(ThemeColor.Text, field),
      ["ReadOnly"] = Colors(text, background),
      ["Code"] = Colors(text, background),
      ["CodeComment"] = Colors(ThemeColor.Muted, background, "Italic"),
      ["CodeKeyword"] = Colors(ThemeColor.Purple, background),
      ["CodeString"] = Colors(ThemeColor.Green, background),
      ["CodeNumber"] = Colors(ThemeColor.Orange, background),
      ["CodeConstant"] = Colors(ThemeColor.Orange, background),
      ["CodeOperator"] = Colors(ThemeColor.Cyan, background),
      ["CodeType"] = Colors(ThemeColor.Yellow, background),
      ["CodeAttribute"] = Colors(ThemeColor.Yellow, background),
      ["CodePreprocessor"] = Colors(ThemeColor.Red, background),
      ["CodeFunctionName"] = Colors(hotKey, background),
      ["CodeIdentifier"] = Colors(text, background),
      ["CodePunctuation"] = Colors(text, background),
    };

    JsonObject Colors(ThemeColor foregroundColor, ThemeColor backgroundColor, string style = "None") => new()
    {
      ["Foreground"] = t[foregroundColor].ToHex(),
      ["Background"] = t[backgroundColor].ToHex(),
      ["Style"] = style,
    };
  }
}
