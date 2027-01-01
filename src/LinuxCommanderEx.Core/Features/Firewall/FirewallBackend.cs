using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using LinuxCommanderEx.Core.Infrastructure;
using static LinuxCommanderEx.Core.Infrastructure.ShellHelper;

namespace LinuxCommanderEx.Core.Features.Firewall;

/// <summary>
/// The scripts for a change. All run as root, in the folder <c>$d</c>, which only root can access.
/// </summary>
/// <param name="Apply">Activates the change</param>
/// <param name="Undo">Restores the state before the change. It must also work if applying has failed.</param>
/// <param name="Prepare">Saves what is needed to undo it</param>
/// <param name="Keep">Makes the change permanent</param>
internal record FirewallChange(string Apply, string Undo, string Prepare = ":", string Keep = ":");

/// <summary>
/// The commands of a firewall and the parsers for their output
/// </summary>
internal abstract partial class FirewallBackend
{
  public static IReadOnlyList<FirewallBackend> All { get; } = [new UfwBackend(), new FirewalldBackend(), new NftablesBackend()];

  public abstract FirewallKind Kind { get; }

  /// <summary>Reads the state as root</summary>
  public abstract string StateScript { get; }
  public abstract FirewallState ParseState(string output);
  public abstract FirewallChange Add(NewFirewallRule rule);
  public abstract FirewallChange Delete(FirewallRule rule);

  /// <summary>
  /// Returns an error message, or null if the rule is valid. This is also what makes the values safe:
  /// they only contain characters that have no meaning for the firewalls.
  /// </summary>
  public virtual string? Validate(NewFirewallRule rule)
  {
    if (rule.Port.Length == 0 && rule.Source.Length == 0) return "Enter a port, a source or both.";
    if (rule.Port.Length > 0 && !IsValidPort(rule.Port)) return "Enter a port from 1 to 65535, or a range like 8000:8010.";
    if (rule.Protocol is not ("" or "tcp" or "udp")) return "The protocol must be tcp or udp.";
    if (rule.Source.Length > 0 && !IsValidAddress(rule.Source)) return "Enter the source as an address or a network, e.g. 192.168.1.0/24.";
    if (!CommentRegex().IsMatch(rule.Comment)) return "The comment may contain letters, digits, spaces and . , : / ( ) + _ - only.";
    return null;
  }

  [GeneratedRegex(@"^[\p{L}\p{N} .,:/()+_-]{0,100}\z")]
  private static partial Regex CommentRegex();

  private static bool IsValidPort(string port)
  {
    var parts = port.Split(':');
    return parts.Length <= 2 && parts.All(p => p.Length <= 5 && p.All(char.IsAsciiDigit) && int.TryParse(p, CultureInfo.InvariantCulture, out var n) && n is > 0 and <= 65535)
           && (parts.Length == 1 || int.Parse(parts[0], CultureInfo.InvariantCulture) < int.Parse(parts[1], CultureInfo.InvariantCulture));
  }

  private static bool IsValidAddress(string source)
  {
    var parts = source.Split('/');
    return parts.Length <= 2 && !source.Contains('%') && IPAddress.TryParse(parts[0], out var address) && address.ToString().Length > 0
           // "1" would also be accepted as an address
           && (source.Contains(':') || parts[0].Count(c => c == '.') == 3)
           && (parts.Length == 1 || parts[1].All(char.IsAsciiDigit) && int.TryParse(parts[1], out var length) && length <= (source.Contains(':') ? 128 : 32));
  }

  private static bool IsIPv6(string source) => source.Contains(':');

  private sealed class UfwBackend : FirewallBackend
  {
    private const string Files = "/etc/ufw/user.rules /etc/ufw/user6.rules /etc/ufw/ufw.conf";

    public override FirewallKind Kind => FirewallKind.Ufw;

    // In contrast to the status, the added rules are also shown if the firewall is not active, and in the form for deleting them
    public override string StateScript =>
      $"""
       {OutputSections.Start("status")}
       ufw status verbose || exit 1
       {OutputSections.Start("rules")}
       ufw show added
       """;

