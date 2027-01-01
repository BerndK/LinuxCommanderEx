using System.Globalization;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;
using static LinuxCommanderEx.Core.Infrastructure.ShellHelper;

namespace LinuxCommanderEx.Core.Features.SnapperManagement;

/// <summary>
/// Implementation of Snapper management service. Lists are read as CSV,
/// because the columns of the normal output depend on the version and its separator on the locale.
/// </summary>
public class SnapperManagementService : ISnapperManagementService
{
  private const string SnapshotColumns = "number,type,pre-number,date,user,used-space,cleanup,description";

  private static readonly ScriptOptions RootRequired = ScriptOptions.RootRequired with { RequiredTool = "snapper" };

  private readonly ICommandExecutor _executor;
  private readonly ILogger<SnapperManagementService> _logger;

  public SnapperManagementService(ICommandExecutor executor, ILogger<SnapperManagementService> logger)
  {
    _executor = executor;
    _logger = logger;
  }

  public async Task<List<SnapperConfig>> GetAllConfigsAsync(CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Retrieving all Snapper configurations");

    var output = await _executor.ExecuteOrThrowAsync("$s snapper --csvout list-configs", "Failed to list the configurations", RootRequired, cancellationToken);
    return CsvParser.Parse(output)
      .Select(row => new SnapperConfig(row["config"], row.GetValueOrDefault("subvolume", string.Empty)))
      .ToList();
  }

  public async Task CreateConfigAsync(string name, string subvolume, CancellationToken cancellationToken = default)
  {
    if (!subvolume.StartsWith('/'))
      throw new ArgumentException($"The path '{subvolume}' must start with a slash.");

    _logger.LogInformation("Creating Snapper config: {Name} for {Subvolume}", name, subvolume);
    await _executor.ExecuteOrThrowAsync($"$s snapper -c {Quote(name)} create-config {Quote(subvolume)}",
      $"Failed to create the configuration {name}", RootRequired, cancellationToken);
  }

  public async Task DeleteConfigAsync(string name, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Deleting Snapper config: {Name}", name);
    await _executor.ExecuteOrThrowAsync($"$s snapper -c {Quote(name)} delete-config",
      $"Failed to delete the configuration {name}", RootRequired, cancellationToken);
  }

  public async Task<List<SnapperSetting>> GetSettingsAsync(string config, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Retrieving settings of config: {Config}", config);

    var output = await _executor.ExecuteOrThrowAsync($"$s snapper --csvout -c {Quote(config)} get-config",
      $"Failed to read the settings of {config}", RootRequired, cancellationToken);
    return SnapperSettings.Sort(CsvParser.Parse(output)
      .Select(row => new SnapperSetting(SnapperSettings.GetInfo(row["key"]), Get(row, "value"))));
  }

  public async Task SetSettingAsync(string config, string name, string value, CancellationToken cancellationToken = default)
  {
    // The name is the start of the operand, so it must not look like an option
    if (name.Length == 0 || !name.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == '_'))
      throw new ArgumentException($"The name '{name}' is not valid.");
    if (SnapperSettings.Validate(SnapperSettings.GetInfo(name), value) is { } error)
      throw new ArgumentException(error);

    _logger.LogInformation("Changing {Name} of Snapper config: {Config}", name, config);
    await _executor.ExecuteOrThrowAsync($"$s snapper -c {Quote(config)} set-config {Quote($"{name}={value}")}",
      $"Failed to change {name} of {config}", RootRequired, cancellationToken);
  }

  public async Task<List<SnapperSnapshot>> GetSnapshotsAsync(string config, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Retrieving snapshots for config: {Config}", config);

    var output = await _executor.ExecuteOrThrowAsync($"$s snapper --csvout --iso -c {Quote(config)} list --columns {SnapshotColumns}",
      $"Failed to list the snapshots of {config}", RootRequired, cancellationToken);
    return CsvParser.Parse(output).Select(ParseSnapshot).OrderBy(s => s.Number).ToList();
  }

  public async Task CreateSnapshotAsync(string config, string description, string? cleanup = null, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Creating snapshot for config: {Config}", config);

    var cleanupOption = string.IsNullOrEmpty(cleanup) ? string.Empty : $" -c {Quote(cleanup)}";
    await _executor.ExecuteOrThrowAsync($"$s snapper -c {Quote(config)} create -d {Quote(description)}{cleanupOption}",
      "Failed to create the snapshot", RootRequired, cancellationToken);
  }

  public async Task DeleteSnapshotAsync(string config, int snapshotNumber, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Deleting snapshot {Number} from config: {Config}", snapshotNumber, config);

    await _executor.ExecuteOrThrowAsync($"$s snapper -c {Quote(config)} delete {snapshotNumber}",
      $"Failed to delete the snapshot {snapshotNumber}", RootRequired, cancellationToken);
  }

  public async Task<List<SnapshotDifference>> GetDifferencesAsync(
    string config,
    int snapshot1,
    int snapshot2,
    CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Getting differences between snapshots {S1} and {S2} for config: {Config}", snapshot1, snapshot2, config);

    var output = await _executor.ExecuteOrThrowAsync($"$s snapper -c {Quote(config)} status {snapshot1}..{snapshot2}",
      $"Failed to compare the snapshots {snapshot1} and {snapshot2}", RootRequired, cancellationToken);

    // Lines like "c..... /etc/hosts"
    return output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
      .Select(line => line.TrimEnd('\r').Split(' ', 2))
      .Where(parts => parts.Length == 2)
      .Select(parts => new SnapshotDifference(parts[0], parts[1]))
      .ToList();
  }

  private static SnapperSnapshot ParseSnapshot(Dictionary<string, string> row) => new()
  {
    Number = int.Parse(row["number"], CultureInfo.InvariantCulture),
    Type = Get(row, "type"),
    PreNumber = int.TryParse(Get(row, "pre-number"), CultureInfo.InvariantCulture, out var preNumber) ? preNumber : null,
    Date = DateTime.TryParse(Get(row, "date"), CultureInfo.InvariantCulture, out var date) ? date : null,
    User = Get(row, "user"),
    UsedSpace = Get(row, "used-space"),
    Cleanup = Get(row, "cleanup"),
    Description = Get(row, "description")
  };

  private static string Get(Dictionary<string, string> row, string column) => row.GetValueOrDefault(column, string.Empty);
}
