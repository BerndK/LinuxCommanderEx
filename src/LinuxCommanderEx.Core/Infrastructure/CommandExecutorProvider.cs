using LinuxCommanderEx.Core.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Renci.SshNet;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Tasks;

namespace LinuxCommanderEx.Core.Infrastructure
{
  /// <summary>
  /// Tests whether the managed system still accepts connections
  /// </summary>
  public interface IConnectionTester
  {
    /// <summary>Whether the system is managed via SSH</summary>
    bool IsRemote { get; }

    /// <summary>
    /// Opens an additional connection with the current credentials
    /// </summary>
    /// <param name="port">The port to use, or null for the current one</param>
    /// <param name="cancellationToken">Cancels the test</param>
    /// <returns>An error message, or null if it works</returns>
    Task<string?> TestAsync(int? port, CancellationToken cancellationToken = default);

    /// <summary>
    /// Uses another port for the next connections, until the application ends
    /// </summary>
    void ChangePort(int port);
  }

  /// <summary>
  /// A system that can be managed
  /// </summary>
  /// <param name="DisplayText">Text that identifies the system</param>
  /// <param name="Host">The host name or address, or null for the local system</param>
  public record ManagedSystem(string DisplayText, string? Host)
  {
    public static ManagedSystem Local { get; } = new($"Local {Environment.MachineName}", null);

    /// <summary>
    /// Only Linux can be managed locally
    /// </summary>
    public static bool IsLocalSupported => OperatingSystem.IsLinux();

    public static ManagedSystem FromConfig(RemoteSystemConfig config) => new(config.GetDisplayText(), config.Host);

    /// <summary>
    /// The color to display the system
    /// </summary>
    public HostColor Color => Host is null ? HostColor.Local : HostColor.FromHost(Host);
  }

  /// <summary>
  /// Creates the executor for the managed system and owns it: it closes the connection when another system is selected
  /// and at the end of the application. Services share the executor and must not dispose it.
  /// </summary>
  public class CommandExecutorProvider : IConnectionTester, IDisposable
  {
    private readonly IServiceProvider serviceProvider;
    private CommandExecutorBase commandExecutor;
    private RemoteSystemConfig? remoteConfig;

    public CommandExecutorProvider(IServiceProvider serviceProvider)
    {
      this.serviceProvider = serviceProvider;
      Clear(); //default to NullCommandExecutor
    }

    public ICommandExecutor Get => this.commandExecutor;

    /// <summary>
    /// The managed system, or null if none was selected yet
    /// </summary>
    public ManagedSystem? CurrentSystem { get; private set; }

    /// <summary>
    /// A copy of the configuration of the managed system, or null if it is not a remote one. It may not be saved.
    /// </summary>
    public RemoteSystemConfig? CurrentRemoteConfig => this.remoteConfig is { } config ? Copy(config, config.Port) : null;

    /// <summary>
    /// Raised after another system was selected
    /// </summary>
    public event EventHandler? SystemChanged;

    public void UseLocal()
    {
      var logger = serviceProvider.GetRequiredService<ILogger<LocalCommandExecutor>>();
      Use(new LocalCommandExecutor(logger), null, ManagedSystem.Local);
    }

    /// <summary>
    /// Uses a remote system. The connection is opened for the first command.
    /// </summary>
    public void UseSsh(RemoteSystemConfig remoteSystemConfig)
    {
      var (executor, config) = CreateSsh(remoteSystemConfig);
      Use(executor, config, ManagedSystem.FromConfig(config));
    }

    /// <summary>
    /// Connects to a remote system and uses it then. If this fails or is cancelled, the current system is still used.
    /// </summary>
    public async Task UseSshAsync(RemoteSystemConfig remoteSystemConfig, CancellationToken cancellationToken = default)
    {
      var (executor, config) = CreateSsh(remoteSystemConfig);
      try
      {
        // Parts of the connection setup block the thread and cannot be cancelled
        await Task.Run(() => executor.ConnectAsync(cancellationToken), cancellationToken).WaitAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
      }
      catch
      {
        executor.Dispose();
        throw;
      }

      Use(executor, config, ManagedSystem.FromConfig(config));
    }

