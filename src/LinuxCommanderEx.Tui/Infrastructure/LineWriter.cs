using Terminal.Gui.Drawing;
using Terminal.Gui.Text;
using Terminal.Gui.ViewBase;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace LinuxCommanderEx.Tui.Infrastructure;

/// <summary>
/// Draws one line of a view that consists of texts with different colors. Cuts off what does not fit.
/// </summary>
/// <param name="view">The view that is being drawn</param>
/// <param name="column">First column in the viewport</param>
/// <param name="row">Row in the viewport</param>
/// <param name="width">Number of columns to fill</param>
/// <param name="skip">Number of columns that are scrolled out on the left</param>
public class LineWriter(View view, int column, int row, int width, int skip = 0)
{
  private int _position = -skip;

  public LineWriter Write(string text, Attribute attribute)
  {
    view.SetAttribute(attribute);
    foreach (var grapheme in GraphemeHelper.GetGraphemes(text.MakePrintable()))
    {
      var columns = Math.Max(0, grapheme.GetColumns());
      if (_position >= 0 && _position + columns <= width)
        view.AddStr(column + _position, row, grapheme);
      else
      {
        // Only one half of a wide character is visible
        for (var i = Math.Max(0, _position); i < Math.Min(width, _position + columns); i++)
          view.AddStr(column + i, row, " ");
      }
      _position += columns;
    }

    return this;
  }

  /// <summary>
  /// Fills the rest of the line
  /// </summary>
  public void Fill(Attribute attribute)
  {
    if (_position < width)
      Write(new string(' ', width - _position), attribute);
  }
}
