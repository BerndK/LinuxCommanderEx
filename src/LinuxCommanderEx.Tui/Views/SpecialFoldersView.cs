using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// View for displaying <see cref="Environment.SpecialFolder"/> values and their resolved paths.
/// </summary>
public sealed class SpecialFoldersView : BaseView
{
  public SpecialFoldersView()
  {
    Title = "Special Folders";

    var header = new Label {Text = "This function is always executed locally (not remote).", Width = Dim.Fill()};
    var table = new ListTable<FolderRow>("Folders", f => f.Name, new Dictionary<string, Func<FolderRow, object>>
    {
      ["SpecialFolder"] = f => f.Name,
      ["Path"] = f => f.Path,
    });
    table.Y = Pos.Bottom(header);
    table.Width = Dim.Fill();
    table.Height = Dim.Fill();
    table.ViewportSettings |= ViewportSettingsFlags.HasHorizontalScrollBar;

    Add(header, table);

    // The widths of the columns depend on the visible rows, so the size of the table must be known
    Initialized += (_, _) => table.SetItems(GetSpecialFolders().ToList());
  }

  private static IEnumerable<FolderRow> GetSpecialFolders() =>
    Enum.GetNames<Environment.SpecialFolder>()
      .Order(StringComparer.OrdinalIgnoreCase)
      .Select(name => new FolderRow(name, SafeGetFolderPath(Enum.Parse<Environment.SpecialFolder>(name))));

  private static string SafeGetFolderPath(Environment.SpecialFolder folder)
  {
    try
    {
      var path = Environment.GetFolderPath(folder);
      return string.IsNullOrWhiteSpace(path) ? "(not available)" : path;
    }
    catch (ArgumentException)
    {
      return "(not available)";
    }
    catch (PlatformNotSupportedException)
    {
      return "(not supported)";
    }
  }

  private sealed record FolderRow(string Name, string Path);
}
