using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;

namespace LinuxCommanderEx.Core.Features.Packages;

/// <summary>
/// Implementation of the package service
/// </summary>
public class PackageService(ICommandExecutor executor, ILogger<PackageService> logger) : IPackageService
{
  private const int MaxSearchResults = 1000;

  private static readonly ScriptOptions RootOptional = ScriptOptions.RootOptional;

  /// <summary>
  /// Services with deleted libraries, for systems without a tool for this. Files are deleted when they are replaced.
  /// </summary>
  private const string DeletedLibrariesScript =
    """
    for m in $($s sh -c "grep -lE '\.so[.0-9]* \(deleted\)' /proc/[0-9]*/maps" 2> /dev/null); do
      $s cat "${m%maps}cgroup" 2> /dev/null
    done | grep -v user.slice | sed -n 's|.*/\([^/]*\.service\).*|\1|p' | sort -u
    """;

  private const string RebootScript =
    """
    reboot_required() {
      [ ! -e /run/reboot-required ] && [ ! -e /var/run/reboot-required ] || return 0
      if command -v zypper > /dev/null; then
        zypper --non-interactive needs-rebooting > /dev/null 2>&1; [ $? = 102 ]; return
      fi
      if command -v dnf > /dev/null; then
        dnf -q needs-restarting -r > /dev/null 2>&1; [ $? = 1 ] && dnf -q needs-restarting --help > /dev/null 2>&1; return
      fi
      if command -v pacman > /dev/null && ! command -v apt-get > /dev/null; then
        # Containers use the kernel of their host
        ! systemd-detect-virt -q -c 2> /dev/null && [ -d /usr/lib/modules ] && [ ! -d "/usr/lib/modules/$(uname -r)" ]; return
      fi
      return 1
    }
    if reboot_required; then echo yes; else echo no; fi
    """;

  private PackageManager? _manager;

  public async Task<PackageUpdates> GetUpdatesAsync(CancellationToken cancellationToken = default)
  {
    logger.LogInformation("Retrieving package updates");
    var manager = await GetManagerAsync(cancellationToken);
    var output = await executor.ExecuteOrThrowAsync(manager.UpdatesScript, "Failed to list the updates", cancellationToken: cancellationToken);
    return new PackageUpdates(
      manager.ParseUpdates(output).OrderByDescending(u => u.IsSecurity).ThenBy(u => u.Name, StringComparer.Ordinal).ToList(),
      manager.KnowsSecurity);
  }

  public async Task<IReadOnlyList<Package>> GetInstalledAsync(CancellationToken cancellationToken = default)
  {
    logger.LogInformation("Retrieving installed packages");
    var manager = await GetManagerAsync(cancellationToken);
    var output = await executor.ExecuteOrThrowAsync(manager.InstalledScript, "Failed to list the packages", cancellationToken: cancellationToken);
    return manager.ParseInstalled(output).OrderBy(p => p.Name, StringComparer.Ordinal).ToList();
  }

