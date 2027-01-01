using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Text;

namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// Executes commands on the local system
/// </summary>
public class LocalCommandExecutor : CommandExecutorBase
{
  private readonly ILogger<LocalCommandExecutor> _logger;

  public LocalCommandExecutor(ILogger<LocalCommandExecutor> logger) : base(logger)
  {
    _logger = logger;
  }

  protected override async Task<CommandResult> ExecuteInternalAsync(string command, string? standardInput, CancellationToken cancellationToken)
  {
    var processStartInfo = CreateProcessStartInfo(command);
    return await ExecuteProcessAsync(processStartInfo, standardInput, cancellationToken);
  }

  //public async Task<CommandResult> ExecuteAsync(string command, CancellationToken cancellationToken = default)
  //{
  //  _logger.LogDebug("Executing local command: {Command}", command);

  //  var processStartInfo = CreateProcessStartInfo(command);
  //  var result = await ExecuteProcessAsync(processStartInfo, cancellationToken);

  //  _logger.LogDebug("Command completed with exit code: {ExitCode}", result.ExitCode);
  //  return result;
  //}

  //public async Task<List<T>> ExecuteAndParseAsync<T>(
  //  string command,
  //  string linePattern,
  //  CancellationToken cancellationToken = default) where T : new()
  //{
  //  var result = await ExecuteAsync(command, cancellationToken);
  //  if (!result.IsSuccess)
  //  {
  //    _logger.LogWarning("Command failed: {Error}", result.StandardError);
  //    return new List<T>();
  //  }

  //  return CommandParserHelper.ParseLines<T>(result.StandardOutput, linePattern);
  //}

  //public async Task<List<T>> ExecuteAndParseAsync<T>(
  //  string command,
  //  Func<string, T?> lineParser,
  //  CancellationToken cancellationToken = default)
  //{
  //  var result = await ExecuteAsync(command, cancellationToken);
  //  if (!result.IsSuccess)
  //  {
  //    _logger.LogWarning("Command failed: {Error}", result.StandardError);
  //    return new List<T>();
  //  }

  //  return CommandParserHelper.ParseLines(result.StandardOutput, lineParser);
  //}

  //public async Task<T?> ExecuteAndParseSingleAsync<T>(
  //  string command,
  //  string pattern,
  //  CancellationToken cancellationToken = default) where T : new()
  //{
  //  var result = await ExecuteAsync(command, cancellationToken);
  //  if (!result.IsSuccess)
  //  {
  //    _logger.LogWarning("Command failed: {Error}", result.StandardError);
  //    return default;
  //  }

  //  return CommandParserHelper.ParseSingle<T>(result.StandardOutput, pattern);
  //}

  //public async Task<List<Dictionary<string, string>>> ExecuteAndParseToDictionaryAsync(
  //  string command,
  //  string linePattern,
  //  CancellationToken cancellationToken = default)
  //{
  //  var result = await ExecuteAsync(command, cancellationToken);
  //  if (!result.IsSuccess)
  //  {
  //    _logger.LogWarning("Command failed: {Error}", result.StandardError);
  //    return new List<Dictionary<string, string>>();
  //  }

  //  return CommandParserHelper.ParseLinesToDictionary(result.StandardOutput, linePattern);
  //}

  /// <summary>
  /// Creates process start info for command execution
  /// </summary>
  private static ProcessStartInfo CreateProcessStartInfo(string command)
  {
    var isWindows = OperatingSystem.IsWindows();
    var shell = isWindows ? "cmd.exe" : "/bin/bash";

    var startInfo = new ProcessStartInfo
    {
      FileName = shell,
      RedirectStandardInput = true, // otherwise the command would read the keys that are meant for the UI
      StandardInputEncoding = new UTF8Encoding(false),
      RedirectStandardOutput = true,
      RedirectStandardError = true,
      UseShellExecute = false,
      CreateNoWindow = true
    };

    if (isWindows)
    {
      startInfo.Arguments = $"/c {command}";
    }
    else
    {
      // The list passes the command unchanged, whatever quotes and backslashes it contains
      startInfo.ArgumentList.Add("-c");
      startInfo.ArgumentList.Add(command);
    }

    return startInfo;
  }

  /// <summary>
  /// Executes a process and captures output
  /// </summary>
  private static async Task<CommandResult> ExecuteProcessAsync(
    ProcessStartInfo startInfo,
    string? standardInput,
    CancellationToken cancellationToken)
  {
    using var process = new Process { StartInfo = startInfo };
    
    var outputBuilder = new StringBuilder();
    var errorBuilder = new StringBuilder();

    process.OutputDataReceived += (_, e) => { if (e.Data != null) outputBuilder.AppendLine(e.Data); };
    process.ErrorDataReceived += (_, e) => { if (e.Data != null) errorBuilder.AppendLine(e.Data); };

    process.Start();
    process.BeginOutputReadLine();
    process.BeginErrorReadLine();
    await WriteInputAsync(process, standardInput);

    await process.WaitForExitAsync(cancellationToken);

    return new CommandResult
    {
      ExitCode = process.ExitCode,
      StandardOutput = outputBuilder.ToString(),
      StandardError = errorBuilder.ToString()
    };
  }

  private static async Task WriteInputAsync(Process process, string? standardInput)
  {
    try
    {
      if (standardInput != null)
        await process.StandardInput.WriteAsync(standardInput);
      process.StandardInput.Close();
    }
    catch (IOException)
    {
      // The command has ended without reading its input. Its exit code tells whether that is an error.
    }
  }
}
