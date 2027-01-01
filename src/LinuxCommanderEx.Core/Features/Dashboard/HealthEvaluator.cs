using System.Globalization;

namespace LinuxCommanderEx.Core.Features.Dashboard;

/// <summary>
/// Finds the problems of a system
/// </summary>
public static class HealthEvaluator
{
  public const double WarningPercent = 85;
  public const double CriticalPercent = 95;

  /// <returns>The problems, the most important ones first</returns>
  public static IReadOnlyList<HealthIssue> Evaluate(SystemHealth health, MaintenanceState? maintenance)
  {
    var issues = new List<HealthIssue>();
    AddUsage(HealthArea.Processor, "CPU", health.CpuPercent ?? 0, "CPU usage is high");
    AddUsage(HealthArea.Memory, "Memory", health.MemoryPercent, "Memory is almost full");
    foreach (var filesystem in health.Filesystems)
      AddUsage(HealthArea.Filesystem, filesystem.MountPoint, filesystem.Percent, $"{filesystem.MountPoint} is almost full");

    issues.AddRange((health.FailedUnits ?? []).Select(u => new HealthIssue(Severity.Critical, HealthArea.Service, u, $"{u} has failed")));

    if (maintenance?.Updates is { Updates: { Count: > 0 } updates })
    {
      var security = updates.Count(u => u.IsSecurity);
      issues.Add(security > 0
        ? new HealthIssue(Severity.Warning, HealthArea.Updates, "Updates", $"{updates.Count} updates are available, {security} for security")
        : new HealthIssue(Severity.Info, HealthArea.Updates, "Updates", $"{updates.Count} updates are available"));
    }

    if (maintenance?.IsRebootRequired == true)
      issues.Add(new HealthIssue(Severity.Warning, HealthArea.Reboot, "Reboot", "A reboot is required to complete updates"));

    issues.AddRange((health.Errors ?? []).Reverse().Select(e => new HealthIssue(Severity.Info, HealthArea.Log, e.Unit,
      string.Create(CultureInfo.InvariantCulture, $"{e.Time:HH:mm} {e.Identifier}: {e.Message.Split('\n')[0]}"))));

    return issues.OrderBy(i => i.Severity).ToList(); // keeps the order of the others

    void AddUsage(HealthArea area, string subject, double percent, string text)
    {
      if (percent >= WarningPercent)
        issues.Add(new HealthIssue(percent >= CriticalPercent ? Severity.Critical : Severity.Warning, area, subject,
          string.Create(CultureInfo.InvariantCulture, $"{text} ({percent:0}%)")));
    }
  }
}
