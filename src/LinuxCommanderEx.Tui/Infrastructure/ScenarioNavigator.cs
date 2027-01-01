using LinuxCommanderEx.Core.Configuration;

namespace LinuxCommanderEx.Tui.Infrastructure;

/// <summary>
/// A view that can be opened with a certain content by another view
/// </summary>
public interface INavigationTarget
{
  /// <summary>
  /// Called before the view is shown, so before it loads its data
  /// </summary>
  /// <param name="argument">What to show, e.g. the name of a unit. Its meaning depends on the view.</param>
  void SetArgument(string argument);
}

/// <summary>
/// A shell that is opened instead of the user interface. The user interface continues when the shell is closed.
/// </summary>
/// <param name="Folder">The folder to start in, or null for the home folder</param>
/// <param name="Command">The command to run instead of the shell, or null</param>
public record TerminalRequest(string? Folder, string? Command = null);

/// <summary>
/// Lets views open other ones, without knowing the main window
/// </summary>
public class ScenarioNavigator
{
  public event Action<string, string?>? OpenRequested;
  public event Action<TerminalRequest>? TerminalRequested;
  public event Action<RemoteSystemConfig?, string>? SystemRequested;

  /// <summary>
  /// Folder that was shown last in the file browser on the managed system; null if there is none
  /// </summary>
  public string? LastFolder { get; set; }

  /// <param name="scenarioId">The view to open</param>
  /// <param name="argument">What it should show, or null. Ignored if the view does not support it.</param>
  public void Open(string scenarioId, string? argument = null) => OpenRequested?.Invoke(scenarioId, argument);

  public void OpenTerminal(TerminalRequest request) => TerminalRequested?.Invoke(request);

  /// <summary>
  /// Connects to another system and opens a view of it
  /// </summary>
  /// <param name="config">The remote system, or null for the local one</param>
  /// <param name="scenarioId">The view to open</param>
  public void OpenSystem(RemoteSystemConfig? config, string scenarioId) => SystemRequested?.Invoke(config, scenarioId);
}

/// <summary>
/// The ids of the views that are opened by others
/// </summary>
public static class ScenarioIds
{
  public const string Dashboard = "dashboard";
  public const string Logs = "logs";
  public const string Processes = "processes";
  public const string Services = "services";
  public const string Updates = "updates";
  public const string DiskUsage = "diskUsage";
  public const string Files = "files";
}
