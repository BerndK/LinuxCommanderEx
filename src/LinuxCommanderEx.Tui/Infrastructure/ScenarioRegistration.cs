using System.Diagnostics.CodeAnalysis;
using LinuxCommanderEx.Core.Scenarios;
using Microsoft.Extensions.DependencyInjection;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui;

public static class ScenarioRegistration
{
  /// <summary>
  /// Registers a view and adds it to the central list of scenarios
  /// </summary>
  public static IServiceCollection AddScenario<
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TView>(
    this IServiceCollection services, ScenarioRegistry registry, string id, string menuText, string description,
    ScenarioGroup group = ScenarioGroup.Main)
    where TView : Window
  {
    registry.Add(new Scenario(id, menuText, description, typeof(TView), group));
    return services.AddTransient<TView>();
  }
}
