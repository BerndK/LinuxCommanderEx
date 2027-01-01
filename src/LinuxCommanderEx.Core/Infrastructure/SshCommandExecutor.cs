using System.Text;
using Microsoft.Extensions.Logging;
using Renci.SshNet;
using LinuxCommanderEx.Core.Configuration;

namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// Executes commands on a remote system via SSH. The connection is opened for the first command and is open until
/// <see cref="CommandExecutorBase.Dispose()"/> or <see cref="CloseWhenIdle"/> is called.
/// </summary>
public class SshCommandExecutor : CommandExecutorBase
{
  private readonly ILogger<SshCommandExecutor> _logger;
  private readonly RemoteSystemConfig _config;
  private readonly HostKeyVerifier _hostKeyVerifier;
  private SshClient? _sshClient;
  private readonly Lock lockObj = new Lock();
  private int _runningCommands;
  private bool _isClosing;
  private bool _isDisposed;
  private string? _hostKeyError;

  private readonly SemaphoreSlim _semaphore = new SemaphoreSlim(1, 1);

  public SshCommandExecutor(ILogger<SshCommandExecutor> logger, RemoteSystemConfig config, HostKeyVerifier hostKeyVerifier) : base(logger)
  {
    _logger = logger;
    _config = config;
    _hostKeyVerifier = hostKeyVerifier;
  }

  protected override async Task<CommandResult> ExecuteInternalAsync(string command, string? standardInput, CancellationToken cancellationToken)
  {
    lock (lockObj)
    {
      ObjectDisposedException.ThrowIf(_isDisposed, this);
      _runningCommands++;
    }

    try
    {
      return await ExecuteOnClientAsync(command, standardInput, cancellationToken).ConfigureAwait(false);
    }
    finally
    {
      lock (lockObj)
      {
        _runningCommands--;
        if (_isClosing && _runningCommands == 0)
          Close();
      }
    }
  }

  /// <summary>
  /// Opens the connection now instead of for the first command
  /// </summary>
  public Task ConnectAsync(CancellationToken cancellationToken) => EnsureConnectedAsync(cancellationToken);

