using System.Globalization;
using System.Text.RegularExpressions;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;

namespace LinuxCommanderEx.Core.Features.Processes;

/// <summary>
/// Implementation of the process service, based on ps and /proc
/// </summary>
public partial class ProcessService(ICommandExecutor executor, ILogger<ProcessService> logger) : IProcessService
{
  /// <summary>
  /// ps only knows the average processor usage since the start of a process. So the used time is read, too: fields 14 and 15
  /// of /proc/[pid]/stat, and 22 for the start. They are counted from the last parenthesis, as the name may contain anything.
  /// </summary>
  private static readonly string ListScript =
    $$"""
      {{OutputSections.Start("total")}}
      grep '^cpu' /proc/stat
      {{OutputSections.Start("times")}}
      cat /proc/[0-9]*/stat 2> /dev/null |
        sed -n 's/^\([0-9]*\) (.*) [A-Za-z] \([-0-9]* \)\{10\}\([0-9]*\) \([0-9]*\) \([-0-9]* \)\{6\}\([0-9]*\) .*/\1 \3 \4 \6/p'
      {{OutputSections.Start("list")}}
      ps -ww -eo pid=,ppid=,user:32=,ni=,stat=,pcpu=,pmem=,rss=,etimes=,args=
      """;

  [GeneratedRegex(@"^\s*(?<pid>\d+)\s+(?<ppid>\d+)\s+(?<user>\S+)\s+(?<ni>\S+)\s+(?<stat>\S+)\s+(?<cpu>[\d.]+)\s+(?<mem>[\d.]+)\s+(?<rss>\d+)\s+(?<time>\d+)\s+(?<args>.*)$")]
  private static partial Regex ProcessRegex();

  public async Task<ProcessSnapshot> GetProcessesAsync(CancellationToken cancellationToken = default)
  {
    logger.LogDebug("Retrieving processes");
    var output = await executor.ExecuteOrThrowAsync(ListScript, "Failed to list the processes",
      ScriptOptions.NoRoot with { RequiredTool = "ps" }, cancellationToken);
    return Parse(output);
  }

  public async Task SendSignalAsync(LinuxProcess process, ProcessSignal signal, CancellationToken cancellationToken = default)
  {
    logger.LogInformation("Sending {Signal} to process {Pid}", signal, process.Pid);
    await executor.ExecuteOrThrowAsync($"{GetCheck(process)}\n$s kill -s {signal} {process.Pid}",
      $"Failed to send {signal} to process {process.Pid}", ScriptOptions.RootOptional, cancellationToken);
  }

  public async Task SetNiceAsync(LinuxProcess process, int nice, CancellationToken cancellationToken = default)
  {
    if (nice is < -20 or > 19) throw new ArgumentOutOfRangeException(nameof(nice), "The priority must be between -20 and 19.");

    logger.LogInformation("Changing the priority of process {Pid} to {Nice}", process.Pid, nice);
    await executor.ExecuteOrThrowAsync($"{GetCheck(process)}\n$s renice {nice.ToString(CultureInfo.InvariantCulture)} -p {process.Pid} > /dev/null",
      $"Failed to change the priority of process {process.Pid}", ScriptOptions.RootOptional, cancellationToken);
  }

  /// <summary>
  /// The number may belong to another process in the meantime
  /// </summary>
  private static string GetCheck(LinuxProcess process) =>
    $$"""
      started=$(sed 's/^.*) //' /proc/{{process.Pid}}/stat 2> /dev/null | cut -d ' ' -f 20)
      [ "$started" = {{process.StartTicks}} ] || { echo 'The process does not exist any more.' >&2; exit 1; }
      """;

  private static ProcessSnapshot Parse(string output)
  {
    var sections = OutputSections.Parse(output);
    var cpuLines = OutputSections.SplitLines(sections.Get("total"));
    // The last two of the ten values are already part of the first ones
    var total = cpuLines.FirstOrDefault()?.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Take(8).Sum(ParseLong) ?? 0;
    var times = OutputSections.SplitLines(sections.Get("times"))
      .Select(l => l.Split(' '))
      .Where(p => p.Length == 4)
      .GroupBy(p => ParseLong(p[0]))
      .ToDictionary(g => g.Key, g => (Cpu: ParseLong(g.First()[1]) + ParseLong(g.First()[2]), Start: ParseLong(g.First()[3])));

    var processes = OutputSections.SplitLines(sections.Get("list"))
      .Select(l => ProcessRegex().Match(l))
      .Where(m => m.Success)
      .Select(m =>
      {
        var pid = (int)ParseLong(m.Groups["pid"].Value);
        var time = times.GetValueOrDefault(pid);
        return new LinuxProcess
        {
          Pid = pid,
          ParentPid = (int)ParseLong(m.Groups["ppid"].Value),
          User = m.Groups["user"].Value,
          Nice = int.TryParse(m.Groups["ni"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var nice) ? nice : null,
          State = m.Groups["stat"].Value,
          CpuPercent = double.Parse(m.Groups["cpu"].Value, CultureInfo.InvariantCulture),
          MemoryPercent = double.Parse(m.Groups["mem"].Value, CultureInfo.InvariantCulture),
          MemoryBytes = ParseLong(m.Groups["rss"].Value) * 1024,
          Elapsed = TimeSpan.FromSeconds(ParseLong(m.Groups["time"].Value)),
          Command = m.Groups["args"].Value,
          CpuTicks = time.Cpu,
          StartTicks = time.Start
        };
      })
      .Where(p => p.StartTicks > 0 || p.Pid == 1) // has ended while reading, e.g. ps itself
      .ToList();

    return new ProcessSnapshot(processes, total, Math.Max(1, cpuLines.Length - 1));
  }

  private static long ParseLong(string text) =>
    long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
}
