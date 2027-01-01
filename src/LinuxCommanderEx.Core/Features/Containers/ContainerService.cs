using System.Globalization;
using System.Text.RegularExpressions;
using LinuxCommanderEx.Core.Infrastructure;
using Microsoft.Extensions.Logging;
using static LinuxCommanderEx.Core.Infrastructure.ShellHelper;

namespace LinuxCommanderEx.Core.Features.Containers;

/// <summary>
/// Implementation of the container service. The formats are limited to fields that docker and podman have in common:
/// their JSON output is different.
/// </summary>
public partial class ContainerService(ICommandExecutor executor, ILogger<ContainerService> logger) : IContainerService
{
  private const char Separator = '|';

  [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_.:/@-]*\z")]
  private static partial Regex NameRegex();

  public async Task<IReadOnlyList<ContainerEngine>> GetEnginesAsync(CancellationToken cancellationToken = default)
  {
    // docker has one service for all users, but podman does not need it. The command docker may also be podman.
    var output = await executor.ExecuteOrThrowAsync(
      """
      if command -v docker > /dev/null; then
        if docker ps -q > /dev/null 2>&1; then echo docker user
        elif [ -n "$s" ] && $s docker ps -q > /dev/null 2>&1; then echo docker root
        else echo "docker failed $(docker ps -q 2>&1 | head -n 1)"
        fi
      fi
      if command -v podman > /dev/null; then
        [ -z "$s" ] || echo podman root
        echo podman user
      fi
      """, "Failed to find a container engine", ScriptOptions.RootOptional, cancellationToken);
    var lines = OutputSections.SplitLines(output);
    var engines = lines.Select(l => l.Split(' ')).Where(p => p[1] != "failed").Select(p => new ContainerEngine(p[0], p[1] == "root")).ToList();
    if (engines.Count > 0) return engines;

    throw new InvalidOperationException(lines.FirstOrDefault() is { } error
      ? $"Docker cannot be used:\n{error["docker failed ".Length..]}"
      : "There is no container engine (docker or podman) on this system.");
  }

  public async Task<ContainerState> GetStateAsync(ContainerEngine engine, CancellationToken cancellationToken = default)
  {
    logger.LogInformation("Retrieving containers of {Engine}", engine.DisplayName);
    var tool = GetTool(engine);
    var output = await executor.ExecuteOrThrowAsync(
      $$$"""
         {{{OutputSections.Start("containers")}}}
         {{{tool}}} ps --all --no-trunc --format '{{.ID}}|{{.Names}}|{{.Image}}|{{.State}}|{{.Status}}|{{.Ports}}' || exit 1
         {{{OutputSections.Start("images")}}}
         {{{tool}}} images --no-trunc --format '{{.ID}}|{{.Repository}}|{{.Tag}}|{{.Size}}|{{.CreatedSince}}' || exit 1
         {{{OutputSections.Start("volumes")}}}
         {{{tool}}} volume ls --format '{{.Name}}|{{.Driver}}|{{.Mountpoint}}'
         """, "Failed to list the containers", GetOptions(engine), cancellationToken);
    var sections = OutputSections.Parse(output);
    return new ContainerState(
      SplitFields(sections.Get("containers"), 6)
        .Select(f => new Container(f[0], f[1], f[2], GetState(f[3]), f[4], f[5]))
        .OrderByDescending(c => c.IsRunning).ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList(),
      SplitFields(sections.Get("images"), 5)
        .Select(f => new ContainerImage(f[0], f[1] == "<none>" || f[2] == "<none>" ? string.Empty : $"{f[1]}:{f[2]}", f[3], f[4])).ToList(),
      SplitFields(sections.Get("volumes"), 3).Select(f => new ContainerVolume(f[0], f[1], f[2])).ToList());
  }

  /// <summary>
  /// podman 3 returns the same text as for the status, e.g. "Up 3 hours ago" or "Exited (0) 3 years ago"
  /// </summary>
  private static string GetState(string text)
  {
    var state = text.Split(' ')[0].ToLowerInvariant();
    return state == "up" ? "running" : state;
  }

  public async Task<IReadOnlyList<ContainerUsage>> GetUsageAsync(ContainerEngine engine, CancellationToken cancellationToken = default)
  {
    var output = await executor.ExecuteOrThrowAsync(
      $$$"""{{{GetTool(engine)}}} stats --no-stream --format '{{.Name}}|{{.CPUPerc}}|{{.MemUsage}}|{{.MemPerc}}|{{.NetIO}}|{{.BlockIO}}'""",
      "Failed to read the resource usage", GetOptions(engine), cancellationToken);
    return SplitFields(output, 6).Select(f => new ContainerUsage(f[0], f[1], f[2], f[3], f[4], f[5])).ToList();
  }

