namespace LinuxCommanderEx.Core.Scenarios;

/// <summary>
/// The menu that contains a scenario
/// </summary>
public enum ScenarioGroup
{
  /// <summary>Works with the managed system. Can be shown at startup.</summary>
  Main,

  /// <summary>Like <see cref="Main"/>, for files and disks. There are too many views for one menu.</summary>
  Storage,

  /// <summary>Like <see cref="Main"/>, for the network and its services</summary>
  Network,

  /// <summary>Configures the application. Cannot be chosen as startup scenario.</summary>
  Settings,
}

/// <summary>
/// A view that the user can open
/// </summary>
/// <param name="Id">Identifies the scenario on the command line and in the settings (not case-sensitive)</param>
/// <param name="MenuText">Name of the scenario; an underscore marks the hot key</param>
/// <param name="Description">Help text in the menu</param>
/// <param name="ViewType">The view, as registered in the dependency injection</param>
/// <param name="Group">The menu that contains the scenario</param>
public sealed record Scenario(string Id, string MenuText, string Description, Type ViewType, ScenarioGroup Group)
{
  public string DisplayName => MenuText.Replace("_", "");
}
