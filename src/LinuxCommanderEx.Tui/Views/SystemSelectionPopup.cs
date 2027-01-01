using System.Drawing;
using LinuxCommanderEx.Core.Infrastructure;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Popup list to select another system. Enter or a click selects, Escape or a click elsewhere closes it.
/// </summary>
public class SystemSelectionPopup : Popover<ListView, int?>
{
  private readonly ListView _listView = new() {BorderStyle = LineStyle.Single};
  private int _count;

  public SystemSelectionPopup()
  {
    ContentView = _listView;
    _listView.ViewportSettings |= ViewportSettingsFlags.HasVerticalScrollBar;

    // Enter or double-click
    _listView.Accepting += (_, e) =>
    {
      e.Handled = true;
      Select(GetClickedIndex(e) ?? _listView.SelectedItem);
    };
    _listView.Activating += (_, e) =>
    {
      if (GetClickedIndex(e) is not { } index) return;
      e.Handled = true;
      Select(index);
    };
  }

  /// <summary>
  /// Raised with the index of the selected system, after the popup was closed
  /// </summary>
  public event Action<int>? SystemSelected;

  /// <param name="app">The running application</param>
  /// <param name="systems">The systems to choose from</param>
  /// <param name="current">The system to select first, if it is in the list</param>
  /// <param name="position">Preferred position on the screen. It is moved if there is not enough space.</param>
  public void Show(IApplication app, IReadOnlyList<ManagedSystem> systems, ManagedSystem? current, Point position)
  {
    IListDataSource source = new SystemListSource(systems);
    _count = systems.Count;
    _listView.Source = source;
    _listView.SelectedItem = Math.Max(0, systems.ToList().FindIndex(s => s == current));

    // Do not cover the line with the current system
    var maxHeight = Math.Max(3, app.Screen.Height - position.Y);
    var height = Math.Min(_count + 2, maxHeight);
    var scrollBarWidth = _count + 2 > maxHeight ? 1 : 0;
    _listView.Height = height;
    _listView.Width = Math.Min(source.MaxItemLength + 2 + scrollBarWidth, app.Screen.Width);

    app.Popovers?.Register(this);
    MakeVisible(position);
    _listView.SetFocus();
    _listView.EnsureSelectedItemVisible();
  }

  private int? GetClickedIndex(CommandEventArgs e) =>
    e.Context?.Binding is MouseBinding {MouseEvent.Position: { } position} ? position.Y + _listView.Viewport.Y : null;

  private void Select(int? index)
  {
    // The second of two fast clicks arrives after the popup was closed
    if (!Visible || index is not { } value || value < 0 || value >= _count) return;

    Visible = false;
    SystemSelected?.Invoke(value);
  }
}
