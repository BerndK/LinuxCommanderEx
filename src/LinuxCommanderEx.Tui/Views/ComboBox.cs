using System.Collections.ObjectModel;
using Terminal.Gui.App;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Drop-down list to select one of several texts. Unlike the base class, it has the background of an input field.
/// </summary>
public class ComboBox : DropDownList
{
  /// <param name="items">The texts in the list</param>
  /// <param name="selected">The selected text</param>
  /// <param name="isEditable">Whether other texts can be entered</param>
  public ComboBox(IEnumerable<string> items, string selected, bool isEditable = false)
  {
    ReadOnly = !isEditable;
    Source = new ListWrapper<string>(new ObservableCollection<string>(items));
    Text = selected;
  }

  /// <summary>
  /// Adds a border to the popup lists of all drop-down lists. They are not accessible in the drop-down list itself.
  /// </summary>
  public static void AddBorderToPopups(IApplication app)
  {
    if (app.Popovers is not { } popovers) return;

    popovers.PopoverRegistered += (_, e) =>
    {
      if (e.Value is not Popover<ListView, string?> { ContentView: { } listView } popup) return;

      listView.BorderStyle = LineStyle.Single;
      listView.ViewportSettings |= ViewportSettingsFlags.HasVerticalScrollBar;
      listView.Height = Dim.Auto(DimAutoStyle.Content, 1, Dim.Func(_ => GetMaxItems(app, popup, listView)));
    };
  }

  /// <summary>
  /// The list has to fit above or below the field. Otherwise it would cover the field, and the click that opens
  /// the list would also select an item. The base class does not consider the border.
  /// </summary>
  private static int GetMaxItems(IApplication app, Popover<ListView, string?> popup, ListView listView)
  {
    var field = popup.Anchor?.Invoke() ?? default;
    var available = Math.Max(app.Screen.Height - field.Bottom, field.Top) - listView.Border.Thickness.Vertical;
    return Math.Min(listView.Source?.Count ?? 0, Math.Max(1, available));
  }

  /// <inheritdoc />
  protected override bool OnGettingAttributeForRole(in VisualRole role, ref Attribute currentAttribute)
  {
    if (HasFocus || !Enabled || role is not (VisualRole.Normal or VisualRole.Editable or VisualRole.ReadOnly or VisualRole.Active))
      return base.OnGettingAttributeForRole(role, ref currentAttribute);

    currentAttribute = GetScheme().GetAttributeForRole(VisualRole.Editable);
    return true;
  }
}
