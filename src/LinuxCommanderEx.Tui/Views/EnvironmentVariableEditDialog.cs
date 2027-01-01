using LinuxCommanderEx.Core.Features.EnvironmentVariables;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// The data entered in the <see cref="EnvironmentVariableEditDialog"/>
/// </summary>
public record EnvironmentVariableInput(EnvironmentVariableScope Scope, string Name, string Value, bool ApplyToServices = false);

/// <summary>
/// Dialog for adding or changing an environment variable. The scope can only be selected for a new variable.
/// </summary>
public class EnvironmentVariableEditDialog : InitializableDialog<EnvironmentVariableInput>
{
  // The order matches the labels of the selector
  private static readonly EnvironmentVariableScope[] Scopes =
    [EnvironmentVariableScope.User, EnvironmentVariableScope.System];

  private readonly OptionSelector _scopeSelector;
  private readonly TextField _nameField;
  private readonly TextField _valueField;
  private readonly Label _hintLabel;
  private readonly CheckBox _servicesCheckBox;

  public EnvironmentVariableEditDialog()
  {
    Title = "Environment Variable";
    Width = 76;
    Height = 18;

    const int labelX = 2;
    const int fieldX = 11;

    Add(new Label {X = labelX, Y = 1, Text = "Scope:"});
    _scopeSelector = new OptionSelector
    {
      X = fieldX,
      Y = 1,
      Orientation = Orientation.Horizontal,
      Labels = ["Current user", "System-wide"],
      Value = 0,
    };
    Add(_scopeSelector);

    Add(new Label {X = labelX, Y = 3, Text = "Name:"});
    _nameField = new TextField {X = fieldX, Y = 3, Width = Dim.Fill(2)};
    Add(_nameField);

    Add(new Label {X = labelX, Y = 5, Text = "Value:"});
    _valueField = new TextField {X = fieldX, Y = 5, Width = Dim.Fill(2)};
    Add(_valueField);

    _hintLabel = new Label {X = labelX, Y = 7, Width = Dim.Fill(2), Height = 2};
    Add(_hintLabel);

    _servicesCheckBox = new CheckBox
    {
      X = labelX,
      Y = 10,
      Text = "Also _apply to newly started services (until reboot)",
    };
    Add(_servicesCheckBox);
    _scopeSelector.ValueChanged += (_, _) => UpdateHint();
    UpdateHint();

    var saveButton = new Button {Text = "Save"};
    saveButton.Accepting += (_, e) =>
    {
      OnSave();
      e.Handled = true;
    };

    var cancelButton = new Button {Text = "Cancel"};
    cancelButton.Accepting += (_, e) =>
    {
      this.App?.RequestStop(this);
      e.Handled = true;
    };

    AddButton(cancelButton);
    AddButton(saveButton);

    Initialized += (_, _) => _nameField.SetFocus();
  }

  private EnvironmentVariableScope SelectedScope => Scopes[_scopeSelector.Value ?? 0];

  public override void InitData(EnvironmentVariableInput data)
  {
    _scopeSelector.Value = Array.IndexOf(Scopes, data.Scope);
    _scopeSelector.Enabled = false;
    _nameField.Text = data.Name;
    _valueField.Text = data.Value;
  }

  private void UpdateHint() => _hintLabel.Text = SelectedScope == EnvironmentVariableScope.User
    ? "$NAME inserts another variable, e.g. $HOME/bin:$PATH.\nUse \\$ for a literal dollar sign."
    : "The value is used literally. $NAME is not replaced.\nNeeds root or passwordless sudo.";

  private void OnSave()
  {
    var name = _nameField.Text.Trim();
    var value = _valueField.Text; // spaces may be intended
    try
    {
      EnvironmentFileEditor.Validate(
        SelectedScope == EnvironmentVariableScope.User ? EnvironmentFileFormat.Shell : EnvironmentFileFormat.PamEnvironment,
        name, value);
    }
    catch (ArgumentException ex)
    {
      MessageBox.ErrorQuery(this.App!, "Validation Error", ex.Message, "OK");
      return;
    }

    Result = new EnvironmentVariableInput(SelectedScope, name, value, _servicesCheckBox.Value == CheckState.Checked);
    this.App?.RequestStop(this);
  }
}
