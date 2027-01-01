namespace LinuxCommanderEx.Core.Configuration;

/// <summary>
/// Remote system configuration
/// </summary>
public class RemoteSystemConfig
{
  /// <summary>
  /// Gets or sets the name associated with the connection
  /// </summary>
  public string Name { get; set; } = string.Empty;


  /// <summary>
  /// Remote system host identifier
  /// </summary>
  public string Host { get; set; } = string.Empty;

  /// <summary>
  /// SSH username
  /// </summary>
  public string Username { get; set; } = string.Empty;

  /// <summary>
  /// SSH port
  /// </summary>
  public int Port { get; set; } = 22;

  /// <summary>
  /// SSH private key path
  /// </summary>
  public string? PrivateKeyPath { get; set; }

  /// <summary>
  /// SSH password (if not using key)
  /// </summary>
  public string? Password { get; set; }

  /// <summary>
  /// SHA256 fingerprint of the server's host key, or its public key. If set, only this key is accepted. Otherwise the
  /// known_hosts file is used, and the user has to confirm the key of an unknown server.
  /// </summary>
  public string? HostKey { get; set; }

  /// <summary>
  /// Returns the text that identifies the system in the user interface: name, user and host.
  /// This is a method, because properties are saved in the configuration file.
  /// </summary>
  public string GetDisplayText()
  {
    var account = $"{Username}@{Host}";
    return string.IsNullOrWhiteSpace(Name) ? account : $"{Name} {account}";
  }

  /// <summary>
  /// Returns a copy with another name
  /// </summary>
  public RemoteSystemConfig CopyWithName(string name)
  {
    var copy = (RemoteSystemConfig)MemberwiseClone();
    copy.Name = name;
    return copy;
  }
}

/// <summary>
/// Container for multiple remote systems
/// </summary>
public class RemoteSystemsConfig
{
  /// <summary>
  /// List of configured remote systems
  /// </summary>
  public List<RemoteSystemConfig> RemoteSystems { get; set; } = new();
}
