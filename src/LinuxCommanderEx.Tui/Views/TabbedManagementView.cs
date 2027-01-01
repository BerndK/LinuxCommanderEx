using Microsoft.Extensions.Logging;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Base class for management views with several tabs. Each tab has its own row of buttons.
/// </summary>
public abstract class TabbedManagementView : ManagementView
{
  private readonly Tabs _tabs;
  private readonly Dictionary<View, IReadOnlyList<View>> _buttons = new();
  private bool _isShowingTabs = true;

  protected TabbedManagementView(string title, ILogger logger) : base(title, 1, logger)
  {
    _tabs = new Tabs {Width = Dim.Fill(), Height = Dim.Fill()};
    _tabs.ValueChanged += (_, _) =>
    {
      ShowButtons();
      FocusTable();
    };
    Content.Add(_tabs);
    Initialized += (_, _) =>
    {
      _tabs.Value = _buttons.Keys.FirstOrDefault(); // otherwise the last one is selected
      FocusTable();
    };
  }

  /// <summary>
  /// Adds a tab. The first view that is added to it should be its main table.
  /// </summary>
  /// <param name="title">Title; an underscore marks the hot key</param>
  /// <param name="actions">Text and action of the buttons</param>
  /// <returns>The container for the content</returns>
  protected View AddTab(string title, params (string Text, Func<Task> Action)[] actions)
  {
    var tab = new View {Title = title, Width = Dim.Fill(), Height = Dim.Fill(), CanFocus = true, TabStop = TabBehavior.TabStop};
    _buttons[tab] = AddButtons(1, "", actions);
    _tabs.Add(tab);
    ShowButtons();
    return tab;
  }

  /// <summary>
  /// Shows or hides all tabs with their buttons, e.g. if there is nothing to manage
  /// </summary>
  protected void ShowTabs(bool isVisible)
  {
    if (_isShowingTabs == isVisible) return;

    _isShowingTabs = isVisible;
    _tabs.Visible = isVisible;
    ShowButtons();
    if (isVisible)
    {
      _tabs.SetFocus();
      FocusTable();
    }
  }

  private void ShowButtons()
  {
    var selected = _tabs.Value ?? _buttons.Keys.FirstOrDefault();
    foreach (var (tab, buttons) in _buttons)
    foreach (var button in buttons)
      button.Visible = _isShowingTabs && tab == selected;
  }

  /// <summary>
  /// Moves the focus from the tab header to the table, so that the keys work there.
  /// This has to wait until the current event is finished.
  /// </summary>
  private void FocusTable() => this.App?.AddTimeout(TimeSpan.Zero, () =>
  {
    if (_tabs is { HasFocus: true, Value: { Focused: not TableView } tab })
      tab.SubViews.FirstOrDefault(v => v is TableView)?.SetFocus();
    return false; // do not repeat
  });
}