    public override FirewallState ParseState(string output)
    {
      var sections = OutputSections.Parse(output);
      var status = OutputSections.SplitLines(sections.Get("status"));
      var policy = status.FirstOrDefault(l => l.StartsWith("Default:"))?["Default:".Length..].Trim() ?? string.Empty;
      var rules = OutputSections.SplitLines(sections.Get("rules"))
        .Where(l => l.StartsWith("ufw ")).Select(l => ParseRule(l["ufw ".Length..])).ToList();
      return new FirewallState(Kind, status.Contains("Status: active"), policy, rules, [], Enum.GetValues<FirewallAction>());
    }

    private static FirewallRule ParseRule(string text)
    {
      var words = SplitWords(text);
      var isRoute = words[0] == "route";
      var rest = words.Skip(isRoute ? 1 : 0).ToList();
      var action = rest.ElementAtOrDefault(0) ?? string.Empty;
      var source = GetAfter("from");
      // Short form: allow 22/tcp, or allow OpenSSH
      var shortForm = rest.TakeWhile(w => w != "comment").Where(w => w is not ("in" or "out")).ToList();
      var target = shortForm.Count == 2
        ? shortForm[1]
        : string.Join(' ', new[] {GetAfter("to") is var to and not "any" ? to : "", GetAfter("port"), GetAfter("app"), GetAfter("proto")}.Where(w => w.Length > 0));
      if (rest.Contains("out")) action += " out";
      if (isRoute) action = $"route {action}";
      return new FirewallRule(text, string.Empty, action, target, source is "any" ? string.Empty : source, text, true);

      string GetAfter(string word)
      {
        var index = rest.IndexOf(word);
        return index >= 0 && index + 1 < rest.Count ? rest[index + 1] : string.Empty;
      }
    }

    /// <summary>
    /// Splits the arguments of a command. Only the comment is in quotes.
    /// </summary>
    private static List<string> SplitWords(string text) =>
      Regex.Matches(text, @"'(?<word>[^']*)'|(?<word>\S+)").Select(m => m.Groups["word"].Value).ToList();

    public override FirewallChange Add(NewFirewallRule rule)
    {
      var action = rule.Action.ToString().ToLowerInvariant();
      var command = new StringBuilder($"ufw {action} in from {(rule.Source.Length > 0 ? Quote(rule.Source) : "any")} to any");
      if (rule.Port.Length > 0)
        command.Append($" port {Quote(rule.Port)}");
      if (rule.Protocol.Length > 0)
        command.Append($" proto {rule.Protocol}");
      if (rule.Comment.Trim().Length > 0)
        command.Append($" comment {Quote(rule.Comment.Trim())}");
      return CreateChange(command.ToString());
    }

    // ufw needs a protocol for ranges
    public override string? Validate(NewFirewallRule rule) =>
      base.Validate(rule) ?? (rule.Port.Contains(':') && rule.Protocol.Length == 0 ? "Select tcp or udp for a range of ports." : null);

    public override FirewallChange Delete(FirewallRule rule)
    {
      var words = SplitWords(rule.Id);
      if (words.IndexOf("comment") is var comment and >= 0)
        words = words[..comment];
      var isRoute = words[0] == "route";
      var arguments = string.Join(' ', words.Skip(isRoute ? 1 : 0).Select(Quote));
      return CreateChange($"ufw {(isRoute ? "route " : "")}delete {arguments}");
    }

    public static FirewallChange SetActive(bool isActive) => CreateChange(isActive ? "ufw --force enable" : "ufw disable");

