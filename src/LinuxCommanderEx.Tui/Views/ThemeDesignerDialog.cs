using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Core.Themes;
using LinuxCommanderEx.Tui.Infrastructure;
using LinuxCommanderEx.Tui.Theme;
using Terminal.Gui.Drawing;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Attribute = Terminal.Gui.Drawing.Attribute;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Changes the name and all colors of a custom theme. Each change is immediately shown in the whole application.
/// </summary>
public class ThemeDesignerDialog : Dialog
{
  private const int PickerHeight = 4;
  private const int MinColorsWidth = 56; // all columns, borders and the scrollbar

  private readonly ThemeService _themes;
  private readonly ColorTheme _original;
  private readonly string? _oldName;
  private readonly TextField _name;
  private readonly ListTable<ColorItem> _table;
  private readonly ColorPicker _picker;
  private ColorTheme _theme;
  private bool _isUpdating;

  /// <param name="themes">Shows and saves the theme</param>
  /// <param name="theme">The theme to start with</param>
  /// <param name="oldName">The name of an existing theme; null for a new one</param>
  public ThemeDesignerDialog(ThemeService themes, ColorTheme theme, string? oldName)
  {
    _themes = themes;
    _theme = _original = theme;
    _oldName = oldName;
    Title = "Theme Designer";
    Width = Dim.Percent(96);
    Height = Dim.Percent(96);

    var colors = new FrameView {Title = "Colors", BorderStyle = LineStyle.Single, Height = Dim.Fill()};
    // In a small terminal, the list needs the space more than the preview
    colors.Width = Dim.Func(_ => Math.Max(MinColorsWidth, Viewport.Width * 60 / 100));
    _name = new TextField {X = 7, Width = Dim.Fill(), Text = theme.Name};
    _table = new ListTable<ColorItem>("", c => c.Color.ToString(), new Dictionary<string, Func<ColorItem, object>>
    {
      ["Color"] = c => c.Color,
      ["Value"] = c => $" {_theme[c.Color].ToHex()} ",
      ["Used for"] = c => c.Usage,
    })
    {
      Y = 1, Width = Dim.Fill(), Height = Dim.Fill(PickerHeight + 1), BorderStyle = LineStyle.None,
    };
    _table.UseAllRowsForContentCalculation = true; // the widths must not change while scrolling
    _table.ViewportSettings |= ViewportSettingsFlags.HasHorizontalScrollBar; // only shown if needed
    _table.Style.GetOrCreateColumnStyle(1).ColorGetter = args => args.RowIndex >= 0 && args.RowIndex < _table.Items.Count
      ? CreateSwatch(args.RowScheme, _theme[_table.Items[args.RowIndex].Color])
      : null;
    _table.SelectedItemChanged += ShowSelectedColor;
    _picker = new ColorPicker {Y = Pos.AnchorEnd(PickerHeight), Width = Dim.Fill()};
    _picker.ValueChanged += (_, _) => OnColorPicked();
    // Enter continues with changing the selected color
    _table.Accepting += (_, e) =>
    {
      _picker.SetFocus();
      e.Handled = true;
    };
    colors.Add(new Label {Text = "_Name:"}, _name, _table, _picker);

    var preview = new ThemePreview {X = Pos.Right(colors), Width = Dim.Fill(), Height = Dim.Fill()};
    Add(colors, preview);
    ResizablePanes.Connect(Orientation.Horizontal, reserved: 0, colors, preview);

    AddButton("Cancel", () => this.App?.RequestStop(this));
    AddButton("_Undo Color", UndoColor);
    AddButton("_Save", Save);

    _table.SetItems(ColorItem.All);
    ShowSelectedColor();
    Initialized += (_, _) => _table.SetFocus();
    _themes.Preview(_theme);
  }

  /// <summary>
  /// The name of the saved theme; null if the user has canceled
  /// </summary>
  public string? SavedName { get; private set; }

  /// <summary>
  /// Called for Enter in a field, which must not close the dialog
  /// </summary>
  protected override bool OnAccepting(CommandEventArgs args) => true;

