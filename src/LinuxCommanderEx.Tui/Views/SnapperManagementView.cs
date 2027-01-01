using System.Globalization;
using LinuxCommanderEx.Core.Features.SnapperManagement;
using LinuxCommanderEx.Tui.Infrastructure;
using Microsoft.Extensions.Logging;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// View for managing Snapper configurations and their snapshots
/// </summary>
public class SnapperManagementView : ManagementView
{
  private const string KeepSnapshot = "(keep)";
  private static readonly string[] CleanupAlgorithms = [KeepSnapshot, "number", "timeline"];

  private readonly ISnapperManagementService _service;
  private readonly ListTable<SnapperConfig> _configTable;
  private readonly ListTable<SnapperSnapshot> _snapshotTable;

  public SnapperManagementView(ISnapperManagementService service, ILogger<SnapperManagementView> logger)
    : base("Snapper", 2, logger)
  {
    _service = service;

    _configTable = new ListTable<SnapperConfig>("Configurations", c => c.Name, new Dictionary<string, Func<SnapperConfig, object>>
    {
      ["Name"] = c => c.Name,
      ["Subvolume"] = c => c.Subvolume,
    });
    _configTable.Width = Dim.Fill();
    _configTable.Height = 8;
    _configTable.SelectedItemChanged += () => _ = RunAsync("Loading...", load: LoadSnapshotsAsync);
    AddTable(_configTable, () => Task.CompletedTask);

    _snapshotTable = new ListTable<SnapperSnapshot>("Snapshots", s => s.Number.ToString(), new Dictionary<string, Func<SnapperSnapshot, object>>
    {
      ["No."] = s => s.Number,
      ["Type"] = s => s.PreNumber is { } preNumber ? $"{s.Type} of {preNumber}" : s.Type,
      ["Date"] = s => s.IsCurrent ? "(current state)" : s.Date?.ToString("yyyy-MM-dd HH:mm:ss") ?? "",
      ["User"] = s => s.User,
      ["Used"] = s => s.UsedSpace,
      ["Cleanup"] = s => s.Cleanup,
      ["Description"] = s => s.Description.ReplaceLineEndings(" "),
    });
    _snapshotTable.Y = Pos.Bottom(_configTable);
    _snapshotTable.Width = Dim.Fill();
    _snapshotTable.Height = Dim.Fill();
    AddTable(_snapshotTable, CompareAsync);
    ResizablePanes.Connect(Orientation.Vertical, reserved: 0, _configTable, _snapshotTable);

    AddButtons(2, "Snapshot:     ",
      ("_New", CreateSnapshotAsync),
      ("_Compare", CompareAsync),
      ("_Delete", DeleteSnapshotAsync));
    AddButtons(1, "Configuration:",
      ("_Add Config", CreateConfigAsync),
      ("De_lete Config", DeleteConfigAsync));
    AddRefreshButton();
  }

  protected override async Task<string> LoadAsync(CancellationToken cancellationToken)
  {
    var configs = await _service.GetAllConfigsAsync(cancellationToken);
    cancellationToken.ThrowIfCancellationRequested();

    _configTable.SetItems(configs);
    return await LoadSnapshotsAsync(cancellationToken);
  }

  private async Task<string> LoadSnapshotsAsync(CancellationToken cancellationToken)
  {
    // Another configuration may be selected while the snapshots are loaded
    SnapperConfig? config;
    List<SnapperSnapshot> snapshots;
    do
    {
      config = _configTable.SelectedItem;
      snapshots = config is null ? [] : await _service.GetSnapshotsAsync(config.Name, cancellationToken);
      cancellationToken.ThrowIfCancellationRequested();
    } while (config != _configTable.SelectedItem);

    _snapshotTable.SetItems(snapshots);
    return config is null
      ? "There are no Snapper configurations."
      : $"{_configTable.Items.Count} configurations, {snapshots.Count(s => !s.IsCurrent)} snapshots of '{config.Name}'";
  }