    /// <summary>
    /// The files are restored, as adding a rule again would not restore its position
    /// </summary>
    private static FirewallChange CreateChange(string command) => new(command,
      """
      if [ -e "$d/was-active" ]; then
        for f in "$d"/files/*; do cat "$f" > "/etc/ufw/$(basename "$f")"; done
        ufw reload
        ufw status | grep -q '^Status: active' || ufw --force enable
      else
        ufw disable
        for f in "$d"/files/*; do cat "$f" > "/etc/ufw/$(basename "$f")"; done
      fi
      """,
      $$"""
        mkdir "$d/files" && cp -p {{Files}} "$d/files/" || exit 1
        if ufw status | grep -q '^Status: active'; then touch "$d/was-active"; fi
        """);
  }

  private sealed partial class FirewalldBackend : FirewallBackend
  {
    public override FirewallKind Kind => FirewallKind.Firewalld;

    public override string StateScript =>
      $$"""
        {{OutputSections.Start("default")}}
        firewall-cmd --get-default-zone || exit 1
        {{OutputSections.Start("zones")}}
        for z in $( (firewall-cmd --get-default-zone; firewall-cmd --get-active-zones | grep '^[^ ]' | cut -d ' ' -f 1) | sort -u); do
          echo "zone $z $(firewall-cmd --permanent --zone="$z" --get-target 2> /dev/null)"
          for i in $(firewall-cmd --zone="$z" --list-services); do echo "service $z $i"; done
          for i in $(firewall-cmd --zone="$z" --list-ports); do echo "port $z $i"; done
          firewall-cmd --zone="$z" --list-rich-rules | sed "s/^/rich $z /"
        done
        """;

    [GeneratedRegex("""(?<name>address|port|name)="(?<value>[^"]*)"|\b(?<action>accept|drop|reject|masquerade)\b""")]
    private static partial Regex RichRuleRegex();

    public override FirewallState ParseState(string output)
    {
      var sections = OutputSections.Parse(output);
      var defaultZone = sections.Get("default").Trim();
      var lines = OutputSections.SplitLines(sections.Get("zones")).Select(l => l.Split(' ', 3)).Where(p => p.Length >= 2).ToList();
      var zones = lines.Where(p => p[0] == "zone").ToList();
      var rules = lines.Where(p => p[0] != "zone" && p.Length == 3).Select(p => p[0] == "rich"
        ? ParseRichRule(p[1], p[2])
        : new FirewallRule($"{p[0]} {p[1]} {p[2]}", p[1], "allow", p[2], string.Empty, $"{p[0]} {p[2]}", true)).ToList();
      var policy = string.Join(", ", zones.Select(z => $"{z[1]}: {z.ElementAtOrDefault(2)}"));
      // The default zone first, as it is suggested for new rules
      return new FirewallState(Kind, true, policy, rules, zones.Select(z => z[1]).OrderByDescending(z => z == defaultZone).ToList(),
        [FirewallAction.Allow, FirewallAction.Deny, FirewallAction.Reject]);
    }

    private static FirewallRule ParseRichRule(string zone, string text)
    {
      var matches = RichRuleRegex().Matches(text);
      var action = matches.LastOrDefault(m => m.Groups["action"].Success)?.Groups["action"].Value ?? string.Empty;
      return new FirewallRule($"rich {zone} {text}", zone, action == "accept" ? "allow" : action, $"{Get("name")}{Get("port")}", Get("address"), text, true);

      string Get(string name) => matches.FirstOrDefault(m => m.Groups["name"].Value == name)?.Groups["value"].Value ?? string.Empty;
    }

    public override string? Validate(NewFirewallRule rule) =>
      base.Validate(rule)
      ?? (rule.Comment.Trim().Length > 0 ? "firewalld does not support comments."
        : rule.Port.Length > 0 && rule.Protocol.Length == 0 ? "Select tcp or udp for the port." : null);

