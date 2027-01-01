using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using LinuxCommanderEx.Core.Infrastructure;

namespace LinuxCommanderEx.Core.Features.Packages;

/// <summary>
/// The commands of a package manager and the parsers for their output
/// </summary>
internal abstract partial class PackageManager
{
  protected const char Separator = '|';

  private const string RpmListScript = "rpm -qa --qf '%{NAME}|%{VERSION}-%{RELEASE}|%{SIZE}|%{SUMMARY}\\n'";

  public static IReadOnlyList<PackageManager> All { get; } = [new AptManager(), new DnfManager(), new ZypperManager(), new PacmanManager()];

  /// <summary>Name of the command, which also identifies the package manager</summary>
  public abstract string Tool { get; }

  public abstract bool KnowsSecurity { get; }

  /// <summary>Whether single packages can be updated without breaking others</summary>
  public virtual bool CanUpdateSingle => true;

  /// <summary>Script that lists the updates</summary>
  public abstract string UpdatesScript { get; }
  public abstract IEnumerable<PackageUpdate> ParseUpdates(string output);

  /// <summary>Script that lists the installed packages</summary>
  public abstract string InstalledScript { get; }
  public abstract IEnumerable<Package> ParseInstalled(string output);

  public abstract string GetSearchScript(string text);

  /// <returns>The packages. Whether they are installed may be unknown.</returns>
  public abstract IEnumerable<Package> ParseSearch(string output);

  /// <summary>
  /// Returns the commands for a change
  /// </summary>
  /// <param name="action">What to do</param>
  /// <param name="packages">The quoted names, separated by spaces</param>
  /// <param name="isPreview">Whether to show only what would be done</param>
  public abstract string GetScript(PackageAction action, string packages, bool isPreview);

  /// <summary>Command that prints the names of the services to restart, or fails if this is not supported</summary>
  public abstract string RestartScript { get; }

  /// <summary>
  /// Names never start with a minus, so they cannot be taken for an option. Not all package managers support "--".
  /// </summary>
  public static bool IsValidName(string name) => NameRegex().IsMatch(name);

  [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9+._:@~-]*\z")]
  private static partial Regex NameRegex();

  private static IEnumerable<string[]> SplitFields(string output, int count) =>
    OutputSections.SplitLines(output).Select(l => l.Split(Separator, count)).Where(f => f.Length == count);

  private static IEnumerable<Package> ParseRpmList(string output) =>
    SplitFields(output, 4).Where(f => f[0] != "gpg-pubkey").Select(f => new Package(f[0], f[1], f[3], ParseSize(f[2], 1), true));