  private async Task CreateSnapshotAsync()
  {
    if (_configTable.SelectedItem is not { } config) return;

    using var dialog = new FormDialog($"New Snapshot of {config.Name}", "Create");
    var descriptionField = dialog.AddTextField("Description:");
    var cleanupList = dialog.AddComboBox("Cleanup:", CleanupAlgorithms, KeepSnapshot);
    dialog.AddHint("The cleanup algorithm deletes old snapshots according to\nthe settings of the configuration.");
    if (!dialog.Run(this.App!)) return;

    var description = descriptionField.Text;
    var cleanup = cleanupList.Text == KeepSnapshot ? null : cleanupList.Text;
    await RunAsync("Creating a snapshot...", token => _service.CreateSnapshotAsync(config.Name, description, cleanup, token));
  }

  private async Task CompareAsync()
  {
    if (_configTable.SelectedItem is not { } config || _snapshotTable.SelectedItem is not { } snapshot) return;

    // The most useful comparison: a post snapshot with its pre snapshot, any other with the current state
    var (from, to) = snapshot.PreNumber is { } preNumber
      ? (preNumber, snapshot.Number)
      : (snapshot.Number, SnapperSnapshot.Current);

    TextField? fromField = null, toField = null;
    using var dialog = new FormDialog("Compare Snapshots", "Compare", validate: () =>
      GetNumber(fromField!) is null || GetNumber(toField!) is null ? "Unknown snapshot number."
      : GetNumber(fromField!) == GetNumber(toField!) ? "Select two different snapshots."
      : null);
    fromField = dialog.AddTextField("From number:", from.ToString());
    toField = dialog.AddTextField("To number:", to.ToString());
    dialog.AddHint("0 is the current state.");
    if (!dialog.Run(this.App!)) return;

    (from, to) = (GetNumber(fromField)!.Value, GetNumber(toField)!.Value);
    await ShowTextAsync("Comparing the snapshots...", async token =>
    {
      var differences = await _service.GetDifferencesAsync(config.Name, from, to, token);
      return differences.Count == 0
        ? "There are no differences."
        : $"{differences.Count} files: + created, - deleted, c content, p permissions,\nu user, g group, x attributes, a ACL\n\n"
          + string.Join('\n', differences.Select(d => $"{d.Status} {d.Path}"));
    }, $"Changes from {from} to {to}");
  }

  private int? GetNumber(TextField field) =>
    int.TryParse(field.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
    && _snapshotTable.Items.Any(s => s.Number == number)
      ? number
      : null;

  private async Task DeleteSnapshotAsync()
  {
    if (_configTable.SelectedItem is not { } config || _snapshotTable.SelectedItem is not { } snapshot) return;
    if (snapshot.IsCurrent)
    {
      ShowMessage("Delete", "Number 0 is the current state and not a snapshot.");
      return;
    }

    if (Confirm("Confirm Delete", $"Delete the snapshot {snapshot.Number} of '{config.Name}'?\n\n{snapshot.Description}".TrimEnd()))
    {
      await RunAsync($"Deleting the snapshot {snapshot.Number}...",
        token => _service.DeleteSnapshotAsync(config.Name, snapshot.Number, token));
    }
  }

  private async Task CreateConfigAsync()
  {
    TextField? nameField = null, subvolumeField = null;
    using var dialog = new FormDialog("Add Configuration", "Add", validate: () =>
      nameField!.Text.Trim().Length == 0 ? "The name must not be empty."
      : !subvolumeField!.Text.StartsWith('/') ? "The path must start with a slash."
      : null);
    nameField = dialog.AddTextField("Name:");
    subvolumeField = dialog.AddTextField("Subvolume:", "/");
    dialog.AddHint("The mount point or path of the subvolume, e.g. /home.\nSnapshots are stored below it in the directory .snapshots.");
    if (!dialog.Run(this.App!)) return;

    var name = nameField.Text.Trim();
    var subvolume = subvolumeField.Text;
    await RunAsync($"Creating {name}...", token => _service.CreateConfigAsync(name, subvolume, token));
  }

  private async Task DeleteConfigAsync()
  {
    if (_configTable.SelectedItem is not { } config) return;

    var count = _snapshotTable.Items.Count(s => !s.IsCurrent);
    if (Confirm("Confirm Delete", $"Delete the configuration '{config.Name}' of {config.Subvolume}?\n\nThis also deletes its {count} snapshots!"))
      await RunAsync($"Deleting {config.Name}...", token => _service.DeleteConfigAsync(config.Name, token));
  }
}