    public override FirewallChange Add(NewFirewallRule rule)
    {
      var port = rule.Port.Replace(':', '-');
      if (rule is { Action: FirewallAction.Allow, Source: "" })
        return CreateChange(rule.Group, "add", "remove", $"port={port}/{rule.Protocol}");

      var action = rule.Action switch {FirewallAction.Allow => "accept", FirewallAction.Deny => "drop", _ => "reject"};
      var text = new StringBuilder("rule");
      if (rule.Source.Length > 0)
        text.Append($" family=\"{(IsIPv6(rule.Source) ? "ipv6" : "ipv4")}\" source address=\"{rule.Source}\"");
      if (port.Length > 0)
        text.Append($" port port=\"{port}\" protocol=\"{rule.Protocol}\"");
      return CreateChange(rule.Group, "add", "remove", $"rich-rule={text} {action}");
    }

    public override FirewallChange Delete(FirewallRule rule)
    {
      var parts = rule.Id.Split(' ', 3);
      return CreateChange(parts[1], "remove", "add", $"{(parts[0] == "rich" ? "rich-rule" : parts[0])}={parts[2]}");
    }

    /// <summary>
    /// The running configuration is changed first, and the stored one only after the confirmation
    /// </summary>
    private static FirewallChange CreateChange(string zone, string verb, string undoVerb, string item) => new(
      $"firewall-cmd {Quote($"--zone={zone}")} {Quote($"--{verb}-{item}")}",
      $"firewall-cmd {Quote($"--zone={zone}")} {Quote($"--{undoVerb}-{item}")}",
      // Undoing would otherwise delete a rule that has existed before
      verb == "add"
        ? $"! firewall-cmd {Quote($"--zone={zone}")} {Quote($"--query-{item}")} > /dev/null 2>&1 || {{ echo 'The rule already exists.' >&2; exit 1; }}"
        : ":",
      Keep: $"firewall-cmd --permanent {Quote($"--zone={zone}")} {Quote($"--{verb}-{item}")}");
  }

  private sealed partial class NftablesBackend : FirewallBackend
  {
    public override FirewallKind Kind => FirewallKind.Nftables;
    public override string StateScript => "nft -a list ruleset";

    [GeneratedRegex(@"^table (?<family>\w+) (?<name>\S+) \{")]
    private static partial Regex TableRegex();

    [GeneratedRegex(@"^chain (?<name>\S+) \{")]
    private static partial Regex ChainRegex();

    [GeneratedRegex(@"^type (?<type>\w+) hook (?<hook>\w+) .*?(?:policy (?<policy>\w+);)?$")]
    private static partial Regex HookRegex();

    [GeneratedRegex(@"^(?<rule>.+?) # handle (?<handle>\d+)$")]
    private static partial Regex RuleRegex();

    [GeneratedRegex(@"\b(?:tcp|udp|th|sctp) dport (?<port>\{[^}]*\}|\S+)")]
    private static partial Regex PortRegex();

    [GeneratedRegex(@"\b(?:ip|ip6) saddr (?<source>\{[^}]*\}|\S+)")]
    private static partial Regex SourceRegex();

    [GeneratedRegex(@"\b(?<action>accept|drop|reject|masquerade|return|dnat|snat|redirect|jump \S+|goto \S+)\b")]
    private static partial Regex ActionRegex();

