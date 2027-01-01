namespace LinuxCommanderEx.Core.Scenarios;

/// <summary>
/// Determines the scenario that is shown at startup and after connecting to a remote system
/// </summary>
public class StartupScenario
{
  public const string DefaultId = "systemInfo";

  private readonly ScenarioRegistry _registry;

  /// <param name="registry">The available scenarios</param>
  /// <param name="configuredId">The id from the settings. The default is used if it is missing or unknown.</param>
  public StartupScenario(ScenarioRegistry registry, string? configuredId)
  {
    _registry = registry;
    Configured = registry.FindStartupCandidate(configuredId)
                 ?? registry.FindStartupCandidate(DefaultId)
                 ?? registry.StartupCandidates.First();
    Current = Configured;
  }

  /// <summary>
  /// The scenario from the settings
  /// </summary>
  public Scenario Configured { get; private set; }

  /// <summary>
  /// The scenario to show: from the command line if given there, otherwise from the settings
  /// </summary>
  public Scenario Current { get; private set; }

  /// <summary>
  /// Uses another scenario until the application ends, without changing the settings
  /// </summary>
  /// <exception cref="ArgumentException">The scenario is unknown or cannot be shown at startup</exception>
  public void Override(string id)
  {
    Current = _registry.FindStartupCandidate(id)
              ?? throw new ArgumentException(
                $"Unknown scenario '{id}'. Available: {string.Join(", ", _registry.StartupCandidates.Select(s => s.Id))}");
  }

  /// <summary>
  /// To be called after the settings were saved. A changed setting also replaces the scenario from the command line.
  /// </summary>
  public void SetConfigured(Scenario scenario)
  {
    if (scenario == Configured) return;

    Configured = scenario;
    Current = scenario;
  }
}
