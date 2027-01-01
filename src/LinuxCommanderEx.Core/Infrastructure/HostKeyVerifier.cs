using LinuxCommanderEx.Core.Configuration;
using Microsoft.Extensions.Logging;
using Renci.SshNet;

namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// Opens SSH connections, but only to servers with a trusted host key: the one in the configuration of the system, or else one
/// in the known_hosts file. The user has to confirm the key of an unknown server, which is added to this file then.
/// </summary>
public class HostKeyVerifier(KnownHostsFile knownHosts, IHostKeyConfirmation confirmation, ILogger<HostKeyVerifier> logger)
{
  // Only one question at a time, and also only one for parallel connections to the same server
  private readonly SemaphoreSlim _confirmSemaphore = new(1, 1);

  // Confirmed keys that could not be stored. They are valid until the application ends.
  private readonly List<(string HostName, HostKey Key)> _unsavedKeys = [];

  /// <summary>
  /// Connects a new client
  /// </summary>
  /// <param name="client">The client, which was not connected before</param>
  /// <param name="config">The remote system</param>
  /// <param name="cancellationToken">Cancels the connection and the question</param>
  /// <exception cref="HostKeyException">The host key is not trusted. No credentials were sent.</exception>
  public async Task ConnectAsync(BaseClient client, RemoteSystemConfig config, CancellationToken cancellationToken)
  {
    var configuredFingerprint = GetConfiguredFingerprint(config);
    var knownKeys = configuredFingerprint is null ? FindKnownKeys(config) : [];
    HashSet<string> trustedFingerprints = configuredFingerprint is not null
      ? [configuredFingerprint]
      : GetTrustedFingerprints(knownKeys);
    HostKey? refusedKey = null;

    SelectAlgorithms(client.ConnectionInfo, knownKeys);

    // Also raised when the keys are exchanged again during the connection
    client.HostKeyReceived += (_, e) =>
    {
      var key = HostKey.FromData(e.HostKey);
      e.CanTrust = trustedFingerprints.Contains(key.Fingerprint);
      if (!e.CanTrust)
        refusedKey = key;
    };

    if (await TryConnectAsync().ConfigureAwait(false) is not { } receivedKey) return;

    ThrowIfRevoked(config, knownKeys, receivedKey);
    if (trustedFingerprints.Count == 0)
    {
      // The event cannot wait for the user, because the connection would time out. So connect again after the question.
      await ConfirmAsync(config, receivedKey, cancellationToken).ConfigureAwait(false);
      trustedFingerprints = [receivedKey.Fingerprint];
      if (await TryConnectAsync().ConfigureAwait(false) is not { } otherKey) return;

      receivedKey = otherKey;
    }

    ThrowUnexpectedKey(config, trustedFingerprints, receivedKey, isConfigured: configuredFingerprint is not null);
    return;

    // Returns the refused key, or null if connected
    async Task<HostKey?> TryConnectAsync()
    {
      refusedKey = null;
      try
      {
        await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
        return null;
      }
      catch (Exception ex) when (ex is not OperationCanceledException && refusedKey is not null)
      {
        return refusedKey;
      }
    }
  }

  private static string? GetConfiguredFingerprint(RemoteSystemConfig config)
  {
    if (string.IsNullOrWhiteSpace(config.HostKey)) return null;

    // Never treat an invalid value as an unknown key: the user wants it to be checked
    return HostKey.ParseFingerprint(config.HostKey)
      ?? throw new HostKeyException($"The stored host key of {GetAddress(config)} is invalid. Correct or clear it in Settings > Remote System.");
  }

  private List<KnownHostKey> FindKnownKeys(RemoteSystemConfig config)
  {
    var hostName = KnownHostsFile.GetHostName(config.Host, config.Port);
    lock (_unsavedKeys)
    {
      try
      {
        return [.. knownHosts.Find(config.Host, config.Port),
          .. _unsavedKeys.Where(k => k.HostName == hostName).Select(k => new KnownHostKey(k.Key, false))];
      }
      catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
      {
        // Not the same as an unknown server: the file may contain another key
        logger.LogError(ex, "{Path} could not be read", knownHosts.Path);
        throw new HostKeyException($"The host key of {GetAddress(config)} could not be checked: {ex.Message}");
      }
    }
  }