    /// <summary>
    /// Creates an additional executor for any remote system, without changing the managed one. The caller must dispose it.
    /// It never asks the user: a server with an unknown host key is refused.
    /// </summary>
    public CommandExecutorBase CreateSeparate(RemoteSystemConfig config) =>
      new SshCommandExecutor(serviceProvider.GetRequiredService<ILogger<SshCommandExecutor>>(), Copy(config, config.Port),
        new HostKeyVerifier(serviceProvider.GetRequiredService<KnownHostsFile>(), new RefusingConfirmation(),
          serviceProvider.GetRequiredService<ILogger<HostKeyVerifier>>()));

    /// <summary>
    /// Creates an additional executor for the local system. The caller must dispose it.
    /// </summary>
    public CommandExecutorBase CreateSeparateLocal() =>
      new LocalCommandExecutor(serviceProvider.GetRequiredService<ILogger<LocalCommandExecutor>>());

    /// <summary>
    /// Opens an interactive shell on the connection to the managed system
    /// </summary>
    /// <returns>The shell, or null if the managed system is not a remote one</returns>
    public async Task<ShellStream?> OpenShellAsync(string terminal, int columns, int rows, CancellationToken cancellationToken = default) =>
      this.commandExecutor is SshCommandExecutor executor
        ? await executor.OpenShellAsync(terminal, columns, rows, cancellationToken)
        : null;

    private sealed class RefusingConfirmation : IHostKeyConfirmation
    {
      public Task<bool> ConfirmAsync(RemoteSystemConfig config, HostKey key, CancellationToken cancellationToken) => Task.FromResult(false);
    }

    private (SshCommandExecutor Executor, RemoteSystemConfig Config) CreateSsh(RemoteSystemConfig remoteSystemConfig)
    {
      var logger = serviceProvider.GetRequiredService<ILogger<SshCommandExecutor>>();
      // A copy, so that ChangePort does not change the saved system
      var config = Copy(remoteSystemConfig, remoteSystemConfig.Port);
      return (new SshCommandExecutor(logger, config, serviceProvider.GetRequiredService<HostKeyVerifier>()), config);
    }

    public bool IsRemote => this.remoteConfig is not null;

    public async Task<string?> TestAsync(int? port, CancellationToken cancellationToken = default)
    {
      if (this.remoteConfig is not { } config) return null;

      using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
      timeout.CancelAfter(TimeSpan.FromSeconds(10));
      using var executor = new SshCommandExecutor(serviceProvider.GetRequiredService<ILogger<SshCommandExecutor>>(), Copy(config, port ?? config.Port),
        serviceProvider.GetRequiredService<HostKeyVerifier>());
      try
      {
        await executor.ExecuteOrThrowAsync("true", "The test command failed", cancellationToken: timeout.Token).WaitAsync(timeout.Token);
        return null;
      }
      catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
      {
        return "The server did not respond within 10 seconds.";
      }
      catch (Exception ex) when (ex is not OperationCanceledException)
      {
        return ex.Message;
      }
    }

    public void ChangePort(int port)
    {
      if (this.remoteConfig is not null)
        this.remoteConfig.Port = port;
    }

    private static RemoteSystemConfig Copy(RemoteSystemConfig config, int port) => new()
    {
      Name = config.Name,
      Host = config.Host,
      Username = config.Username,
      Port = port,
      PrivateKeyPath = config.PrivateKeyPath,
      Password = config.Password,
      HostKey = config.HostKey
    };

    public void UseTestData(Dictionary<string, string> testData)
    {
      var logger = serviceProvider.GetRequiredService<ILogger<TestDataCommandExecutor>>();
      Use(new TestDataCommandExecutor(logger, testData), null, new ManagedSystem("Test data", "Test data"));
    }

    [MemberNotNull(nameof(commandExecutor))]
    public void Clear()
    {
      var logger = serviceProvider.GetRequiredService<ILogger<NullCommandExecutor>>();
      Use(new NullCommandExecutor(logger), null, null);
    }

    public void Dispose() => this.commandExecutor.Dispose();

    [MemberNotNull(nameof(commandExecutor))]
    private void Use(CommandExecutorBase newExecutor, RemoteSystemConfig? newConfig, ManagedSystem? newSystem)
    {
      // A view that was closed may still be completing a change
      this.commandExecutor?.CloseWhenIdle();
      this.commandExecutor = newExecutor;
      this.remoteConfig = newConfig;
      this.CurrentSystem = newSystem;
      SystemChanged?.Invoke(this, EventArgs.Empty);
    }
  }
}
