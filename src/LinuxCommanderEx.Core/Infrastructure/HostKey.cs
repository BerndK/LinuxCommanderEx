using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using LinuxCommanderEx.Core.Configuration;
using LinuxCommanderEx.Core.Features.SshManagement;

namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// The key that identifies an SSH server
/// </summary>
/// <param name="Type">Type of the key, e.g. ssh-ed25519</param>
/// <param name="Data">The public key, encoded with Base64</param>
public partial record HostKey(string Type, string Data)
{
  /// <summary>
  /// SHA256 fingerprint in the format of ssh-keygen, e.g. SHA256:+DiY...
  /// </summary>
  public string Fingerprint => "SHA256:" + Convert.ToBase64String(SHA256.HashData(Convert.FromBase64String(Data))).TrimEnd('=');

  /// <summary>
  /// Creates a key from the data that a server sends. They start with the length and the name of the type, which may differ
  /// from the name of the algorithm: rsa-sha2-512 uses a key of the type ssh-rsa.
  /// </summary>
  public static HostKey FromData(byte[] data)
  {
    var length = BinaryPrimitives.ReadInt32BigEndian(data);
    return new HostKey(Encoding.ASCII.GetString(data, 4, length), Convert.ToBase64String(data));
  }

  [GeneratedRegex(@"(?<![A-Za-z0-9])SHA256:[A-Za-z0-9+/]{43}(?![A-Za-z0-9+/])")]
  private static partial Regex FingerprintRegex();

  /// <summary>
  /// Returns the fingerprint of a public key, or the one in a text, e.g. in the output of ssh-keygen -l
  /// </summary>
  /// <returns>The fingerprint, or null if there is none</returns>
  public static string? ParseFingerprint(string text)
  {
    if (AuthorizedKeysEditor.Parse(text) is [var key, ..])
      return key.Fingerprint;

    return FingerprintRegex().Match(text) is { Success: true } match ? match.Value : null;
  }
}

/// <summary>
/// The connection was refused, because the server could not be identified by its host key
/// </summary>
public class HostKeyException(string message) : Exception(message);

/// <summary>
/// Asks the user whether an unknown host key belongs to the expected server
/// </summary>
public interface IHostKeyConfirmation
{
  /// <remarks>May be called on any thread</remarks>
  Task<bool> ConfirmAsync(RemoteSystemConfig config, HostKey key, CancellationToken cancellationToken);
}
