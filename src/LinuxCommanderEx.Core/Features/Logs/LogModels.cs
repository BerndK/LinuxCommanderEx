namespace LinuxCommanderEx.Core.Features.Logs;

/// <summary>
/// Importance of a journal entry, as defined by syslog
/// </summary>
public enum LogPriority
{
  Emergency,
  Alert,
  Critical,
  Error,
  Warning,
  Notice,
  Info,
  Debug
}

/// <summary>
/// The part of the journal that is searched
/// </summary>
public enum LogPeriod
{
  LastHour,
  Today,
  LastDay,
  LastWeek,
  ThisBoot,
  All
}

/// <summary>
/// Which journal entries to read
/// </summary>
/// <param name="Period">How old the entries may be</param>
/// <param name="Priority">The least important priority to include, or null for all</param>
/// <param name="Unit">Name of a unit, which may contain wildcards, or empty for all</param>
/// <param name="Text">A text that the message must contain, or empty. Upper and lower case are the same.</param>
/// <param name="MaxEntries">Only the newest ones are read if there are more</param>
public record LogQuery(LogPeriod Period, LogPriority? Priority = null, string Unit = "", string Text = "", int MaxEntries = 1000);

/// <summary>
/// An entry of the journal. Texts are empty if they are not known.
/// </summary>
/// <param name="Cursor">Identifies the entry and its position</param>
/// <param name="Time">In the time zone of this application</param>
/// <param name="Priority">Importance</param>
/// <param name="Unit">The unit that has written the message, or that systemd has written about</param>
/// <param name="Identifier">Name of the program</param>
/// <param name="Pid">Number of the process</param>
/// <param name="Message">The message, which may have several lines</param>
public record LogEntry(string Cursor, DateTime Time, LogPriority Priority, string Unit, string Identifier, string Pid, string Message);
