using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace LinuxCommanderEx.Core.Infrastructure;

/// <summary>
/// A key in the known_hosts file
/// </summary>
/// <param name="Key">The key</param>
/// <param name="IsRevoked">Whether the key must never be accepted</param>
public record KnownHostKey(HostKey Key, bool IsRevoked);

/// <summary>
/// The file in which OpenSSH stores the keys of known servers, see "man sshd". Existing lines are never changed.
/// </summary>
/// <param name="path">Path of the file. It does not have to exist.</param>
public class KnownHostsFile(string path)
{
  /// <summary>The file of the user, which the ssh command uses, too</summary>
  public static string DefaultPath =>
    System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh", "known_hosts");

  public string Path => path;

  /// <summary>
  /// Returns the name of a server in the file. It contains the port only if it is not the default one.
  /// </summary>
  public static string GetHostName(string host, int port)
  {
    var name = host.Trim().ToLowerInvariant();
    return port == 22 ? name : $"[{name}]:{port}";
  }

  /// <summary>
  /// Finds all keys of a server. Certificate authorities are ignored, because certificates are not supported.
  /// </summary>
  public IReadOnlyList<KnownHostKey> Find(string host, int port)
  {
    if (!File.Exists(path)) return [];

    var hostName = GetHostName(host, port);
    return File.ReadLines(path).Select(line => ParseLine(line, hostName)).OfType<KnownHostKey>().ToList();
  }

  /// <summary>
  /// Appends the key of a server
  /// </summary>
  public void Add(string host, int port, HostKey key)
  {
    var hostName = GetHostName(host, port);
    if (hostName.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is ',' or '*' or '?' or '!' or '|' or '#' or '@'))
      throw new ArgumentException($"'{host}' is not a valid host name.");

    var folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!;
    var options = new FileStreamOptions { Mode = FileMode.OpenOrCreate, Access = FileAccess.ReadWrite, Share = FileShare.Read };
    if (OperatingSystem.IsWindows())
    {
      Directory.CreateDirectory(folder);
    }
    else
    {
      // Only used for a new folder and a new file
      Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
      options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    }

    using var stream = new FileStream(path, options);
    var line = $"{hostName} {key.Type} {key.Data}\n";
    if (stream.Length > 0)
    {
      stream.Seek(-1, SeekOrigin.End);
      if (stream.ReadByte() != '\n')
        line = "\n" + line;
    }

    stream.Seek(0, SeekOrigin.End);
    stream.Write(Encoding.UTF8.GetBytes(line));
  }

  private static KnownHostKey? ParseLine(string line, string hostName)
  {
    var fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    if (fields.Length == 0 || fields[0].StartsWith('#')) return null;

    var isRevoked = fields[0] == "@revoked";
    if (isRevoked)
      fields = fields[1..];
    else if (fields[0].StartsWith('@'))
      return null;

    if (fields.Length < 3 || !IsMatch(fields[0], hostName) || !Convert.TryFromBase64String(fields[2], new byte[fields[2].Length], out _))
      return null;

    return new KnownHostKey(new HostKey(fields[1], fields[2]), isRevoked);
  }

  private static bool IsMatch(string hosts, string hostName)
  {
    if (hosts.StartsWith('|'))
      return IsHashMatch(hosts, hostName);

    var isMatch = false;
    foreach (var pattern in hosts.Split(',', StringSplitOptions.RemoveEmptyEntries))
    {
      var isNegated = pattern.StartsWith('!');
      var regex = "^" + Regex.Escape(isNegated ? pattern[1..] : pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$";
      if (!Regex.IsMatch(hostName, regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) continue;
      if (isNegated) return false; // regardless of the other patterns

      isMatch = true;
    }

    return isMatch;
  }

  /// <summary>
  /// Checks a hidden name: |1|salt|hash
  /// </summary>
  private static bool IsHashMatch(string hosts, string hostName)
  {
    if (hosts.Split('|') is not ["", "1", var salt, var hash]) return false;

    try
    {
      return HMACSHA1.HashData(Convert.FromBase64String(salt), Encoding.UTF8.GetBytes(hostName))
        .AsSpan().SequenceEqual(Convert.FromBase64String(hash));
    }
    catch (FormatException)
    {
      return false;
    }
  }
}
