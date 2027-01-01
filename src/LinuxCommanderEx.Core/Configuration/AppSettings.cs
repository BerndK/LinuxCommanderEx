namespace LinuxCommanderEx.Core.Configuration;

/// <summary>
/// Application configuration settings
/// </summary>
public class AppSettings
{
  /// <summary>
  /// Id of the scenario to show at startup and after connecting to a remote system
  /// </summary>
  public string? StartupScenario { get; set; }

  /// <summary>
  /// Name of the Terminal.Gui theme. The theme of Terminal.Gui is kept if not set.
  /// </summary>
  public string? Theme { get; set; }

  /// <summary>
  /// Logging configuration
  /// </summary>
  public LoggingSettings Logging { get; set; } = new();
}

/// <summary>
/// Settings of the log files. The log levels are configured in the section Logging:LogLevel.
/// </summary>
public class LoggingSettings
{
  /// <summary>
  /// Log directory path. The folder .linuxcommander/logs in the user profile is used if not set.
  /// </summary>
  public string? Directory { get; set; }

  /// <summary>
  /// Maximum number of log files to keep
  /// </summary>
  public int MaxFiles { get; set; } = 5;

  /// <summary>
  /// Maximum file size in MB
  /// </summary>
  public int MaxFileSizeMB { get; set; } = 1;
}