  private static long? ParseSize(string text, long unit) =>
    long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var size) ? size * unit : null;

  private sealed partial class AptManager : PackageManager
  {
    // Changed configuration files are kept, as nobody can answer a question
    private const string Command = "DEBIAN_FRONTEND=noninteractive NEEDRESTART_MODE=l apt-get -y -o Dpkg::Options::=--force-confdef -o Dpkg::Options::=--force-confold";

    [GeneratedRegex(@"^Inst (?<name>\S+) (?:\[(?<old>[^\]]*)\] )?\((?<new>\S+) (?<source>.*?)(?: \[[^\]]+\])?\)")]
    private static partial Regex UpdateRegex();

    public override string Tool => "apt-get";
    public override bool KnowsSecurity => true;
    public override string UpdatesScript => "apt-get -s -o Debug::NoLocking=1 dist-upgrade";
    public override string InstalledScript =>
      "dpkg-query -W -f='${db:Status-Abbrev}|${binary:Package}|${Version}|${Installed-Size}|${binary:Summary}\\n'";
    public override string RestartScript => "needrestart -b -r l 2> /dev/null | sed -n 's/^NEEDRESTART-SVC: *//p'";

    public override IEnumerable<PackageUpdate> ParseUpdates(string output) =>
      from line in OutputSections.SplitLines(output)
      let match = UpdateRegex().Match(line)
      where match.Success
      let source = match.Groups["source"].Value
      select new PackageUpdate(match.Groups["name"].Value, match.Groups["old"].Value, match.Groups["new"].Value, source,
        source.Contains("-security", StringComparison.OrdinalIgnoreCase));

    public override IEnumerable<Package> ParseInstalled(string output) =>
      SplitFields(output, 5).Where(f => f[0].StartsWith("ii") || f[0].StartsWith("hi"))
        .Select(f => new Package(f[1], f[2], f[4], ParseSize(f[3], 1024), true));

    public override string GetSearchScript(string text) =>
      $"apt-cache search -- {string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => ShellHelper.Quote(Regex.Escape(w))))}";

    public override IEnumerable<Package> ParseSearch(string output) =>
      OutputSections.SplitLines(output).Select(l => l.Split(" - ", 2)).Where(p => p.Length == 2)
        .Select(p => new Package(p[0], string.Empty, p[1], null, false));

    public override string GetScript(PackageAction action, string packages, bool isPreview)
    {
      var command = isPreview ? "apt-get -s -o Debug::NoLocking=1" : Command;
      return action switch
      {
        PackageAction.Refresh => "apt-get update",
        PackageAction.UpdateAll => $"{command} dist-upgrade",
        PackageAction.Install => $"{command} install -- {packages}",
        PackageAction.Remove => $"{command} remove -- {packages}",
        _ => $"{command} install --only-upgrade -- {packages}"
      };
    }
  }

  private sealed class DnfManager : PackageManager
  {
    public override string Tool => "dnf";
    public override bool KnowsSecurity => true;

    // dnf 5 does not add line breaks itself, and dnf 4 adds another one
    public override string UpdatesScript =>
      $$"""
        {{OutputSections.Start("updates")}}
        dnf -q repoquery --upgrades --latest-limit=1 --qf '%{name}|%{arch}|%{evr}|%{repoid}\n' || exit 1
        {{OutputSections.Start("security")}}
        dnf -q updateinfo list --security 2> /dev/null
        {{OutputSections.Start("installed")}}
        rpm -qa --qf '%{NAME}.%{ARCH}|%{VERSION}-%{RELEASE}\n'
        """;

    public override string InstalledScript => RpmListScript;
    public override string RestartScript => "dnf -q needs-restarting -s 2> /dev/null";

    public override IEnumerable<PackageUpdate> ParseUpdates(string output)
    {
      var sections = OutputSections.Parse(output);
      var security = sections.Get("security").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToHashSet();
      var installed = SplitFields(sections.Get("installed"), 2).ToLookup(f => f[0], f => f[1]);
      return SplitFields(sections.Get("updates"), 4).Select(f =>
      {
        var (name, architecture, version) = (f[0], f[1], f[2]);
        var shortVersion = version[(version.IndexOf(':') + 1)..]; // without the epoch
        return new PackageUpdate(name, installed[$"{name}.{architecture}"].LastOrDefault() ?? string.Empty, shortVersion, f[3],
          security.Contains($"{name}-{shortVersion}.{architecture}") || security.Contains($"{name}-{version}.{architecture}"));
      });
    }

    public override IEnumerable<Package> ParseInstalled(string output) => ParseRpmList(output);

    public override string GetSearchScript(string text) =>
      $"dnf -q repoquery --latest-limit=1 --qf '%{{name}}|%{{evr}}|%{{summary}}\\n' {ShellHelper.Quote($"*{EscapeWildcards(text)}*")}";

    public override IEnumerable<Package> ParseSearch(string output) =>
      SplitFields(output, 3).Select(f => new Package(f[0], f[1][(f[1].IndexOf(':') + 1)..], f[2], null, false));

    private static string EscapeWildcards(string text) => string.Concat(text.Trim().Select(c => "*?[]\\".Contains(c) ? $"\\{c}" : $"{c}"));

    public override string GetScript(PackageAction action, string packages, bool isPreview)
    {
      var command = isPreview ? "dnf --assumeno" : "dnf -y";
      return action switch
      {
        PackageAction.Refresh => "dnf makecache --refresh",
        PackageAction.UpdateAll => $"{command} upgrade",
        PackageAction.UpdateSecurity => $"{command} upgrade --security",
        PackageAction.Update => $"{command} upgrade {packages}",
        PackageAction.Install => $"{command} install {packages}",
        _ => $"{command} remove {packages}"
      };
    }
  }

  private sealed class ZypperManager : PackageManager
  {
    public override string Tool => "zypper";

    // Only patches are marked, not the packages in them
    public override bool KnowsSecurity => false;
    public override string UpdatesScript => "zypper --non-interactive --no-refresh --xmlout list-updates";
    public override string InstalledScript => RpmListScript;
    public override string RestartScript => "zypper --non-interactive ps -sss 2> /dev/null";

    public override IEnumerable<PackageUpdate> ParseUpdates(string output) =>
      ParseXml(output).Descendants("update").Where(u => (string?)u.Attribute("kind") is null or "package")
        .Select(u => new PackageUpdate(Get(u, "name"), Get(u, "edition-old"), Get(u, "edition"), (string?)u.Element("source")?.Attribute("alias") ?? string.Empty, false));

    public override IEnumerable<Package> ParseInstalled(string output) => ParseRpmList(output);

    // The exit code is 104 if nothing was found
    public override string GetSearchScript(string text) =>
      $"zypper --non-interactive --no-refresh --xmlout search --type package -- {ShellHelper.Quote(text.Trim())}; c=$?; [ $c = 104 ] || exit $c";

    public override IEnumerable<Package> ParseSearch(string output) =>
      ParseXml(output).Descendants("solvable").Select(s => new Package(Get(s, "name"), string.Empty, Get(s, "summary"), null, Get(s, "status") == "installed"));

    private static string Get(XElement element, string name) => (string?)element.Attribute(name) ?? string.Empty;

    private static XDocument ParseXml(string output)
    {
      var start = output.IndexOf('<');
      if (start < 0) return new XDocument();

      try
      {
        return XDocument.Parse(output[start..]);
      }
      catch (XmlException ex)
      {
        throw new InvalidOperationException($"The output of zypper is not valid: {ex.Message}");
      }
    }

    public override string GetScript(PackageAction action, string packages, bool isPreview)
    {
      var dryRun = isPreview ? " --dry-run" : string.Empty;
      return action switch
      {
        PackageAction.Refresh => "zypper --non-interactive refresh",
        // Rolling releases must be updated completely
        PackageAction.UpdateAll => $"c=update; if grep -qi tumbleweed /etc/os-release; then c=dist-upgrade; fi; zypper --non-interactive $c{dryRun}",
        PackageAction.UpdateSecurity => $"zypper --non-interactive patch --category security{dryRun}",
        PackageAction.Update => $"zypper --non-interactive update{dryRun} {packages}",
        PackageAction.Install => $"zypper --non-interactive install{dryRun} {packages}",
        _ => $"zypper --non-interactive remove{dryRun} {packages}"
      };
    }
  }

  private sealed partial class PacmanManager : PackageManager
  {
    [GeneratedRegex(@"^(?<name>\S+) (?<old>\S+) -> (?<new>\S+)")]
    private static partial Regex UpdateRegex();

    [GeneratedRegex(@"^(?<repository>[^/\s]+)/(?<name>\S+) (?<version>\S+)(?<rest>.*)$")]
    private static partial Regex SearchRegex();

    public override string Tool => "pacman";
    public override bool KnowsSecurity => false;

    // Arch Linux does not support updating only a part of the system
    public override bool CanUpdateSingle => false;

    // checkupdates does not change the lists of the system. Both commands fail if there are no updates.
    public override string UpdatesScript =>
      "if command -v checkupdates > /dev/null; then checkupdates; c=$?; [ $c = 0 ] || [ $c = 2 ] || exit 1; else pacman -Qu; fi; true";
    public override string InstalledScript => "pacman -Q";
    public override string RestartScript => "false";

    public override IEnumerable<PackageUpdate> ParseUpdates(string output) =>
      OutputSections.SplitLines(output).Select(l => UpdateRegex().Match(l)).Where(m => m.Success)
        .Select(m => new PackageUpdate(m.Groups["name"].Value, m.Groups["old"].Value, m.Groups["new"].Value, string.Empty, false));

    public override IEnumerable<Package> ParseInstalled(string output) =>
      OutputSections.SplitLines(output).Select(l => l.Split(' ')).Where(p => p.Length == 2).Select(p => new Package(p[0], p[1], string.Empty, null, true));

    public override string GetSearchScript(string text) => $"pacman -Ss -- {ShellHelper.Quote(Regex.Escape(text.Trim()))} || true";

    /// <summary>
    /// Each package has a line "repository/name version [installed]", followed by its description
    /// </summary>
    public override IEnumerable<Package> ParseSearch(string output)
    {
      var lines = output.Split('\n');
      for (var i = 0; i < lines.Length; i++)
      {
        if (SearchRegex().Match(lines[i]) is { Success: true } match)
          yield return new Package(match.Groups["name"].Value, match.Groups["version"].Value, lines.ElementAtOrDefault(i + 1)?.Trim() ?? string.Empty,
            null, match.Groups["rest"].Value.Contains("[installed"));
      }
    }

    public override string GetScript(PackageAction action, string packages, bool isPreview) => action switch
    {
      // Refreshing the lists without an update could cause partial updates, and checkupdates does not need it
      PackageAction.Refresh => "command -v checkupdates > /dev/null || pacman -Sy",
      PackageAction.Install => isPreview ? $"pacman -Sp --print-format '%n %v' -- {packages}" : $"pacman -S --noconfirm --needed -- {packages}",
      PackageAction.Remove => isPreview ? $"pacman -Rp --print-format '%n %v' -- {packages}" : $"pacman -R --noconfirm -- {packages}",
      _ => isPreview ? "if command -v checkupdates > /dev/null; then checkupdates; else pacman -Qu; fi; true" : "pacman -Syu --noconfirm"
    };
  }
}
