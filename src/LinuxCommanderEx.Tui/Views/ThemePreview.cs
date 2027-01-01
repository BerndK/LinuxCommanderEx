using System.Drawing;
using Terminal.Gui.Configuration;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Shows a sample of all colors of the active theme. The sample only looks like controls, so it cannot be used,
/// but it shows all states at the same time.
/// </summary>
public class ThemePreview : View
{
  private const int TextWidth = 46;

  private static readonly Line[] Lines =
  [
    new(Schemes.Menu, [new(" "), new("F", VisualRole.HotNormal), new("ile  "), new(" Settings ", VisualRole.Focus), new("  Help")]),
    new(Schemes.Base, []),
    new(Schemes.Base, [new(" Name          "), new("Size  "), new("State")]),
    new(Schemes.Base, [new(" /var/log      "), new("4.0 K "), new("mounted", VisualRole.CodeString)]),
    new(Schemes.Base, [new(" /home/data    120 G  selected row          ", VisualRole.Focus)]),
    new(Schemes.Base, [new(" /srv/share    2.1 T  selected, not focused ", VisualRole.Active)]),
    new(Schemes.Base, [new(" /mnt/old      "), new("disabled", VisualRole.Disabled)]),
    new(Schemes.Base, []),
    new(Schemes.Base, [new(" "), new("S", VisualRole.HotNormal), new("earch: "), new("input field         ", VisualRole.Editable)]),
    new(Schemes.Base, []),
    new(Schemes.Base, [new(" # comment", VisualRole.CodeComment)]),
    new(Schemes.Base, [new(" if ", VisualRole.CodeKeyword), new("count", VisualRole.CodeIdentifier), new(" >= ", VisualRole.CodeOperator),
      new("42", VisualRole.CodeNumber), new(" print", VisualRole.CodeFunctionName), new("("), new("\"text\"", VisualRole.CodeString), new(")")]),
    new(Schemes.Base, [new(" DateTime", VisualRole.CodeType), new(" now;  "), new("#region", VisualRole.CodePreprocessor)]),
    new(Schemes.Base, []),
    new(Schemes.Dialog, [new(" Dialog", VisualRole.HotNormal)]),
    new(Schemes.Dialog, [new(" "), new("N", VisualRole.HotNormal), new("ame: "), new("input field         ", VisualRole.Editable)]),
    new(Schemes.Dialog, [new(" [x] Option   "), new("disabled", VisualRole.Disabled)]),
    new(Schemes.Dialog, [new("              "), new("[ Cancel ]"), new("  "), new("[ OK ]", VisualRole.Focus)]),
    new(Schemes.Base, []),
    new(Schemes.Error, [new(" Error: ", VisualRole.HotNormal), new("access denied    "), new("[ Retry ]", VisualRole.Focus)]),
  ];

  public ThemePreview()
  {
    Title = "Preview";
    BorderStyle = LineStyle.Single;
    SetContentSize(new Size(TextWidth, Lines.Length));
    ViewportSettings |= ViewportSettingsFlags.HasVerticalScrollBar;
  }

  /// <inheritdoc />
  protected override bool OnDrawingContent(DrawContext? context)
  {
    for (var row = 0; row < Viewport.Height && row + Viewport.Y < Lines.Length; row++)
      DrawLine(Lines[row + Viewport.Y], row);

    // The area is not reported as drawn otherwise, and would be cleared again
    context?.AddDrawnRectangle(ViewportToScreen(new Rectangle(Point.Empty, Viewport.Size)));
    return true;
  }

  private void DrawLine(Line line, int row)
  {
    var scheme = SchemeManager.GetScheme(line.Scheme);
    var x = 0;
    foreach (var part in line.Parts)
    {
      SetAttribute(scheme.GetAttributeForRole(part.Role));
      x = Draw(part.Text, x, row);
    }

    SetAttribute(scheme.GetAttributeForRole(VisualRole.Normal));
    Draw(new string(' ', Math.Max(0, Viewport.Width - x)), x, row);
  }

  private int Draw(string text, int x, int row)
  {
    var visible = text[..Math.Clamp(Viewport.Width - x, 0, text.Length)];
    if (visible.Length > 0)
      AddStr(x, row, visible);
    return x + visible.Length;
  }

  private sealed record Line(Schemes Scheme, Part[] Parts);

  private sealed record Part(string Text, VisualRole Role = VisualRole.Normal);
}
