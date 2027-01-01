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
  private readonly ListTable<SnapperSetting> _settingTable;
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
    _configTable.Width = Dim.Percent(25);
    _configTable.Height = Dim.Fill();
    _configTable.SelectedItemChanged += () => _ = RunAsync("Loading...", load: LoadConfigAsync);

    _settingTable = new ListTable<SnapperSetting>("Settings", s => s.Info.Name, new Dictionary<string, Func<SnapperSetting, object>>
    {
      ["Setting"] = s => s.Info.Name,
      ["Value"] = s => s.Value,
      ["Description"] = s => s.Info.Description,
    }).WithMaxWidth("Value", 20);
    _settingTable.X = Pos.Right(_configTable);
    _settingTable.Width = Dim.Fill();
    _settingTable.Height = Dim.Fill();

    var configPanel = new View {Width = Dim.Fill(), Height = Dim.Percent(50), CanFocus = true, TabStop = TabBehavior.TabStop};
    Content.Add(configPanel);
    AddTable(_configTable, () =>
    {
      _settingTable.SetFocus();
      return Task.CompletedTask;
    }, configPanel);
    AddTable(_settingTable, EditSettingAsync, configPanel);
    ResizablePanes.Connect(Orientation.Horizontal, reserved: 0, _configTable, _settingTable);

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
    _snapshotTable.Y = Pos.Bottom(configPanel);
    _snapshotTable.Width = Dim.Fill();
    _snapshotTable.Height = Dim.Fill();
    AddTable(_snapshotTable, CompareAsync);
    ResizablePanes.Connect(Orientation.Vertical, reserved: 0, configPanel, _snapshotTable);

    AddButtons(2, "Snapshot:     ",
      ("_New", CreateSnapshotAsync),
      ("_Compare", CompareAsync),
      ("_Delete", DeleteSnapshotAsync));
    AddButtons(1, "Configuration:",
      ("_Add Config", CreateConfigAsync),
      ("De_lete Config", DeleteConfigAsync),
      ("_Edit Setting", EditSettingAsync));
    AddRefreshButton();
  }

  protected override async Task<string> LoadAsync(CancellationToken cancellationToken)
  {
    var configs = await _service.GetAllConfigsAsync(cancellationToken);
    cancellationToken.ThrowIfCancellationRequested();

    _configTable.SetItems(configs);
    return await LoadConfigAsync(cancellationToken);
  }

  /// <summary>
  /// Loads the settings and snapshots of the selected configuration
  /// </summary>
  private async Task<string> LoadConfigAsync(CancellationToken cancellationToken)
  {
    // Another configuration may be selected while the data is loaded
    SnapperConfig? config;
    List<SnapperSetting> settings;
    List<SnapperSnapshot> snapshots;
    do
    {
      config = _configTable.SelectedItem;
      settings = config is null ? [] : await _service.GetSettingsAsync(config.Name, cancellationToken);
      snapshots = config is null ? [] : await _service.GetSnapshotsAsync(config.Name, cancellationToken);
      cancellationToken.ThrowIfCancellationRequested();
    } while (config != _configTable.SelectedItem);

    _settingTable.SetItems(settings);
    _snapshotTable.SetItems(snapshots);
    return config is null
      ? "There are no Snapper configurations."
      : $"{_configTable.Items.Count} configurations, {snapshots.Count(s => !s.IsCurrent)} snapshots of '{config.Name}'";
  }

  private async Task EditSettingAsync()
  {
    if (_configTable.SelectedItem is not { } config || _settingTable.SelectedItem is not { } setting) return;

    var info = setting.Info;
    if (info.Type == SnapperSettingType.Fixed)
    {
      ShowMessage("Edit Setting", $"{info.Name} cannot be changed.");
      return;
    }

    View? field = null;
    using var dialog = new FormDialog($"Edit {info.Name} of {config.Name}", "Save", validate: () => SnapperSettings.Validate(info, GetValue()));
    field = info.Type == SnapperSettingType.YesNo
      ? dialog.AddComboBox("Value:", ["yes", "no"], setting.Value)
      : dialog.AddTextField("Value:", setting.Value);
    if (info.Description.Length > 0)
      dialog.AddHint(info.Type == SnapperSettingType.Limit
        ? $"{info.Description}: a number, or a range like 2-10.\nA range needs SPACE_LIMIT or FREE_LIMIT and a quota group."
        : $"{info.Description}.");
    if (!dialog.Run(this.App!)) return;

    var value = GetValue();
    if (value != setting.Value)
      await RunAsync($"Saving {info.Name}...", token => _service.SetSettingAsync(config.Name, info.Name, value, token));

    string GetValue() => field!.Text.Trim();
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

    // The current state first, then the newest snapshots
    var items = _snapshotTable.Items.OrderByDescending(s => s.IsCurrent).ThenByDescending(s => s.Number).ToList();
    ComboBox? fromField = null, toField = null;
    using var dialog = new FormDialog("Compare Snapshots", "Compare", validate: () =>
      GetNumber(fromField!) is null || GetNumber(toField!) is null ? "Unknown snapshot number."
      : GetNumber(fromField!) == GetNumber(toField!) ? "Select two different snapshots."
      : null);
    fromField = AddSnapshotList("From:", from);
    toField = AddSnapshotList("To:", to);
    dialog.AddHint("Select a snapshot or enter its number. 0 is the current state.");
    dialog.Initialized += (_, _) => fromField.SelectAll(); // typing a number replaces the snapshot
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

    ComboBox AddSnapshotList(string label, int number) =>
      dialog.AddComboBox(label, items.Select(FormatSnapshot),
        items.FirstOrDefault(s => s.Number == number) is { } selected ? FormatSnapshot(selected) : number.ToString(CultureInfo.InvariantCulture),
        isEditable: true, width: Dim.Fill(2));
  }

  /// <summary>
  /// Returns the text for a list. It starts with the number, see <see cref="GetNumber"/>.
  /// </summary>
  private static string FormatSnapshot(SnapperSnapshot snapshot) => snapshot.IsCurrent
    ? $"{snapshot.Number,-4} (current state)"
    : $"{snapshot.Number,-4} {snapshot.Date:yyyy-MM-dd HH:mm:ss}  {snapshot.Type,-6}  {snapshot.Description.ReplaceLineEndings(" ")}".TrimEnd();

  /// <summary>
  /// Returns the number of an entered or selected snapshot, or null if there is no such snapshot
  /// </summary>
  private int? GetNumber(ComboBox field) =>
    int.TryParse(field.Text.Trim().Split(' ')[0], NumberStyles.None, CultureInfo.InvariantCulture, out var number)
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