  /// <inheritdoc />
  protected override bool OnIsRunningChanging(bool oldIsRunning, bool newIsRunning)
  {
    var isDiscarding = oldIsRunning && !newIsRunning && SavedName is null && !_theme.HasSameColors(_original);
    if (isDiscarding && MessageBox.Query(this.App!, "Theme Designer", "Discard the changed colors?", "Discard", "Continue") != 0)
      return true;

    return base.OnIsRunningChanging(oldIsRunning, newIsRunning);
  }

  /// <summary>
  /// Shows a color as background, also in the selected row
  /// </summary>
  private static Scheme CreateSwatch(Scheme rowScheme, RgbColor color)
  {
    var attribute = new Attribute(ThemeSchemes.ToColor(color.GetReadableTextColor()), ThemeSchemes.ToColor(color));
    return new Scheme(rowScheme) { Normal = attribute, Focus = attribute, Active = attribute };
  }

  private void AddButton(string text, Action action)
  {
    var button = new Button {Text = text};
    button.Accepting += (_, e) =>
    {
      action();
      e.Handled = true;
    };
    AddButton(button);
  }

  private void ShowSelectedColor()
  {
    if (_table.SelectedItem is not { } item) return;

    _isUpdating = true;
    _picker.SelectedColor = ThemeSchemes.ToColor(_theme[item.Color]);
    _isUpdating = false;
  }

  private void OnColorPicked()
  {
    if (!_isUpdating && _table.SelectedItem is { } item)
      SetColor(item.Color, ThemeSchemes.ToRgb(_picker.SelectedColor));
  }

  private void UndoColor()
  {
    if (_table.SelectedItem is not { } item) return;

    SetColor(item.Color, _original[item.Color]);
    ShowSelectedColor();
  }

  private void SetColor(ThemeColor color, RgbColor value)
  {
    _theme = _theme.With(color, value);
    _themes.Preview(_theme);
    this.App?.LayoutAndDraw(true); // also the views behind the dialog
  }

  private void Save()
  {
    var name = _name.Text.Trim();
    var usedNames = _themes.Themes.Select(t => t.Name).Where(n => !string.Equals(n, _oldName, StringComparison.OrdinalIgnoreCase));
    if (ThemeName.GetError(name, usedNames) is { } error)
    {
      MessageBox.ErrorQuery(this.App!, "Validation Error", error, "OK");
      return;
    }

    try
    {
      _themes.SaveCustom(_theme.WithName(name), _oldName);
    }
    catch (Exception ex)
    {
      MessageBox.ErrorQuery(this.App!, "Error", $"Failed to save the theme: {ex.Message}", "OK");
      return;
    }

    SavedName = name;
    this.App?.RequestStop(this);
  }

  private sealed record ColorItem(ThemeColor Color, string Usage)
  {
    public static IReadOnlyList<ColorItem> All { get; } = ColorTheme.AllColors.Select(c => new ColorItem(c, GetUsage(c))).ToList();

    private static string GetUsage(ThemeColor color) => color switch
    {
      ThemeColor.Background => "Views, fields in dialogs",
      ThemeColor.Text => "Text in views and fields",
      ThemeColor.Muted => "Disabled, comments",
      ThemeColor.HotKey => "Hot keys, marked rows",
      ThemeColor.Field => "Fields, unfocused selection",
      ThemeColor.Selection => "Focused row or button",
      ThemeColor.SelectionText => "Text of the focused row",
      ThemeColor.Dialog => "Background of dialogs",
      ThemeColor.DialogText => "Text in dialogs",
      ThemeColor.DialogHotKey => "Hot keys in dialogs",
      ThemeColor.Menu => "Background of menus",
      ThemeColor.MenuText => "Text in menus",
      ThemeColor.MenuHotKey => "Hot keys in menus",
      ThemeColor.Red => "Errors",
      ThemeColor.Green => "Strings in files",
      ThemeColor.Yellow => "Types in files, links",
      ThemeColor.Orange => "Numbers in files",
      ThemeColor.Purple => "Keywords in files",
      ThemeColor.Cyan => "Operators in files",
      _ => "",
    };
  }
}
