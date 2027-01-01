using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;

namespace LinuxCommanderEx.Core.Logging;

/// <summary>
/// Logger provider for file-based logging
/// </summary>
public class FileLoggerProvider : ILoggerProvider
{
  private readonly string _logDirectory;
  private readonly int _maxFiles;
  private readonly long _maxFileSize;
  private readonly ConcurrentDictionary<string, FileLogger> _loggers = new();
  private readonly object _lock = new();
  private StreamWriter? _currentWriter;
  private string? _currentLogFile;
  private long _currentFileSize;

  public LogLevel MinimumLevel { get; }

  public FileLoggerProvider(string logDirectory, int maxFiles, int maxFileSizeMB, LogLevel minimumLevel)
  {
    _logDirectory = logDirectory;
    _maxFiles = maxFiles;
    _maxFileSize = maxFileSizeMB * 1024L * 1024L;
    MinimumLevel = minimumLevel;

    EnsureLogDirectoryExists();
  }

  public ILogger CreateLogger(string categoryName) =>
    _loggers.GetOrAdd(categoryName, name => new FileLogger(name, this));

  /// <summary>
  /// Writes a log message to the current log file
  /// </summary>
  public void WriteLog(string message)
  {
    lock (_lock)
    {
      EnsureLogFileIsReady();
      _currentWriter?.WriteLine(message);
      _currentWriter?.Flush();
      _currentFileSize += message.Length + Environment.NewLine.Length;
    }
  }

  /// <summary>
  /// Ensures the log directory exists
  /// </summary>
  private void EnsureLogDirectoryExists()
  {
    if (!Directory.Exists(_logDirectory))
    {
      Directory.CreateDirectory(_logDirectory);
    }
  }

  /// <summary>
  /// Ensures a log file is ready for writing
  /// </summary>
  private void EnsureLogFileIsReady()
  {
    if (_currentWriter == null || _currentFileSize >= _maxFileSize)
    {
      RotateLogFile();
    }
  }

  /// <summary>
  /// Rotates to a new log file
  /// </summary>
  private void RotateLogFile()
  {
    _currentWriter?.Dispose();

    var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
    _currentLogFile = Path.Combine(_logDirectory, $"linuxcommander_{timestamp}.log");
    _currentWriter = new StreamWriter(_currentLogFile, append: true) { AutoFlush = true };
    _currentFileSize = 0;

    CleanupOldLogFiles();
  }

  /// <summary>
  /// Removes old log files exceeding the maximum count
  /// </summary>
  private void CleanupOldLogFiles()
  {
    var logFiles = Directory.GetFiles(_logDirectory, "linuxcommander_*.log")
      .OrderByDescending(f => File.GetCreationTime(f))
      .ToList();

    foreach (var file in logFiles.Skip(_maxFiles))
    {
      try
      {
        File.Delete(file);
      }
      catch
      {
        // Ignore deletion errors
      }
    }
  }

  public void Dispose()
  {
    _currentWriter?.Dispose();
  }
}
