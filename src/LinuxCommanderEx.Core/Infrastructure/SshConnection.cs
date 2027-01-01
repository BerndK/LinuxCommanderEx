using LinuxCommanderEx.Core.Configuration;
using Renci.SshNet;

namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// Settings for all types of SSH connections
/// </summary>
internal static class SshConnection
{
  /// <exception cref="InvalidOperationException">There is neither a private key nor a password</exception>
  public static ConnectionInfo CreateInfo(RemoteSystemConfig config)
  {
    if (!string.IsNullOrEmpty(config.PrivateKeyPath))
      return new ConnectionInfo(config.Host, config.Port, config.Username,
        new PrivateKeyAuthenticationMethod(config.Username, new PrivateKeyFile(UserPath.Resolve(config.PrivateKeyPath))));

    if (!string.IsNullOrEmpty(config.Password))
      return new ConnectionInfo(config.Host, config.Port, config.Username,
        new PasswordAuthenticationMethod(config.Username, config.Password));

    throw new InvalidOperationException("SSH configuration must include either a private key or password");
  }
}
