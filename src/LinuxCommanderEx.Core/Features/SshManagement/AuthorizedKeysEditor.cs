using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace LinuxCommanderEx.Core.Features.SshManagement;

/// <summary>
/// Reads and changes the keys in the text of an authorized_keys file. All other lines are kept as they are.
/// </summary>
public static partial class AuthorizedKeysEditor
{
  // The options may contain spaces within quotes
  [GeneratedRegex("""^\s*(?:(?<options>(?:[^\s"]|"(?:[^"\\]|\\.)*")+)\s+)?(?<type>(?:ssh|ecdsa|sk-ssh|sk-ecdsa)-[A-Za-z0-9@.-]+)\s+(?<key>[A-Za-z0-9+/]+=*)(?:\s+(?<comment>.*?))?\s*$""")]
  private static partial Regex KeyRegex();

  /// <summary>
  /// Finds all valid keys
  /// </summary>
  public static List<AuthorizedKey> Parse(string content) =>
    content.Split('\n').Select((line, index) => ParseLine(line, index)).OfType<AuthorizedKey>().ToList();

  /// <summary>
  /// Appends a key
  /// </summary>
  /// <exception cref="ArgumentException">It is not a valid public key, or it is already in the file</exception>
  public static string Add(string content, string line)
  {
    if (line.Contains("PRIVATE KEY"))
      throw new ArgumentException("This is a private key. Never copy it to a server; use the .pub file instead.");
    if (line.Trim().Contains('\n') || ParseLine(line, 0) is not { } key)
      throw new ArgumentException("This is not a public key. Paste the line of a .pub file, e.g. ssh-ed25519 AAAA... name");
    if (Parse(content).Any(k => k.Fingerprint == key.Fingerprint))
      throw new ArgumentException("The user already has this key.");

    if (content.Length > 0 && !content.EndsWith('\n'))
      content += "\n";
    return $"{content}{line.Trim()}\n";
  }

  /// <summary>
  /// Removes a key
  /// </summary>
  public static string Delete(string content, AuthorizedKey key)
  {
    var lines = content.Split('\n').ToList();
    if (key.LineIndex >= lines.Count || lines[key.LineIndex] != key.RawLine)
      throw new InvalidOperationException("The keys were changed in the meantime. Refresh and try again.");

    lines.RemoveAt(key.LineIndex);
    return string.Join('\n', lines);
  }

  private static AuthorizedKey? ParseLine(string line, int index)
  {
    if (line.TrimStart().StartsWith('#')) return null;

    var match = KeyRegex().Match(line);
    if (!match.Success) return null;

    var type = match.Groups["type"].Value;
    byte[] data;
    try
    {
      data = Convert.FromBase64String(match.Groups["key"].Value);
    }
    catch (FormatException)
    {
      return null;
    }

    // The data starts with the length and the name of the type
    if (data.Length < 4 || BinaryPrimitives.ReadUInt32BigEndian(data) is var length && (length > data.Length - 4
          || Encoding.ASCII.GetString(data, 4, (int)length) != type))
      return null;

    var fingerprint = "SHA256:" + Convert.ToBase64String(SHA256.HashData(data)).TrimEnd('=');
    return new AuthorizedKey(type, fingerprint, match.Groups["comment"].Value, match.Groups["options"].Value, index, line);
  }
}
