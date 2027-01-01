using System.Globalization;
using System.Text;
using LinuxCommanderEx.Core.Features.DiskManagement;
using LinuxCommanderEx.Tui.Infrastructure;
using Microsoft.Extensions.Logging;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// View that shows the disks and the partitions, volumes and filesystems on them
/// </summary>
public class DiskManagementView : ManagementView
{
  private readonly IDiskManagementService _service;
  private readonly TreeTable<DiskDevice> _deviceTable;
  private readonly ReadOnlyTextView _detailsView;

  public DiskManagementView(IDiskManagementService service, ILogger<DiskManagementView> logger)
    : base("Disks", 1, logger)
  {
    _service = service;

    _deviceTable = new TreeTable<DiskDevice>("Devices", d => d.Name, d => d.Children, d => d.Children.Count > 0,
      new Dictionary<string, Func<DiskDevice, object>>
      {
        ["Name"] = d => d.Name,
        ["Size"] = d => new ByteSize(d.Size),
        ["Type"] = d => d.Type,
        ["Filesystem"] = d => d.FsType,
        ["Used"] = d => d.Usage is { } usage ? $"{usage.UsedPercent}%" : "",
        ["Label"] = d => d.Label,
        ["Mounted at"] = d => string.Join(", ", d.MountPoints),
      });
    _deviceTable.WithMaxWidth("Name", 34).WithMaxWidth("Filesystem", 12).WithMaxWidth("Label", 16);
    _deviceTable.Width = Dim.Fill();
    _deviceTable.Height = Dim.Percent(60);
    _deviceTable.SelectedItemChanged += ShowDetails;
    AddTable(_deviceTable, () => Run(_deviceTable.ToggleSelected));

    _detailsView = new ReadOnlyTextView
    {
      Y = Pos.Bottom(_deviceTable),
      Width = Dim.Fill(),
      Height = Dim.Fill(),
      Title = "Details",
      BorderStyle = LineStyle.Single,
    };
    Content.Add(_detailsView);
    ResizablePanes.Connect(Orientation.Vertical, reserved: 0, _deviceTable, _detailsView);

    AddButtons(1, "",
      ("_Expand all", () => Run(_deviceTable.ExpandAll)),
      ("_Collapse all", () => Run(_deviceTable.CollapseAll)));
    AddRefreshButton();
  }

  protected override async Task<string> LoadAsync(CancellationToken cancellationToken)
  {
    var devices = await _service.GetDevicesAsync(cancellationToken);
    cancellationToken.ThrowIfCancellationRequested();

    _deviceTable.SetRoots(devices);
    ShowDetails();

    var disks = devices.Where(d => d.Type == "disk").ToList();
    var mounted = GetAll(devices).Where(d => d.IsMounted).DistinctBy(d => d.Name).Count();
    return $"Disks: {disks.Count}, total size: {new ByteSize(disks.Sum(d => d.Size))}, mounted filesystems: {mounted}";
  }

  private static IEnumerable<DiskDevice> GetAll(IEnumerable<DiskDevice> devices) =>
    devices.SelectMany(d => GetAll(d.Children).Prepend(d));

  private void ShowDetails() =>
    _detailsView.Text = _deviceTable.SelectedItem is { } row ? FormatDetails(row.Item) : string.Empty;

  private static string FormatDetails(DiskDevice device)
  {
    var text = new StringBuilder();
    Add("Device", device.Path);
    Add("Type", string.Join(", ", new[]
    {
      device.Type, device.IsReadOnly ? "read-only" : "", device.IsRemovable ? "removable" : ""
    }.Where(t => t.Length > 0)));
    Add("Size", $"{new ByteSize(device.Size)} ({device.Size.ToString("N0", CultureInfo.InvariantCulture)} bytes)");
    Add("Model", device.Model);
    Add("Serial", device.Serial);
    Add("Connection", device.Transport);
    Add("Partition", device.PartitionType);
    Add("Part. label", device.PartitionLabel);
    Add("Part. UUID", device.PartitionUuid);
    Add("Filesystem", device.FsType);
    Add("Label", device.Label);
    Add("UUID", device.Uuid);
    if (device.Usage is { } usage)
      Add("Usage", $"{new ByteSize(usage.Used)} of {new ByteSize(usage.Size)} used ({usage.UsedPercent}%), {new ByteSize(usage.Available)} free");
    Add("Mounted at", string.Join($"\n{new string(' ', 13)}", device.MountPoints));

    if (device.Attributes.Count > 0)
    {
      text.AppendLine().AppendLine("Attributes (blkid):");
      foreach (var (name, value) in device.Attributes)
        text.AppendLine($"  {name}={value}");
    }

    return text.ToString().ReplaceLineEndings("\n").TrimEnd();

    void Add(string name, string value)
    {
      if (value.Length > 0)
        text.AppendLine($"{name + ":",-13}{value}");
    }
  }

  private static Task Run(Action action)
  {
    action();
    return Task.CompletedTask;
  }
}
