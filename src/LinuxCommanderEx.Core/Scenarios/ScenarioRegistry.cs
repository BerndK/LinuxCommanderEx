namespace LinuxCommanderEx.Core.Scenarios;

/// <summary>
/// The central list of all scenarios. It is filled when the views are registered;
/// the menus, the settings and the command line use it.
/// </summary>
public class ScenarioRegistry
{
  private readonly List<Scenario> _scenarios = new();

  /// <summary>
  /// All scenarios in the order of their registration
  /// </summary>
  public IReadOnlyList<Scenario> All => _scenarios;

  /// <summary>
  /// The scenarios that can be shown at startup
  /// </summary>
  public IEnumerable<Scenario> StartupCandidates => InGroup(ScenarioGroup.Main);

  public IEnumerable<Scenario> InGroup(ScenarioGroup group) => _scenarios.Where(s => s.Group == group);

  /// <exception cref="ArgumentException">There is already a scenario with this id</exception>
  public void Add(Scenario scenario)
  {
    if (_scenarios.Any(s => HasId(s, scenario.Id)))
      throw new ArgumentException($"The scenario '{scenario.Id}' is already registered.", nameof(scenario));

    _scenarios.Add(scenario);
  }

  /// <summary>
  /// Returns the scenario if it exists and can be shown at startup, otherwise null
  /// </summary>
  public Scenario? FindStartupCandidate(string? id) => StartupCandidates.FirstOrDefault(s => HasId(s, id));

  private static bool HasId(Scenario scenario, string? id) =>
    string.Equals(scenario.Id, id, StringComparison.OrdinalIgnoreCase);
}