  private static HashSet<string> GetTrustedFingerprints(List<KnownHostKey> knownKeys) =>
    knownKeys.Where(k => !k.IsRevoked && knownKeys.All(r => !r.IsRevoked || r.Key != k.Key)).Select(k => k.Key.Fingerprint).ToHashSet();

  /// <summary>
  /// A server can have several keys of different types, but only sends one of them. Prefers the known types like the ssh
  /// command, because another key would be refused. Certificates are not supported, so request the key itself.
  /// </summary>
  public static void SelectAlgorithms(ConnectionInfo info, IEnumerable<KnownHostKey> knownKeys)
  {
    var algorithms = info.HostKeyAlgorithms;
    foreach (var name in algorithms.Keys.Where(n => n.Contains("-cert-")).ToList())
      algorithms.Remove(name);

    var knownTypes = knownKeys.Where(k => !k.IsRevoked).Select(k => k.Key.Type).ToHashSet();
    var position = 0;
    foreach (var name in algorithms.Keys.Where(n => knownTypes.Contains(n.StartsWith("rsa-sha2-") ? "ssh-rsa" : n)).ToList())
      algorithms.SetPosition(name, position++);
  }

  private async Task ConfirmAsync(RemoteSystemConfig config, HostKey key, CancellationToken cancellationToken)
  {
    await _confirmSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
    try
    {
      // Another connection may have waited for the same question
      var knownKeys = FindKnownKeys(config);
      ThrowIfRevoked(config, knownKeys, key);
      var trustedFingerprints = GetTrustedFingerprints(knownKeys);
      if (trustedFingerprints.Contains(key.Fingerprint)) return;
      if (trustedFingerprints.Count > 0)
        ThrowUnexpectedKey(config, trustedFingerprints, key, isConfigured: false);

      if (!await confirmation.ConfirmAsync(config, key, cancellationToken).ConfigureAwait(false))
        throw new HostKeyException($"The host key of {GetAddress(config)} was not accepted. Connect again to confirm it.");

      logger.LogInformation("Host key of {Address} accepted: {Fingerprint} ({Type})", GetAddress(config), key.Fingerprint, key.Type);
      try
      {
        knownHosts.Add(config.Host, config.Port, key);
      }
      catch (Exception ex)
      {
        // The user is asked again after the next start
        logger.LogError(ex, "The host key of {Address} could not be added to {Path}", GetAddress(config), knownHosts.Path);
        lock (_unsavedKeys)
          _unsavedKeys.Add((KnownHostsFile.GetHostName(config.Host, config.Port), key));
      }
    }
    finally
    {
      _confirmSemaphore.Release();
    }
  }

  private void ThrowIfRevoked(RemoteSystemConfig config, List<KnownHostKey> knownKeys, HostKey key)
  {
    if (!knownKeys.Any(k => k.IsRevoked && k.Key == key)) return;

    logger.LogError("Host key of {Address} refused: {Fingerprint} is revoked", GetAddress(config), key.Fingerprint);
    throw new HostKeyException($"The host key of {GetAddress(config)} is marked as revoked in {knownHosts.Path}, so the connection was refused.");
  }

  private void ThrowUnexpectedKey(RemoteSystemConfig config, IEnumerable<string> trustedFingerprints, HostKey key, bool isConfigured)
  {
    var expected = string.Join(", ", trustedFingerprints);
    logger.LogError("Host key of {Address} refused: expected {Expected}, received {Received} ({Type})",
      GetAddress(config), expected, key.Fingerprint, key.Type);
    var solution = isConfigured
      ? "clear or replace the host key in Settings > Remote System."
      : $"remove the old key:\nssh-keygen -R \"{KnownHostsFile.GetHostName(config.Host, config.Port)}\"";
    throw new HostKeyException($"""
      The host key of {GetAddress(config)} is not the expected one. Another server may be pretending to be this one, so the connection was refused.

      Expected: {expected.Replace(", ", "\n")}
      Received: {key.Fingerprint}
      Key type: {key.Type}

      If you know the reason, e.g. a new installation, {solution}
      """.ReplaceLineEndings("\n"));
  }

  private static string GetAddress(RemoteSystemConfig config) => $"{config.Host}:{config.Port}";
}