  public async Task ChangeAsync(ContainerEngine engine, Container container, ContainerAction action, CancellationToken cancellationToken = default)
  {
    var command = action == ContainerAction.Remove ? "rm" : action.ToString().ToLowerInvariant();
    logger.LogInformation("Executing {Command} for container {Name}", command, container.Name);
    await executor.ExecuteOrThrowAsync($"{GetTool(engine)} {command} -- {Quote(container.Id)} > /dev/null",
      $"Failed to {action.ToString().ToLowerInvariant()} {container.Name}", GetOptions(engine), cancellationToken);
  }

  public async Task<string> GetLogsAsync(ContainerEngine engine, Container container, int? lines, CancellationToken cancellationToken = default) =>
    // The output of the program is separated like there, but belongs together
    await executor.ExecuteOrThrowAsync(
      $"{GetTool(engine)} logs --timestamps --tail {lines?.ToString(CultureInfo.InvariantCulture) ?? (engine.Tool == "podman" ? "-1" : "all")} -- {Quote(container.Id)} 2>&1",
      $"Failed to read the logs of {container.Name}", GetOptions(engine) with { IsSensitive = true }, cancellationToken);

  public async Task<string> InspectAsync(ContainerEngine engine, string type, string id, CancellationToken cancellationToken = default) =>
    // The environment variables may contain passwords
    await executor.ExecuteOrThrowAsync($"{GetTool(engine)} inspect --type {Quote(type)} -- {Quote(id)}", "Failed to read the details",
      GetOptions(engine) with { IsSensitive = true }, cancellationToken);

  public async Task RemoveImageAsync(ContainerEngine engine, ContainerImage image, CancellationToken cancellationToken = default)
  {
    // By name, only this name is removed if the image has several
    var id = image.Name.Length > 0 ? image.Name : image.Id;
    logger.LogInformation("Removing image {Image}", id);
    await executor.ExecuteOrThrowAsync($"{GetTool(engine)} image rm -- {Quote(id)} > /dev/null", $"Failed to remove {id}", GetOptions(engine), cancellationToken);
  }

  public async Task RemoveVolumeAsync(ContainerEngine engine, ContainerVolume volume, CancellationToken cancellationToken = default)
  {
    logger.LogInformation("Removing volume {Volume}", volume.Name);
    await executor.ExecuteOrThrowAsync($"{GetTool(engine)} volume rm -- {Quote(volume.Name)} > /dev/null",
      $"Failed to remove {volume.Name}", GetOptions(engine), cancellationToken);
  }

  public async Task<string> PruneImagesAsync(ContainerEngine engine, CancellationToken cancellationToken = default) =>
    await executor.ExecuteOrThrowAsync($"{GetTool(engine)} image prune --force", "Failed to remove unused images", GetOptions(engine), cancellationToken);

  /// <returns>An error message, or null if it can be the name of an image</returns>
  public static string? ValidateImageName(string name) => NameRegex().IsMatch(name) ? null : "Enter the name of an image, e.g. docker.io/library/nginx:latest.";

  public async Task<BackgroundJob> PullImageAsync(ContainerEngine engine, string name, CancellationToken cancellationToken = default)
  {
    if (ValidateImageName(name) is { } error) throw new ArgumentException(error, nameof(name));

    logger.LogInformation("Pulling image {Image}", name);
    return await new BackgroundJobRunner(executor).StartAsync($"{CheckTool(engine)} pull -- {Quote(name)}", $"Failed to pull {name}", engine.UsesRoot, cancellationToken);
  }

  public string GetShellCommand(ContainerEngine engine, Container container)
  {
    // The terminal has the normal environment of the user, so sudo may also ask for a password there
    const string shell = "if command -v bash > /dev/null; then exec bash; else exec sh; fi";
    return $"{(engine.UsesRoot ? "sudo " : "")}{CheckTool(engine)} exec -it {Quote(container.Id)} sh -c {Quote(shell)}";
  }

  private static string GetTool(ContainerEngine engine) => engine.UsesRoot ? $"$s {CheckTool(engine)}" : CheckTool(engine);

  private static string CheckTool(ContainerEngine engine) =>
    engine.Tool is "docker" or "podman" ? engine.Tool : throw new ArgumentException("This container engine is not supported.", nameof(engine));

  private static ScriptOptions GetOptions(ContainerEngine engine) => engine.UsesRoot ? ScriptOptions.RootRequired : ScriptOptions.NoRoot;

  private static IEnumerable<string[]> SplitFields(string output, int count) =>
    OutputSections.SplitLines(output).Select(l => l.Split(Separator, count)).Where(f => f.Length == count);
}
