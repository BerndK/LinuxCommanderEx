using LinuxCommanderEx.Core.Infrastructure;
using Terminal.Gui.Drawing;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace LinuxCommanderEx.Tui.Theme;

/// <summary>
/// Colors for the display of managed systems. They do not depend on the theme.
/// </summary>
public static class HostColors
{
  public static Attribute GetAttribute(ManagedSystem system) =>
    new(ToColor(system.Color.Foreground), ToColor(system.Color.Background));

  private static Color ToColor(RgbColor color) => new(color.R, color.G, color.B);
}