    /// <summary>
    /// Parses the rules of all chains. Each has a handle, which identifies it in its table.
    /// </summary>
    public override FirewallState ParseState(string output)
    {
      string table = string.Empty, chain = string.Empty, previousHandle = string.Empty;
      var rules = new List<FirewallRule>();
      var policies = new List<string>();
      var inputChains = new List<string>();
      foreach (var line in OutputSections.SplitLines(output))
      {
        if (TableRegex().Match(line) is { Success: true } tableMatch)
          (table, chain) = ($"{tableMatch.Groups["family"].Value} {tableMatch.Groups["name"].Value}", string.Empty);
        else if (ChainRegex().Match(line) is { Success: true } chainMatch)
          (chain, previousHandle) = (chainMatch.Groups["name"].Value, string.Empty);
        else if (line == "}")
          chain = string.Empty;
        else if (chain.Length == 0)
          continue; // the content of a set or map
        else if (HookRegex().Match(line) is { Success: true } hook)
        {
          if (hook.Groups["type"].Value != "filter") continue;

          policies.Add($"{table} {chain}: {(hook.Groups["policy"].Success ? hook.Groups["policy"].Value : "accept")}");
          if (hook.Groups["hook"].Value == "input")
            inputChains.Add($"{table} {chain}");
        }
        else if (RuleRegex().Match(line) is { Success: true } rule)
        {
          var text = rule.Groups["rule"].Value;
          // Rules of the iptables command may contain parts that nft can show, but not restore
          var canRestore = !text.Contains('#') && !Regex.IsMatch(text, @"\bxt\b");
          var actions = ActionRegex().Matches(Regex.Replace(text, "\"[^\"]*\"", string.Empty));
          rules.Add(new FirewallRule($"{table} {chain}|{rule.Groups["handle"].Value}|{previousHandle}", $"{table} {chain}",
            actions.LastOrDefault()?.Groups["action"].Value switch {"accept" => "allow", "drop" => "deny", var other => other ?? string.Empty},
            PortRegex().Match(text).Groups["port"].Value, SourceRegex().Match(text).Groups["source"].Value, text, canRestore));
          previousHandle = rule.Groups["handle"].Value;
        }
      }

      return new FirewallState(Kind, rules.Count > 0, string.Join(", ", policies), rules, inputChains,
        [FirewallAction.Allow, FirewallAction.Deny, FirewallAction.Reject]);
    }

    public override string? Validate(NewFirewallRule rule) =>
      base.Validate(rule)
      ?? (rule.Source.Length > 0 && (rule.Group.StartsWith("ip ") && IsIPv6(rule.Source) || rule.Group.StartsWith("ip6 ") && !IsIPv6(rule.Source))
        ? "The source does not fit the address family of the chain." : null);

    /// <summary>
    /// The rule is inserted at the start, as it would have no effect behind a rule that refuses everything
    /// </summary>
    public override FirewallChange Add(NewFirewallRule rule)
    {
      var text = new StringBuilder();
      if (rule.Source.Length > 0)
        text.Append($"{(IsIPv6(rule.Source) ? "ip6" : "ip")} saddr {rule.Source} ");
      if (rule.Port.Length > 0)
        text.Append(rule.Protocol.Length > 0 ? $"{rule.Protocol} dport " : "meta l4proto { tcp, udp } th dport ").Append($"{rule.Port.Replace(':', '-')} ");
      else if (rule.Protocol.Length > 0)
        text.Append($"meta l4proto {rule.Protocol} ");
      text.Append(rule.Action switch {FirewallAction.Allow => "accept", FirewallAction.Deny => "drop", _ => "reject"});
      if (rule.Comment.Trim().Length > 0)
        text.Append($" comment \"{rule.Comment.Trim()}\"");

      return new FirewallChange(
        $"""
         nft --echo --handle {Quote($"insert rule {rule.Group} {text}")} > "$d/added" || exit 1
         sed -n 's/.*# handle \([0-9]*\)$/\1/p' "$d/added" | tail -n 1 > "$d/handle"
         [ -s "$d/handle" ]
         """,
        $"[ ! -s \"$d/handle\" ] || nft {Quote($"delete rule {rule.Group} handle")} \"$(cat \"$d/handle\")\"");
    }

    public override FirewallChange Delete(FirewallRule rule)
    {
      var parts = rule.Id.Split('|');
      var (chain, handle, previousHandle) = (parts[0], parts[1], parts[2]);
      var restore = previousHandle.Length > 0 ? $"add rule {chain} handle {previousHandle} {rule.Text}" : $"insert rule {chain} {rule.Text}";
      return new FirewallChange(
        $"nft {Quote($"delete rule {chain} handle {handle}")} && touch \"$d/deleted\"",
        $"[ ! -e \"$d/deleted\" ] || nft {Quote(restore)}");
    }
  }

  /// <summary>
  /// Switches ufw on or off. The other firewalls are controlled by their service.
  /// </summary>
  public static FirewallChange SetUfwActive(bool isActive) => UfwBackend.SetActive(isActive);
}
