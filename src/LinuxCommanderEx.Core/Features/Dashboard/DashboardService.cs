using System.Globalization;
using LinuxCommanderEx.Core.Features.Logs;
using LinuxCommanderEx.Core.Features.Packages;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;

namespace LinuxCommanderEx.Core.Features.Dashboard;

/// <summary>
/// Implementation of the dashboard service
/// </summary>
public class DashboardService(ICommandExecutor executor, IPackageService packages, ILogger<DashboardService> logger) : IDashboardService
{
  // Without the time limit, df would wait forever for a network share that is not available
  private static readonly string HealthScript =
    $"""
     {OutputSections.Start("host")}
     uname -n
     {OutputSections.Start("uptime")}
     cat /proc/uptime
     {OutputSections.Start("load")}
     cat /proc/loadavg
     {OutputSections.Start("memory")}
     cat /proc/meminfo
     {OutputSections.Start("filesystems")}
     timeout 5 df -P -T -B1 2> /dev/null
     {OutputSections.Start("failed")}
     if [ -d /run/systemd/system ]; then
       echo systemd
       systemctl list-units --failed --plain --no-legend --no-pager --full
     fi
     {OutputSections.Start("errors")}
     if command -v journalctl > /dev/null; then
       echo journal
       timeout 10 $s journalctl {LogService.JsonOptions} --priority=3 --since=today --lines=10 2> /dev/null
     fi
     {OutputSections.Start("cpu")}
     grep '^cpu' /proc/stat
     sleep 1
     {OutputSections.Start("cpu2")}
     grep '^cpu ' /proc/stat
     """;

  // They are always full, or do not use space on a disk
  private static readonly HashSet<string> IgnoredTypes =
  [
    "tmpfs", "devtmpfs", "squashfs", "overlay", "iso9660", "efivarfs", "ramfs", "rootfs", "udf", "erofs", "fuse.snapfuse", "fuse.lxcfs", "none"
  ];

  public async Task<SystemHealth> GetHealthAsync(CancellationToken cancellationToken = default)
  {
    logger.LogDebug("Reading the health of the system");
    var output = await executor.ExecuteOrThrowAsync(HealthScript, "Failed to read the state of the system", ScriptOptions.RootOptional, cancellationToken);
    return Parse(output);
  }

  public async Task<MaintenanceState> GetMaintenanceAsync(CancellationToken cancellationToken = default)
  {
    var updates = await TryAsync(() => packages.GetUpdatesAsync(cancellationToken));
    var restart = await TryAsync(() => packages.GetRestartStateAsync(cancellationToken));
    return new MaintenanceState(updates, restart?.IsRebootRequired);

    async Task<T?> TryAsync<T>(Func<Task<T>> read) where T : class
    {
      try
      {
        return await read();
      }
      catch (Exception ex) when (ex is CommandException or InvalidOperationException and not ObjectDisposedException)
      {
        logger.LogWarning("A part of the dashboard is missing: {Error}", ex.Message);
        return null;
      }
    }
  }

  private static SystemHealth Parse(string output)
  {
    var sections = OutputSections.Parse(output);
    var memory = OutputSections.SplitLines(sections.Get("memory"))
      .Select(l => l.Split([':', ' '], StringSplitOptions.RemoveEmptyEntries))
      .Where(p => p.Length >= 2)
      .GroupBy(p => p[0])
      .ToDictionary(g => g.Key, g => ParseLong(g.First()[1]) * 1024);
    var total = memory.GetValueOrDefault("MemTotal");
    // Old kernels do not know the available memory
    var available = memory.TryGetValue("MemAvailable", out var value) ? value : memory.GetValueOrDefault("MemFree") + memory.GetValueOrDefault("Cached");
    var swapTotal = memory.GetValueOrDefault("SwapTotal");
    var cpu = OutputSections.SplitLines(sections.Get("cpu"));
    var failed = OutputSections.SplitLines(sections.Get("failed"));
    var errors = sections.Get("errors");

    return new SystemHealth
    {
      HostName = sections.Get("host").Trim(),
      Uptime = TimeSpan.FromSeconds(double.TryParse(sections.Get("uptime").Split(' ')[0], CultureInfo.InvariantCulture, out var seconds) ? seconds : 0),
      Load = string.Join(' ', sections.Get("load").Split(' ').Take(3)),
      CpuPercent = GetCpuPercent(cpu.FirstOrDefault(), OutputSections.SplitLines(sections.Get("cpu2")).FirstOrDefault()),
      Cores = Math.Max(1, cpu.Length - 1),
      MemoryTotal = total,
      MemoryUsed = Math.Max(0, total - available),
      SwapTotal = swapTotal,
      SwapUsed = Math.Max(0, swapTotal - memory.GetValueOrDefault("SwapFree")),
      Filesystems = ParseFilesystems(sections.Get("filesystems")),
      FailedUnits = failed.Length == 0 ? null : failed.Skip(1).Select(l => l.Split(' ')[0]).ToList(),
      Errors = errors.Length == 0 ? null : LogService.ParseEntries(errors)
    };
  }

  /// <summary>
  /// Calculates the usage from the times of two lines like "cpu user nice system idle iowait irq softirq steal"
  /// </summary>
  private static double? GetCpuPercent(string? first, string? second)
  {
    var start = GetTimes(first);
    var end = GetTimes(second);
    if (start.Count < 5 || end.Count < 5) return null;

    var total = end.Sum() - start.Sum();
    var idle = end[3] + end[4] - start[3] - start[4];
    return total > 0 ? Math.Clamp(100.0 * (total - idle) / total, 0, 100) : null;

    static List<long> GetTimes(string? line) =>
      line?.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Take(8).Select(ParseLong).ToList() ?? [];
  }

  /// <summary>
  /// Parses the output of df. A filesystem that is shown in several folders is only returned once.
  /// </summary>
  private static List<FilesystemUsage> ParseFilesystems(string output) =>
    OutputSections.SplitLines(output)
      .Skip(1)
      .Select(l => l.Split(' ', 7, StringSplitOptions.RemoveEmptyEntries))
      .Where(p => p.Length == 7 && !IgnoredTypes.Contains(p[1]))
      // Used and available space do not include what is reserved for root
      .Select(p => (Device: p[0], Usage: new FilesystemUsage(p[6], p[1], ParseLong(p[3]) + ParseLong(p[4]), ParseLong(p[3]))))
      .Where(f => f.Usage.Size > 0)
      .GroupBy(f => f.Device)
      .Select(g => g.MinBy(f => f.Usage.MountPoint.Length).Usage)
      .OrderBy(f => f.MountPoint, StringComparer.Ordinal)
      .ToList();

  private static long ParseLong(string text) =>
    long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : 0;
}
