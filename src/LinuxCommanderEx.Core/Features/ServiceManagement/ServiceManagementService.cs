using System.Globalization;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;

namespace LinuxCommanderEx.Core.Features.ServiceManagement;

/// <summary>
/// Implementation of service management service
/// </summary>
public class ServiceManagementService : IServiceManagementService
{
  private const string StatusProperties =
    "Id,Description,LoadState,ActiveState,SubState,UnitFileState,FragmentPath,ActiveEnterTimestamp,Result,MainPID,MemoryCurrent,CPUUsageNSec";

  private static readonly ScriptOptions NoRoot = ScriptOptions.NoRoot with { RequiredTool = "systemctl" };
  private static readonly ScriptOptions RootOptional = ScriptOptions.RootOptional with { RequiredTool = "systemctl" };
  private static readonly ScriptOptions RootRequired = ScriptOptions.RootRequired with { RequiredTool = "systemctl" };

  private readonly ICommandExecutor _executor;
  private readonly ILogger<ServiceManagementService> _logger;

  public ServiceManagementService(ICommandExecutor executor, ILogger<ServiceManagementService> logger)
  {
    _executor = executor;
    _logger = logger;
  }

  public async Task<List<SystemdUnit>> GetAllUnitsAsync(UnitType? filterType = null, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Retrieving systemd units");

    var options = "--full --no-legend --no-pager";
    if (filterType is { } type)
      options += $" --type={type.ToString().ToLowerInvariant()}";

    // --plain omits the status symbol in front of the name
    var loadedUnits = await _executor.ExecuteOrThrowAsync($"systemctl list-units --all --plain {options}",
      "Failed to list the units", NoRoot, cancellationToken);
    var unitFiles = await _executor.ExecuteOrThrowAsync($"systemctl list-unit-files {options}",
      "Failed to list the unit files", NoRoot, cancellationToken);

    return MergeUnits(ParseLoadedUnits(loadedUnits), ParseUnitFiles(unitFiles));
  }

  public async Task<ServiceStatus> GetServiceStatusAsync(string serviceName, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Retrieving status for service: {ServiceName}", serviceName);

    var output = await _executor.ExecuteOrThrowAsync(
      $"systemctl show --no-pager --property={StatusProperties} -- {ShellHelper.Quote(serviceName)}",
      $"Failed to read the status of {serviceName}", NoRoot, cancellationToken);

    return ParseStatus(serviceName, output) with
    {
      RecentLogs = await GetServiceLogsAsync(serviceName, 20, cancellationToken)
    };
  }

  public async Task<List<string>> GetServiceLogsAsync(string serviceName, int? lines = 100, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Retrieving logs for service: {ServiceName}", serviceName);

    var output = await _executor.ExecuteOrThrowAsync($"$s journalctl --unit={ShellHelper.Quote(serviceName)} --lines={lines?.ToString(CultureInfo.InvariantCulture) ?? "all"} --no-pager",
      $"Failed to read the logs of {serviceName}", RootOptional, cancellationToken);
    return SplitLines(output).ToList();
  }

  public Task StartServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
    ChangeAsync("start", serviceName, cancellationToken);

  public Task StopServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
    ChangeAsync("stop", serviceName, cancellationToken);

  public Task RestartServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
    ChangeAsync("restart", serviceName, cancellationToken);

  public Task EnableServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
    ChangeAsync("enable", serviceName, cancellationToken);

  public Task DisableServiceAsync(string serviceName, CancellationToken cancellationToken = default) =>
    ChangeAsync("disable", serviceName, cancellationToken);

  public async Task<string> GetServiceFileContentAsync(string serviceName, CancellationToken cancellationToken = default)
  {
    _logger.LogInformation("Retrieving service file for: {ServiceName}", serviceName);

    return await _executor.ExecuteOrThrowAsync($"$s systemctl cat --no-pager -- {ShellHelper.Quote(serviceName)}",
      $"Failed to read the unit file of {serviceName}", RootOptional, cancellationToken);
  }

