using LinuxCommanderEx.Core.Themes;
using LinuxCommanderEx.Tui.Infrastructure;
using LinuxCommanderEx.Tui.Theme;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Shows all themes. The selected one is previewed in the whole application, but only kept when the user confirms it.
/// </summary>
public class ThemesView : BaseView
{
  private const string All = "All";
  private const string Dark = "Dark";
  private const string Light = "Light";
  private const string Mine = "My themes";

  private readonly ThemeService _themes;
  private readonly TextField _search;
  private readonly ComboBox _filter;
  private readonly CheckBox _showExtended;
  private readonly ListTable<ThemeEntry> _table;

  public ThemesView(ThemeService themes)
  {
    _themes = themes;
    Title = "Themes";

    _search = new TextField {X = 10, Y = 0, Width = 16};
    _search.ValueChanged += (_, _) => ShowThemes();
    _filter = new ComboBox([All, Dark, Light, Mine], All) {X = 34, Y = 0, Width = 12};
    _filter.ValueChanged += (_, _) => ShowThemes();
    // Otherwise the current theme would not be in the list
    var isExtendedUsed = _themes.Find(_themes.SavedTheme) is { Origin: ThemeOrigin.Extended };
    _showExtended = new CheckBox
    {
      X = 48, Y = 0, Text = "See e_xtended themes", Value = isExtendedUsed ? CheckState.Checked : CheckState.UnChecked,
    };
    _showExtended.ValueChanged += (_, _) => ShowThemes();
    Add(new Label {X = 1, Y = 0, Text = "_Search:"}, _search, new Label {X = 28, Y = 0, Text = "Sh_ow:"}, _filter, _showExtended);

    _table = new ListTable<ThemeEntry>("Themes", t => t.Name, new Dictionary<string, Func<ThemeEntry, object>>
    {
      ["Name"] = t => t.Name,
      ["Type"] = GetTypeText,
      ["Origin"] = GetOriginText,
    })
    {
      Y = 1, Width = Dim.Percent(55), Height = Dim.Fill(1),
    };
    _table.SelectedItemChanged += PreviewSelected;
    // Enter or double-click
    _table.Accepting += (_, e) =>
    {
      UseSelected();
      e.Handled = true;
    };
    var preview = new ThemePreview {X = Pos.Right(_table), Y = 1, Width = Dim.Fill(), Height = Dim.Fill(1)};
    Add(_table, preview);
    ResizablePanes.Connect(Orientation.Horizontal, reserved: 0, _table, preview);

    var x = Pos.Absolute(1);
    foreach (var (text, action) in new (string, Action)[]
             {
               ("_Use", UseSelected), ("_Random", SelectRandom), ("_Copy & Edit", CopySelected),
               ("_Edit", EditSelected), ("_Delete", DeleteSelected),
             })
    {
      var button = new Button {X = x, Y = Pos.AnchorEnd(1), Text = text};
      button.Accepting += (_, e) =>
      {
        action();
        e.Handled = true;
      };
      Add(button);
      x = Pos.Right(button) + 1;
    }

    ShowThemes(_themes.SavedTheme);
    Initialized += (_, _) =>
    {
      _table.SetFocus();
      _table.EnsureCursorIsVisible();
      // Wait until the view is shown, because the message is modal
      if (_themes.LoadErrors.Count > 0)
        this.App!.AddTimeout(TimeSpan.Zero, () =>
        {
          ShowError("Some of your themes could not be loaded:\n" + string.Join("\n", _themes.LoadErrors));
          return false;
        });
    };
  }

  private static string GetTypeText(ThemeEntry theme) =>
    theme.Colors is { } colors ? colors.IsDark ? Dark : Light : "";

  private static string GetOriginText(ThemeEntry theme) => theme.Origin switch
  {
    ThemeOrigin.Custom => "Mine",
    ThemeOrigin.App => "App",
    ThemeOrigin.Extended => "Extended",
    _ => "Terminal.Gui",
  };

  private void ShowThemes() => ShowThemes(null);

  /// <param name="nameToSelect">The theme to select; null keeps the selected one</param>
  private void ShowThemes(string? nameToSelect)
  {
    var words = _search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    var items = _themes.Themes
      .Where(t => t.Origin != ThemeOrigin.Extended || _showExtended.Value == CheckState.Checked)
      .Where(t => _filter.Text switch
      {
        All => true,
        Mine => t.Origin == ThemeOrigin.Custom,
        var type => GetTypeText(t) == type,
      })
      .Where(t => words.All(w => t.Name.Contains(w, StringComparison.OrdinalIgnoreCase)))
      .ToList();

    var previous = _table.SelectedItem?.Name;
    _table.SetItems(items, nameToSelect);
    // The selection must always be the theme that is shown
    if (previous != null && _table.SelectedItem?.Name != previous)
      PreviewSelected();
  }

  private void PreviewSelected()
  {
    if (_table.SelectedItem is not { } theme) return;

    _themes.Preview(theme);
    this.App?.LayoutAndDraw(true);
  }

  private void UseSelected()
  {
    if (_table.SelectedItem is not { } theme) return;

    if (TryChange(() => _themes.Use(theme)))
      MessageBox.Query(this.App!, "Theme", $"The theme '{theme.Name}' is used from now on.", "OK");
  }

  private void SelectRandom()
  {
    if (_table.Items.Count == 0) return;

    _table.SetItems(_table.Items, _table.Items[Random.Shared.Next(_table.Items.Count)].Name);
    PreviewSelected();
  }

  private void CopySelected()
  {
    if (_table.SelectedItem is not { } theme) return;

    var name = ThemeName.GetCopyName(theme.Name, _themes.Themes.Select(t => t.Name).ToList());
    Design(ThemeService.GetColors(theme).WithName(name), null);
  }

  private void EditSelected()
  {
    if (_table.SelectedItem is not { } theme) return;

    if (theme is { Origin: ThemeOrigin.Custom, Colors: { } colors })
      Design(colors, theme.Name);
    else
      CopySelected(); // the other themes cannot be changed
  }

  /// <param name="theme">The theme to start with</param>
  /// <param name="oldName">The name of an existing theme; null for a new one</param>
  private void Design(ColorTheme theme, string? oldName)
  {
    using var dialog = new ThemeDesignerDialog(_themes, theme, oldName);
    this.App!.Run(dialog);

    if (dialog.SavedName is { } name)
    {
      // The new theme may not match the filter
      _search.Text = "";
      _filter.Text = All;
      ShowThemes(name);
    }

    PreviewSelected();
  }

  private void DeleteSelected()
  {
    if (_table.SelectedItem is not { } theme) return;

    if (theme.Origin != ThemeOrigin.Custom)
    {
      ShowError("Only your own themes can be deleted.");
      return;
    }

    if (MessageBox.Query(this.App!, "Confirm Delete", $"Delete the theme '{theme.Name}'?", "Yes", "No") != 0) return;

    if (TryChange(() => _themes.DeleteCustom(theme)))
      ShowThemes();
  }

  private bool TryChange(Action change)
  {
    try
    {
      change();
      return true;
    }
    catch (Exception ex)
    {
      ShowError($"Failed to save the change: {ex.Message}");
      return false;
    }
  }

  private void ShowError(string message) => MessageBox.ErrorQuery(this.App!, "Error", message, "OK");

  protected override void Dispose(bool disposing)
  {
    if (disposing)
      _themes.DiscardPreview();

    base.Dispose(disposing);
  }
}