  /// <summary>
  /// Opens an interactive shell on the existing connection, so that the user does not have to log in again
  /// </summary>
  /// <param name="terminal">Type of the terminal, e.g. xterm-256color</param>
  /// <param name="columns">Width of the terminal</param>
  /// <param name="rows">Height of the terminal</param>
  /// <param name="cancellationToken">Cancels opening the connection</param>
  public async Task<ShellStream> OpenShellAsync(string terminal, int columns, int rows, CancellationToken cancellationToken = default)
  {
    await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);
    var client = _sshClient ?? throw new InvalidOperationException("SSH connection failed");
    return client.CreateShellStream(terminal, (uint)columns, (uint)rows, 0, 0, 65536);
  }

  private async Task<CommandResult> ExecuteOnClientAsync(string command, string? standardInput, CancellationToken cancellationToken)
  {
    await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false);

    var sshClient = _sshClient;
    if (sshClient == null || !sshClient.IsConnected)
    {
      _logger.LogError("SSH client is not connected");
      return CommandResult.ErrorResult("SSH connection failed");
    }

    var sshCommand = sshClient.CreateCommand(command);
    if (standardInput is null)
    {
      // Execute() would block a thread until the command ends, and many parallel commands would wait for free threads.
      // Task.Run is still needed because opening the channel blocks. A running command is not aborted.
      await Task.Run(() => sshCommand.ExecuteAsync(CancellationToken.None), cancellationToken).ConfigureAwait(false);
    }
    else
    {
      var executeTask = sshCommand.ExecuteAsync(cancellationToken);
      // Disposing the stream signals the end of the input
      await using (var inputStream = sshCommand.CreateInputStream())
        await inputStream.WriteAsync(Encoding.UTF8.GetBytes(standardInput), cancellationToken).ConfigureAwait(false);
      await executeTask.ConfigureAwait(false);
    }

    var result = new CommandResult
    {
      ExitCode = sshCommand.ExitStatus ?? -1,
      StandardOutput = sshCommand.Result,
      StandardError = sshCommand.Error
    };

    return result;
  }

  //public async Task<List<T>> ExecuteAndParseAsync<T>(
  //  string command,
  //  string linePattern,
  //  CancellationToken cancellationToken = default) where T : new()
  //{
  //  var result = await ExecuteAsync(command, cancellationToken);
  //  if (!result.IsSuccess)
  //  {
  //    _logger.LogWarning("SSH command failed: {Error}", result.StandardError);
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
  //    _logger.LogWarning("SSH command failed: {Error}", result.StandardError);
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
  //    _logger.LogWarning("SSH command failed: {Error}", result.StandardError);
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
  //    _logger.LogWarning("SSH command failed: {Error}", result.StandardError);
  //    return new List<Dictionary<string, string>>();
  //  }

  //  return CommandParserHelper.ParseLinesToDictionary(result.StandardOutput, linePattern);
  //}

  /// <summary>
  /// Ensures SSH connection is established
  /// </summary>
  private async Task EnsureConnectedAsync(CancellationToken cancellationToken)
  {
    ////lock (this)
    //using (this.lockObj.EnterScope())
    //{
    //  if (_sshClient != null && _sshClient.IsConnected)
    //  {
    //    return;
    //  }

    //  ConnectAsync(cancellationToken).Wait();
    //}

    // Use semaphore to ensure only one connection attempt at a time (lock and await is not allowed)
    // ConfigureAwait(false) is required here: a UI SynchronizationContext may run the waiters' continuations
    // inline inside Release(). They would then call Release() re-entrantly, which corrupts the semaphore count
    // and makes the next WaitAsync() wait forever.
    await _semaphore.WaitAsync(cancellationToken).ConfigureAwait(false); // Asynchronously wait for access
    try
    {
      if (_sshClient != null && _sshClient.IsConnected)
      {
        return;
      }

      // Do not ask the user again for each of the waiting commands
      if (_hostKeyError is not null)
        throw new HostKeyException(_hostKeyError);

      try
      {
        await OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
      }
      catch (HostKeyException ex)
      {
        _hostKeyError = ex.Message;
        throw;
      }
    }
    finally
    {
      _semaphore.Release(); // Always release in a finally block
    }
  }

  /// <summary>
  /// Establishes SSH connection
  /// </summary>
  private async Task OpenConnectionAsync(CancellationToken cancellationToken)
  {
      _logger.LogInformation("Connecting to SSH server {Host}:{Port}", _config.Host, _config.Port);

      var sshClient = new SshClient(SshConnection.CreateInfo(_config));
      lock (lockObj)
      {
        if (_isDisposed)
        {
          sshClient.Dispose();
          throw new ObjectDisposedException(nameof(SshCommandExecutor));
        }

        Close(); // an old connection that was lost
        _sshClient = sshClient;
      }
      await _hostKeyVerifier.ConnectAsync(sshClient, _config, cancellationToken).ConfigureAwait(false);

      _logger.LogInformation("SSH connection established");
  }

  /// <remarks>Another command opens the connection again until it has ended</remarks>
  /// <inheritdoc />
  public override void CloseWhenIdle()
  {
    lock (lockObj)
    {
      _isClosing = true;
      if (_runningCommands == 0)
        Close();
    }
  }

  /// <inheritdoc />
  protected override void Dispose(bool disposing)
  {
    if (disposing)
    {
      lock (lockObj)
      {
        _isDisposed = true;
        Close();
      }
    }

    base.Dispose(disposing);
  }

  private void Close()
  {
    if (_sshClient is null) return;

    _logger.LogInformation("Closing the connection to SSH server {Host}:{Port}", _config.Host, _config.Port);
    _sshClient.Dispose();
    _sshClient = null;
  }
}