  private async Task ChangeAsync(string verb, string serviceName, CancellationToken cancellationToken)
  {
    _logger.LogInformation("Executing systemctl {Verb} for service: {ServiceName}", verb, serviceName);

    await _executor.ExecuteOrThrowAsync($"$s systemctl {verb} --no-ask-password -- {ShellHelper.Quote(serviceName)}",
      $"Failed to {verb} {serviceName}", RootRequired, cancellationToken);
  }

  /// <summary>
  /// Parses lines like "ssh.service loaded active running OpenBSD Secure Shell server"
  /// </summary>
  private static IEnumerable<SystemdUnit> ParseLoadedUnits(string output) =>
    from line in SplitLines(output)
    let parts = line.Split(' ', 5, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    where parts.Length >= 4
    select new SystemdUnit
    {
      Name = parts[0],
      LoadState = parts[1],
      ActiveState = parts[2],
      SubState = parts[3],
      Description = parts.ElementAtOrDefault(4) ?? string.Empty,
      Type = ParseUnitType(parts[0])
    };

  /// <summary>
  /// Parses lines like "ssh.service enabled enabled": name, state and the default state of the distribution
  /// </summary>
  private static Dictionary<string, string> ParseUnitFiles(string output)
  {
    var states = new Dictionary<string, string>();
    foreach (var line in SplitLines(output))
    {
      var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
      if (parts.Length >= 2)
        states[parts[0]] = parts[1];
    }

    return states;
  }

  private static List<SystemdUnit> MergeUnits(IEnumerable<SystemdUnit> loadedUnits, Dictionary<string, string> unitFiles)
  {
    var units = loadedUnits
      .Select(u => u with { EnabledState = unitFiles.GetValueOrDefault(u.Name, string.Empty) })
      .ToList();

    var loadedNames = units.Select(u => u.Name).ToHashSet();
    units.AddRange(unitFiles.Where(f => !loadedNames.Contains(f.Key)).Select(f => new SystemdUnit
    {
      Name = f.Key,
      ActiveState = "inactive",
      EnabledState = f.Value,
      Type = ParseUnitType(f.Key)
    }));

    return units.OrderBy(u => u.Name, StringComparer.OrdinalIgnoreCase).ToList();
  }

  private static UnitType ParseUnitType(string unitName) =>
    Enum.TryParse<UnitType>(unitName[(unitName.LastIndexOf('.') + 1)..], true, out var type) ? type : UnitType.Service;

  /// <summary>
  /// Parses the Name=Value lines of systemctl show
  /// </summary>
  private static ServiceStatus ParseStatus(string serviceName, string output)
  {
    var values = SplitLines(output)
      .Select(line => line.Split('=', 2))
      .Where(parts => parts.Length == 2)
      .ToDictionary(parts => parts[0], parts => parts[1]);

    return new ServiceStatus
    {
      Name = serviceName,
      Description = Get("Description"),
      LoadState = Get("LoadState"),
      ActiveState = Get("ActiveState"),
      SubState = Get("SubState"),
      EnabledState = Get("UnitFileState"),
      UnitFile = Get("FragmentPath"),
      ActiveSince = Get("ActiveEnterTimestamp"),
      Result = Get("Result"),
      MainPid = GetNumber("MainPID") is > 0 and var pid ? (int)pid : null,
      MemoryBytes = GetNumber("MemoryCurrent"),
      CpuTime = GetNumber("CPUUsageNSec") is { } nanoseconds ? TimeSpan.FromTicks(nanoseconds / 100) : null
    };

    string Get(string name) => values.GetValueOrDefault(name, string.Empty);

    // Unknown values are shown as "[not set]" or as the maximum of an unsigned number, which does not fit into a long
    long? GetNumber(string name) =>
      long.TryParse(Get(name), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;
  }

  private static string[] SplitLines(string output) =>
    output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
