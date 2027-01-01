namespace LinuxCommanderEx.Core.Features.Processes;

/// <summary>
/// Signals that can be sent to a process. The names are those of the kill command.
/// </summary>
public enum ProcessSignal
{
  TERM,
  KILL,
  HUP,
  INT,
  STOP,
  CONT
}

/// <summary>
/// A running process
/// </summary>
public record LinuxProcess
{
  public int Pid { get; init; }
  public int ParentPid { get; init; }
  public string User { get; init; } = string.Empty;

  /// <summary>Priority from -20 (highest) to 19; null for real-time processes</summary>
  public int? Nice { get; init; }

  /// <summary>State, e.g. S for sleeping, R for running, Z for a zombie, followed by details</summary>
  public string State { get; init; } = string.Empty;

  /// <summary>Usage of a single processor core, so it can be more than 100</summary>
  public double CpuPercent { get; init; }
  public double MemoryPercent { get; init; }

  /// <summary>Used physical memory</summary>
  public long MemoryBytes { get; init; }
  public TimeSpan Elapsed { get; init; }

  /// <summary>The command line, or the name in brackets for threads of the kernel</summary>
  public string Command { get; init; } = string.Empty;

  /// <summary>When it was started, in clock ticks since the start of the system. Together with the number, this identifies a process.</summary>
  public long StartTicks { get; init; }

  /// <summary>Used processor time in clock ticks</summary>
  public long CpuTicks { get; init; }
}

/// <summary>
/// All processes at a certain time
/// </summary>
/// <param name="Processes">The processes by number</param>
/// <param name="TotalTicks">Time of all processor cores in clock ticks</param>
/// <param name="Cores">Number of processor cores</param>
public record ProcessSnapshot(IReadOnlyList<LinuxProcess> Processes, long TotalTicks, int Cores)
{
  /// <summary>
  /// Returns the processes with their processor usage since an older snapshot. Without one, the usage is the average
  /// since the start of each process, as calculated by ps.
  /// </summary>
  public ProcessSnapshot WithUsageSince(ProcessSnapshot? previous)
  {
    if (previous is null || TotalTicks <= previous.TotalTicks) return this;

    var old = previous.Processes.ToDictionary(p => (p.Pid, p.StartTicks), p => p.CpuTicks);
    var total = TotalTicks - previous.TotalTicks;
    return this with
    {
      Processes = Processes.Select(p => p with
      {
        // A new process has used all of its time since then
        CpuPercent = Math.Max(0, 100.0 * Cores * (p.CpuTicks - old.GetValueOrDefault((p.Pid, p.StartTicks))) / total)
      }).ToList()
    };
  }
}
