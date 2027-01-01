using LinuxCommanderEx.Core.Configuration;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;

namespace LinuxCommanderEx.Core.Features.FileBrowser;

/// <summary>
/// A system whose files can be shown
/// </summary>
/// <param name="System">The system</param>
/// <param name="Config">The connection, or null for the local system</param>
public record FileSystemSource(ManagedSystem System, RemoteSystemConfig? Config);

/// <summary>
/// Creates the access to the files of the local and all configured remote systems
/// </summary>
public class FileSystemFactory(CommandExecutorProvider executorProvider, RemoteSystemConfigService configService,
  HostKeyVerifier hostKeyVerifier, ILoggerFactory loggerFactory)
{
  /// <summary>
  /// The system that runs the application. Unlike in the other views, it may also be Windows.
  /// </summary>
  public static FileSystemSource Local { get; } = new(ManagedSystem.Local, null);

  /// <summary>
  /// The managed system, or the local one if none is selected
  /// </summary>
  public FileSystemSource GetCurrent() =>
    executorProvider.CurrentRemoteConfig is { } config ? new FileSystemSource(ManagedSystem.FromConfig(config), config) : Local;

  /// <summary>
  /// Returns the local system and all remote ones. The managed system may be missing in the configuration.
  /// </summary>
  public IReadOnlyList<FileSystemSource> GetAll()
  {
    var sources = configService.LoadAll().Select(c => new FileSystemSource(ManagedSystem.FromConfig(c), c)).ToList();
    var current = GetCurrent();
    if (current.Config is not null && sources.All(s => s.System != current.System))
      sources.Insert(0, current);
    return [Local, .. sources];
  }

  /// <summary>
  /// Creates a file system. The caller must dispose it, which closes its connection.
  /// </summary>
  public IFileSystem Create(FileSystemSource source)
  {
    if (source.Config is { } config)
      return new SftpFileSystem(config, loggerFactory.CreateLogger<SftpFileSystem>(), loggerFactory.CreateLogger<SshCommandExecutor>(),
        hostKeyVerifier);

    return new LocalFileSystem(OperatingSystem.IsLinux()
      ? new UnixFileReader(new LocalCommandExecutor(loggerFactory.CreateLogger<LocalCommandExecutor>()))
      : null);
  }
}
