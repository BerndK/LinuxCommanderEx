using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;

namespace LinuxCommanderEx.Core.Features.DiskManagement;

/// <summary>
/// Implementation of the disk service, based on lsblk and blkid of util-linux
/// </summary>
public partial class DiskManagementService : IDiskManagementService
{
  private const string Columns =
    "NAME,PATH,TYPE,SIZE,RO,RM,MODEL,SERIAL,TRAN,FSTYPE,LABEL,UUID,PARTLABEL,PARTUUID,FSSIZE,FSUSED,FSAVAIL";

  // lsblk before 2.37 rejects all columns if it does not know one of them
  private const string DevicesScript =
    $"""
     o=$($s lsblk --json --bytes --output {Columns},PARTTYPENAME,MOUNTPOINTS 2> /dev/null) && printf '%s\n' "$o" ||
       $s lsblk --json --bytes --output {Columns},MOUNTPOINT
     """;

  // blkid fails if it does not find anything
  private const string AttributesScript = "$s blkid -o export 2> /dev/null || true";

  private static readonly ScriptOptions DevicesOptions = ScriptOptions.RootOptional with { RequiredTool = "lsblk" };

  private readonly ICommandExecutor _executor;
  private readonly ILogger<DiskManagementService> _logger;

  public DiskManagementService(ICommandExecutor executor, ILogger<DiskManagementService> logger)
  {
    _executor = executor;
    _logger = logger;
  }

  public async Task<IReadOnlyList<DiskDevice>> GetDevicesAsync(CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Retrieving disks");

    var devices = await _executor.ExecuteOrThrowAsync(DevicesScript, "Failed to list the disks", DevicesOptions, cancellationToken);
    var attributes = await _executor.ExecuteOrThrowAsync(AttributesScript, "Failed to read the attributes of the disks",
      ScriptOptions.RootOptional, cancellationToken);
    return ParseDevices(devices, ParseAttributes(attributes));
  }

  private static IReadOnlyList<DiskDevice> ParseDevices(string json, Dictionary<string, Dictionary<string, string>> attributes)
  {
    // Without any devices, lsblk may return nothing at all
    if (string.IsNullOrWhiteSpace(json)) return [];

    using var document = JsonDocument.Parse(json);
    return ParseList(document.RootElement, "blockdevices", attributes);
  }

  private static List<DiskDevice> ParseList(JsonElement parent, string name, Dictionary<string, Dictionary<string, string>> attributes) =>
    parent.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
      ? list.EnumerateArray().Select(d => ParseDevice(d, attributes)).ToList()
      : [];

  private static DiskDevice ParseDevice(JsonElement device, Dictionary<string, Dictionary<string, string>> allAttributes)
  {
    var path = GetText(device, "path");
    var attributes = allAttributes.GetValueOrDefault(path) ?? [];
    return new DiskDevice
    {
      Name = GetText(device, "name"),
      Path = path,
      Type = GetText(device, "type"),
      Size = GetNumber(device, "size") ?? 0,
      IsReadOnly = GetFlag(device, "ro"),
      IsRemovable = GetFlag(device, "rm"),
      Model = GetText(device, "model"),
      Serial = GetText(device, "serial"),
      Transport = GetText(device, "tran"),
      FsType = GetTextOrAttribute("fstype", "TYPE"),
      Label = GetTextOrAttribute("label", "LABEL"),
      Uuid = GetTextOrAttribute("uuid", "UUID"),
      PartitionType = GetText(device, "parttypename"),
      PartitionLabel = GetTextOrAttribute("partlabel", "PARTLABEL"),
      PartitionUuid = GetTextOrAttribute("partuuid", "PARTUUID"),
      MountPoints = GetMountPoints(device),
      Usage = GetNumber(device, "fssize") is { } size && GetNumber(device, "fsused") is { } used
        ? new DiskUsage(size, used, GetNumber(device, "fsavail") ?? 0)
        : null,
      Children = ParseList(device, "children", allAttributes),
      Attributes = attributes
    };

    // lsblk gets these values from udev, which does not run everywhere
    string GetTextOrAttribute(string property, string attribute) =>
      GetText(device, property) is { Length: > 0 } text ? text : attributes.GetValueOrDefault(attribute, string.Empty);
  }

  private static List<string> GetMountPoints(JsonElement device) =>
    device.TryGetProperty("mountpoints", out var list) && list.ValueKind == JsonValueKind.Array
      ? list.EnumerateArray().Select(m => m.GetString()).OfType<string>().ToList()
      : GetText(device, "mountpoint") is { Length: > 0 } single ? [single] : [];

  // Depending on the version, numbers and flags are returned as texts
  private static string GetText(JsonElement device, string name) =>
    device.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null ? value.ToString().Trim() : string.Empty;

  private static long? GetNumber(JsonElement device, string name) =>
    long.TryParse(GetText(device, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;

  private static bool GetFlag(JsonElement device, string name) =>
    GetText(device, name) is var text && (text == "1" || text.Equals("true", StringComparison.OrdinalIgnoreCase));

  /// <summary>
  /// Parses blocks of lines like TYPE=ext4 that start with DEVNAME=/dev/sda1
  /// </summary>
  private static Dictionary<string, Dictionary<string, string>> ParseAttributes(string output)
  {
    var devices = new Dictionary<string, Dictionary<string, string>>();
    Dictionary<string, string>? current = null;
    foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
      if (line.Split('=', 2) is not [var name, var escaped]) continue;

      var value = EscapeRegex().Replace(escaped, "$1");
      if (name == "DEVNAME")
        devices[value] = current = new Dictionary<string, string>();
      else if (current is not null)
        current[name] = value;
    }

    return devices;
  }

  [GeneratedRegex(@"\\(.)")]
  private static partial Regex EscapeRegex();
}
