using LinuxCommanderEx.Core.Features.BtrfsManagement;
using LinuxCommanderEx.Tui.Infrastructure;
using Microsoft.Extensions.Logging;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// View for managing the subvolumes and snapshots of Btrfs filesystems
/// </summary>
public class BtrfsManagementView : ManagementView
{
  private readonly IBtrfsManagementService _service;
  private readonly ListTable<BtrfsFilesystem> _filesystemTable;
  private readonly ReadOnlyTextView _usageView;
  private readonly TreeTable<BtrfsSubvolume> _subvolumeTable;
  private Dictionary<string, BtrfsSubvolume> _subvolumes = new();
  private ILookup<string, BtrfsSubvolume> _nestedSubvolumes = Array.Empty<BtrfsSubvolume>().ToLookup(s => s.ParentId);

  public BtrfsManagementView(IBtrfsManagementService service, ILogger<BtrfsManagementView> logger)
    : base("Btrfs", 1, logger)
  {
    _service = service;

    _filesystemTable = new ListTable<BtrfsFilesystem>("Filesystems", f => f.Uuid, new Dictionary<string, Func<BtrfsFilesystem, object>>
    {
      ["Label"] = f => f.Label.Length > 0 ? f.Label : "(none)",
      ["Used"] = f => f.Used,
      ["Devices"] = f => string.Join(", ", f.Devices) + (f.Devices.Count < f.TotalDevices ? " (some are missing)" : ""),
      ["Mounted at"] = f => string.Join(", ", f.Mounts.Select(m => m.Target)),
    }).WithMaxWidth("Label", 20).WithMaxWidth("Devices", 40);
    _filesystemTable.Width = Dim.Fill();
    _filesystemTable.Height = 6;
    _filesystemTable.SelectedItemChanged += () => _ = RunAsync("Loading...", load: LoadFilesystemAsync);
    AddTable(_filesystemTable, () => Task.CompletedTask);

    _usageView = new ReadOnlyTextView
    {
      Y = Pos.Bottom(_filesystemTable),
      Width = Dim.Fill(),
      Height = 5,
      Title = "Usage",
      BorderStyle = LineStyle.Single,
    };
    Content.Add(_usageView);

    _subvolumeTable = new TreeTable<BtrfsSubvolume>("Subvolumes and snapshots", s => s.Id,
      s => _nestedSubvolumes[s.Id], s => _nestedSubvolumes.Contains(s.Id),
      new Dictionary<string, Func<BtrfsSubvolume, object>>
      {
        ["Path"] = GetRelativePath,
        ["ID"] = s => s.Id,
        ["Type"] = s => (s.IsSnapshot ? "snapshot" : "subvolume") + (s.IsReadOnly ? ", read-only" : ""),
        ["Created"] = s => s.CreationTime,
        ["Mounted at"] = s => s.MountedPath ?? "(not mounted)",
      });
    _subvolumeTable.WithMaxWidth("Path", 40);
    _subvolumeTable.Y = Pos.Bottom(_usageView);
    _subvolumeTable.Width = Dim.Fill();
    _subvolumeTable.Height = Dim.Fill();
    AddTable(_subvolumeTable, CreateSnapshotAsync);
    ResizablePanes.Connect(Orientation.Vertical, reserved: 0, _filesystemTable, _usageView, _subvolumeTable);

    AddButtons(1, "",
      ("_New", CreateSubvolumeAsync),
      ("Snaps_hot", CreateSnapshotAsync),
      ("_Delete", DeleteAsync),
      ("S_end", SendAsync),
      ("Re_ceive", ReceiveAsync));
    AddRefreshButton();
  }

  protected override async Task<string> LoadAsync(CancellationToken cancellationToken)
  {
    var filesystems = await _service.GetAllFilesystemsAsync(cancellationToken);
    cancellationToken.ThrowIfCancellationRequested();

    _filesystemTable.SetItems(filesystems);
    return await LoadFilesystemAsync(cancellationToken);
  }

  /// <summary>
  /// Loads the details of the selected filesystem
  /// </summary>
  private async Task<string> LoadFilesystemAsync(CancellationToken cancellationToken)
  {
    // Another filesystem may be selected while the details are loaded
    BtrfsFilesystem? filesystem;
    BtrfsDiskUsage? usage;
    List<BtrfsSubvolume> subvolumes;
    do
    {
      filesystem = _filesystemTable.SelectedItem;
      var mountPath = filesystem?.Mounts.FirstOrDefault()?.Target;
      usage = mountPath is null ? null : await _service.GetDiskUsageAsync(mountPath, cancellationToken);
      subvolumes = mountPath is null ? [] : await _service.GetSubvolumesAsync(filesystem!, cancellationToken);
      cancellationToken.ThrowIfCancellationRequested();
    } while (filesystem != _filesystemTable.SelectedItem);

    _usageView.Text = filesystem is null ? string.Empty
      : usage is null ? "The filesystem is not mounted. Mount it to manage its subvolumes."
      : FormatUsage(usage);
    ShowSubvolumes(subvolumes);

    return filesystem is null
      ? "There are no Btrfs filesystems."
      : $"Filesystems: {_filesystemTable.Items.Count}, subvolumes in the selected one: {subvolumes.Count(s => !s.IsSnapshot && !s.IsTopLevel)}, snapshots: {subvolumes.Count(s => s.IsSnapshot)}";
  }

  /// <summary>
  /// Shows each subvolume below the one that contains it. This is not the source of a snapshot.
  /// </summary>
  private void ShowSubvolumes(List<BtrfsSubvolume> subvolumes)
  {
    _subvolumes = subvolumes.ToDictionary(s => s.Id);
    _nestedSubvolumes = subvolumes.ToLookup(s => s.ParentId);
    _subvolumeTable.SetRoots(subvolumes.Where(s => !_subvolumes.ContainsKey(s.ParentId)).ToList());
  }