  public async Task<IReadOnlyList<Package>> SearchAsync(string text, CancellationToken cancellationToken = default)
  {
    if (string.IsNullOrWhiteSpace(text)) return [];

    logger.LogInformation("Searching packages");
    var manager = await GetManagerAsync(cancellationToken);
    var output = await executor.ExecuteOrThrowAsync(manager.GetSearchScript(text), "Failed to search packages", cancellationToken: cancellationToken);
    // The names may contain the architecture, e.g. libc6:amd64
    var installed = (await GetInstalledAsync(cancellationToken)).GroupBy(p => p.Name.Split(':')[0]).ToDictionary(g => g.Key, g => g.First());
    return manager.ParseSearch(output)
      .DistinctBy(p => p.Name)
      .Select(p => installed.TryGetValue(p.Name, out var found)
        ? found with { Summary = p.Summary.Length > 0 ? p.Summary : found.Summary }
        : p with { IsInstalled = false })
      .OrderByDescending(p => p.Name.Equals(text.Trim(), StringComparison.OrdinalIgnoreCase))
      .ThenByDescending(p => p.Name.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase))
      .ThenBy(p => p.Name, StringComparer.Ordinal)
      .Take(MaxSearchResults)
      .ToList();
  }

  public async Task<RestartState> GetRestartStateAsync(CancellationToken cancellationToken = default)
  {
    var manager = await GetManagerAsync(cancellationToken);
    var output = await executor.ExecuteOrThrowAsync(
      $"""
       {OutputSections.Start("reboot")}
       {RebootScript}
       {OutputSections.Start("services")}
       services=$($s sh -c {ShellHelper.Quote(manager.RestartScript)})
       if [ -n "$services" ]; then printf '%s\n' "$services"; else
       {DeletedLibrariesScript}
       fi
       """, "Failed to find the services to restart", RootOptional, cancellationToken);

    var sections = OutputSections.Parse(output);
    return new RestartState(
      OutputSections.SplitLines(sections.Get("services"))
        .Select(s => s.Contains('.') ? s : $"{s}.service")
        .Where(s => !s.Contains(' ')).Distinct().Order(StringComparer.Ordinal).ToList(),
      sections.Get("reboot").Trim() == "yes");
  }

  public async Task<bool> CanUpdateSingleAsync(CancellationToken cancellationToken = default) =>
    (await GetManagerAsync(cancellationToken)).CanUpdateSingle;

  public async Task<string> PreviewAsync(PackageAction action, IReadOnlyCollection<string> packages, CancellationToken cancellationToken = default)
  {
    var manager = await GetManagerAsync(cancellationToken);
    var script = manager.GetScript(action, QuoteNames(action, packages), isPreview: true);
    // Some package managers need root even for this, and dnf fails because nobody confirms the change
    var result = await executor.ExecuteAsync($"$s sh -c {ShellHelper.Quote(script)}", RootOptional, cancellationToken);
    var output = result.StandardOutput.Trim();
    return output.Length > 0 && (result.IsSuccess || manager.Tool == "dnf")
      ? output
      : ShellScript.GetOutput(result, "The package manager cannot do this");
  }

  public async Task<BackgroundJob> StartAsync(PackageAction action, IReadOnlyCollection<string> packages, CancellationToken cancellationToken = default)
  {
    logger.LogInformation("Starting {Action} for packages: {Packages}", action, string.Join(' ', packages));
    var manager = await GetManagerAsync(cancellationToken);
    return await new BackgroundJobRunner(executor).StartAsync(manager.GetScript(action, QuoteNames(action, packages), isPreview: false),
      "Failed to start the package manager", asRoot: true, cancellationToken);
  }

  private static string QuoteNames(PackageAction action, IReadOnlyCollection<string> packages)
  {
    if (packages.FirstOrDefault(p => !PackageManager.IsValidName(p)) is { } invalid)
      throw new ArgumentException($"'{invalid}' is not a valid name of a package.", nameof(packages));
    if (packages.Count == 0 && action is PackageAction.Install or PackageAction.Remove or PackageAction.Update)
      throw new ArgumentException("No package is selected.", nameof(packages));

    return string.Join(' ', packages.Select(ShellHelper.Quote));
  }

  private async Task<PackageManager> GetManagerAsync(CancellationToken cancellationToken)
  {
    if (_manager is not null) return _manager;

    var tools = string.Join(' ', PackageManager.All.Select(m => m.Tool));
    var output = await executor.ExecuteOrThrowAsync(
      $"for t in {tools}; do if command -v $t > /dev/null; then echo $t; exit; fi; done",
      "Failed to find the package manager", cancellationToken: cancellationToken);
    return _manager = PackageManager.All.FirstOrDefault(m => m.Tool == output.Trim())
                      ?? throw new InvalidOperationException("There is no supported package manager (apt, dnf, zypper or pacman).");
  }
}
