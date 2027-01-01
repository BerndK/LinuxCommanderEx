using Microsoft.Extensions.Logging;
using System.Diagnostics.CodeAnalysis;

namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// Implements everything except the transport of a command to the managed system. Only the owner of the executor
/// uses this class: it can close the connection, which <see cref="ICommandExecutor"/> does not offer.
/// </summary>
public abstract class CommandExecutorBase : ICommandExecutor, IDisposable
{
  private readonly ILogger _logger;

  public CommandExecutorBase(ILogger logger)
  {
    _logger = logger;
  }

  /// <param name="command">The command line for the shell</param>
  /// <param name="standardInput">Text for the standard input of the command. It is empty if this is null.</param>
  /// <param name="cancellationToken">Cancels waiting for the command</param>
  protected abstract Task<CommandResult> ExecuteInternalAsync(string command, string? standardInput, CancellationToken cancellationToken);

  /// <summary>
  /// Creates the command line for a script
  /// </summary>
  protected virtual string CreateCommand(string script, ScriptOptions options) => ShellScript.CreateCommand(script, options);

  /// <summary>
  /// Closes the connection as soon as no command is running. A change that consists of several commands can still
  /// be completed.
  /// </summary>
  public virtual void CloseWhenIdle()
  {
    // Only needed for executors with a connection
  }

  /// <summary>
  /// Closes the connection immediately, also if a command is running
  /// </summary>
  public void Dispose()
  {
    Dispose(true);
    GC.SuppressFinalize(this);
  }

  /// <inheritdoc cref="Dispose()"/>
  protected virtual void Dispose(bool disposing)
  {
    // Only needed for executors with a connection
  }

  public Task<CommandResult> ExecuteAsync(
    string script,
    ScriptOptions? options = null,
    CancellationToken cancellationToken = default)
  {
    options ??= ScriptOptions.NoRoot;
    return ExecuteRawAsync(CreateCommand(script, options), options.Input, options.IsSensitive, cancellationToken);
  }

  public async Task<string> ExecuteOrThrowAsync(
    string script,
    string errorMessage,
    ScriptOptions? options = null,
    CancellationToken cancellationToken = default) =>
    ShellScript.GetOutput(await ExecuteAsync(script, options, cancellationToken), errorMessage);

  public async Task<List<T>> ExecuteAndParseAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(
    string script,
    string linePattern,
    string errorMessage,
    ScriptOptions? options = null,
    CancellationToken cancellationToken = default) where T : new() =>
    CommandParserHelper.ParseLines<T>(await ExecuteOrThrowAsync(script, errorMessage, options, cancellationToken), linePattern);

  public async Task<List<T>> ExecuteAndParseAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(
    string script,
    Func<string, T?> lineParser,
    string errorMessage,
    ScriptOptions? options = null,
    CancellationToken cancellationToken = default) =>
    CommandParserHelper.ParseLines(await ExecuteOrThrowAsync(script, errorMessage, options, cancellationToken), lineParser);

  public async Task<T?> ExecuteAndParseSingleAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(
    string script,
    string pattern,
    string errorMessage,
    ScriptOptions? options = null,
    CancellationToken cancellationToken = default) where T : new() =>
    CommandParserHelper.ParseSingle<T>(await ExecuteOrThrowAsync(script, errorMessage, options, cancellationToken), pattern);

  public async Task<List<Dictionary<string, string>>> ExecuteAndParseToDictionaryAsync(
    string script,
    string linePattern,
    string errorMessage,
    ScriptOptions? options = null,
    CancellationToken cancellationToken = default) =>
    CommandParserHelper.ParseLinesToDictionary(await ExecuteOrThrowAsync(script, errorMessage, options, cancellationToken), linePattern);

  public async Task<CommandResult> ExecuteRawAsync(
    string command,
    string? input = null,
    bool isSensitive = false,
    CancellationToken cancellationToken = default)
  {
    if (isSensitive)
      _logger.LogDebug("Executing sensitive command (content not logged)");
    else
      _logger.LogDebug("Executing command: {Command}", command);

    var result = await ExecuteInternalAsync(command, input, cancellationToken);

    if (isSensitive)
    {
      if (!result.IsSuccess)
        _logger.LogError("Sensitive command failed with exit code {ExitCode}", result.ExitCode);
    }
    else if (!result.IsSuccess)
    {
      _logger.LogError("Command failed with exit code {ExitCode}: {Error}", result.ExitCode, result.StandardError);
    }
    else
    {
      _logger.LogDebug("Command succeeded, output: {Output}", result.StandardOutput);
    }
    return result;
  }

  public async Task<List<T>?> ExecuteAndParseRawAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(
    string command,
    string linePattern,
    CancellationToken cancellationToken = default) where T : new()
  {
    var result = await ExecuteRawAsync(command, cancellationToken: cancellationToken);
    return result.IsSuccess ? CommandParserHelper.ParseLines<T>(result.StandardOutput, linePattern) : null;
  }

  public async Task<List<T>?> ExecuteAndParseRawAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(
    string command,
    Func<string, T?> lineParser,
    CancellationToken cancellationToken = default)
  {
    var result = await ExecuteRawAsync(command, cancellationToken: cancellationToken);
    return result.IsSuccess ? CommandParserHelper.ParseLines(result.StandardOutput, lineParser) : null;
  }

  public async Task<T?> ExecuteAndParseSingleRawAsync<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(
    string command,
    string pattern,
    CancellationToken cancellationToken = default) where T : new()
  {
    var result = await ExecuteRawAsync(command, cancellationToken: cancellationToken);
    return result.IsSuccess ? CommandParserHelper.ParseSingle<T>(result.StandardOutput, pattern) : default;
  }

  public async Task<List<Dictionary<string, string>>?> ExecuteAndParseToDictionaryRawAsync(
    string command,
    string linePattern,
    CancellationToken cancellationToken = default)
  {
    var result = await ExecuteRawAsync(command, cancellationToken: cancellationToken);
    return result.IsSuccess ? CommandParserHelper.ParseLinesToDictionary(result.StandardOutput, linePattern) : null;
  }
}
