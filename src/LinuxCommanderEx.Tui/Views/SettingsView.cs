using LinuxCommanderEx.Core.Configuration;
using LinuxCommanderEx.Core.Scenarios;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// View for the application settings
/// </summary>
public class SettingsView : BaseView
{
  private readonly AppSettingsStore _settingsStore;
  private readonly StartupScenario _startupScenario;
  private readonly List<Scenario> _scenarios;
  private readonly ComboBox _scenarioList;

  public SettingsView(AppSettingsStore settingsStore, ScenarioRegistry scenarios, StartupScenario startupScenario)
  {
    _settingsStore = settingsStore;
    _startupScenario = startupScenario;
    _scenarios = scenarios.StartupCandidates.ToList();

    Title = "Settings";

    // Shown at startup and after connecting to a remote system
    _scenarioList = AddComboBox("Startup _view:", 1, _scenarios.Select(s => s.DisplayName),
      _startupScenario.Configured.DisplayName);

    var saveButton = new Button {X = 1, Y = Pos.AnchorEnd(1), Text = "_Save"};
    saveButton.Accepting += (_, e) =>
    {
      OnSave();
      e.Handled = true;
    };
    Add(saveButton);

    var resetButton = new Button {X = Pos.Right(saveButton) + 1, Y = Pos.AnchorEnd(1), Text = "_Reset"};
    resetButton.Accepting += (_, e) =>
    {
      _scenarioList.Text = _startupScenario.Configured.DisplayName;
      e.Handled = true;
    };
    Add(resetButton);
  }

  private ComboBox AddComboBox(string label, int y, IEnumerable<string> items, string selected)
  {
    var comboBox = new ComboBox(items, selected) {X = 16, Y = y, Width = 30};
    // The hot key of a label moves the focus to the view that is added next
    Add(new Label {X = 1, Y = y, Text = label}, comboBox);
    return comboBox;
  }

  private void OnSave()
  {
    var scenario = _scenarios.First(s => s.DisplayName == _scenarioList.Text);
    try
    {
      _settingsStore.SaveStartupScenario(scenario.Id);
    }
    catch (Exception ex)
    {
      MessageBox.ErrorQuery(this.App!, "Error", $"Failed to save the settings: {ex.Message}", "OK");
      return;
    }

    _startupScenario.SetConfigured(scenario);
    MessageBox.Query(this.App!, "Success", "Settings saved successfully.", "OK");
  }
}
