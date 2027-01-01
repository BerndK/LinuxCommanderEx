using System.Collections.ObjectModel;
using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Tui.Infrastructure;
using LinuxCommanderEx.Tui.Theme;
using Terminal.Gui.Drawing;
using Terminal.Gui.Text;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Shows each system in its color, also if it is selected. A marker shows the selected one.
/// </summary>
public class SystemListSource(IReadOnlyList<ManagedSystem> systems)
  : ListWrapper<string>(new ObservableCollection<string>(systems.Select(s => s.DisplayText))), IListDataSource
{
  private const string SelectedMarker = "► ";
  private const string UnselectedMarker = "  ";

  private readonly int _textWidth = systems.Select(s => s.DisplayText.GetColumns()).DefaultIfEmpty(0).Max();

  /// <summary>Marker, and the text with a space on each side</summary>
  int IListDataSource.MaxItemLength => UnselectedMarker.Length + _textWidth + 2;

  void IListDataSource.Render(ListView listView, bool selected, int item, int col, int row, int width, int viewportX)
  {
    // The list has already set the colors of the theme for this row
    var rowAttribute = listView.GetCurrentAttribute();
    var text = systems[item].DisplayText;
    var padding = new string(' ', Math.Max(0, _textWidth - text.GetColumns()));

    new LineWriter(listView, col, row, width, viewportX)
      .Write(selected ? SelectedMarker : UnselectedMarker, rowAttribute)
      .Write($" {text}{padding} ", HostColors.GetAttribute(systems[item]))
      .Fill(rowAttribute);
    listView.SetAttribute(rowAttribute);
  }
}