  private string GetRelativePath(BtrfsSubvolume subvolume)
  {
    if (subvolume.IsTopLevel) return "(top level)";

    return _subvolumes.GetValueOrDefault(subvolume.ParentId) is { Path.Length: > 0 } parent
           && subvolume.Path.StartsWith($"{parent.Path}/", StringComparison.Ordinal)
      ? subvolume.Path[(parent.Path.Length + 1)..]
      : subvolume.Path;
  }

  private static string FormatUsage(BtrfsDiskUsage usage)
  {
    var allocations = usage.Allocations
      .Select(a => $"{a.Type} ({a.Profile}): {a.Used} of {a.Size}")
      .Chunk(2) // per line, to fit into 80 columns
      .Select(line => string.Join(", ", line));
    return $"""
            Used: {usage.Used} of {usage.DeviceSize}, free: about {usage.Free}, not allocated: {usage.Unallocated}
            {string.Join('\n', allocations)}
            """;
  }

  private string? GetMountPath() => _filesystemTable.SelectedItem?.Mounts.FirstOrDefault()?.Target;

  private async Task CreateSubvolumeAsync()
  {
    if (GetMountPath() is not { } mountPath) return;

    TextField? pathField = null;
    using var dialog = new FormDialog("New Subvolume", "Create", validate: () => ValidatePaths(pathField!));
    pathField = dialog.AddTextField("Path:", $"{mountPath.TrimEnd('/')}/");
    dialog.AddHint("The parent directory must exist on a Btrfs filesystem.");
    if (!dialog.Run(this.App!)) return;

    var path = pathField.Text;
    await RunAsync($"Creating {path}...", token => _service.CreateSubvolumeAsync(path, token));
  }

  private async Task CreateSnapshotAsync()
  {
    if (GetSelectedMountedPath() is not { } sourcePath) return;

    TextField? pathField = null;
    using var dialog = new FormDialog("Create Snapshot", "Create", validate: () => ValidatePaths(pathField!));
    dialog.AddHint($"Source: {sourcePath}");
    pathField = dialog.AddTextField("Snapshot:", $"{sourcePath.TrimEnd('/')}{(sourcePath == "/" ? "/snapshot" : "")}-{DateTime.Now:yyyyMMdd-HHmmss}");
    var readOnlyCheckBox = dialog.AddCheckBox("_Read-only (required for sending it)", true);
    dialog.AddHint("The snapshot must be on the same filesystem as the source.\nNested subvolumes are not included.");
    if (!dialog.Run(this.App!)) return;

    var path = pathField.Text;
    var isReadOnly = readOnlyCheckBox.Value == CheckState.Checked;
    await RunAsync($"Creating {path}...", token => _service.CreateSnapshotAsync(sourcePath, path, isReadOnly, token));
  }

  private async Task DeleteAsync()
  {
    if (_subvolumeTable.SelectedItem?.Item is not { } subvolume) return;
    if (subvolume.IsTopLevel)
    {
      ShowMessage("Delete", "The top level of a filesystem cannot be deleted.");
      return;
    }

    if (GetSelectedMountedPath() is { } path
        && Confirm("Confirm Delete", $"Delete the {(subvolume.IsSnapshot ? "snapshot" : "subvolume")} {path}\nwith all its files?"))
    {
      await RunAsync($"Deleting {path}...", token => _service.DeleteSubvolumeAsync(subvolume, token));
    }
  }

  private async Task SendAsync()
  {
    if (GetSelectedMountedPath() is not { } path) return;
    if (_subvolumeTable.SelectedItem?.Item is not { IsReadOnly: true })
    {
      ShowMessage("Send", "Only read-only snapshots can be sent.\nCreate a read-only snapshot first.");
      return;
    }

    TextField? destinationField = null;
    using var dialog = new FormDialog("Send Snapshot", "Send", validate: () => ValidatePaths(destinationField!));
    dialog.AddHint($"Source: {path}");
    destinationField = dialog.AddTextField("Destination:", "/");
    dialog.AddHint("An existing directory on another Btrfs filesystem of this system.\nThis copies the whole snapshot and can take a long time.");
    if (!dialog.Run(this.App!)) return;

    var destination = destinationField.Text;
    await RunAsync($"Sending {path} to {destination}...", token => _service.SendSnapshotAsync(path, destination, token));
  }

  private async Task ReceiveAsync()
  {
    if (GetMountPath() is not { } mountPath) return;

    TextField? sourceField = null, destinationField = null;
    using var dialog = new FormDialog("Receive Snapshot", "Receive", validate: () => ValidatePaths(sourceField!, destinationField!));
    sourceField = dialog.AddTextField("Source file:", "/");
    destinationField = dialog.AddTextField("Destination:", mountPath);
    dialog.AddHint("The source is a file that was written by 'btrfs send -f'.\nThe destination is an existing directory on a Btrfs filesystem.");
    if (!dialog.Run(this.App!)) return;

    var source = sourceField.Text;
    var destination = destinationField.Text;
    await RunAsync($"Receiving {source}...", token => _service.ReceiveSnapshotAsync(source, destination, token));
  }

  private string? GetSelectedMountedPath()
  {
    var subvolume = _subvolumeTable.SelectedItem?.Item;
    if (subvolume is { MountedPath: null })
      ShowMessage("Not mounted", "The subvolume is not part of the directory tree.\nMount it or the top level of the filesystem first.");
    return subvolume?.MountedPath;
  }

  private static string? ValidatePaths(params TextField[] fields) =>
    fields.All(f => f.Text.StartsWith('/')) ? null : "Paths must start with a slash.";
}
