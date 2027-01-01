using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Dialog with labelled input fields below each other. Add the fields, call <see cref="Run"/>,
/// and read the values from the fields.
/// </summary>
public class FormDialog : Dialog
{
  private const int LabelX = 2;

  private readonly int _fieldX;
  private View? _firstField;
  private int _nextY = 1;
  private bool _isConfirmed;

  /// <param name="title">Title of the dialog</param>
  /// <param name="confirmText">Text of the button that accepts the input</param>
  /// <param name="labelWidth">Space for the labels</param>
  /// <param name="validate">Returns an error message, or null if the input is valid</param>
  public FormDialog(string title, string confirmText, int labelWidth = 14, Func<string?>? validate = null)
  {
    HotKeySpecifier = TuiHelper.NoHotKey; // names and paths may contain underscores
    Title = title;
    Width = 76;
    _fieldX = LabelX + labelWidth;
    Validate = validate;

    AddButton("Cancel", () => this.App?.RequestStop(this));
    AddButton(confirmText, Confirm);
    Initialized += (_, _) =>
    {
      _firstField?.SetFocus();
      // Otherwise the text is selected, and typing would replace a prepared path.
      if (_firstField is TextField textField)
        textField.InvokeCommand(Command.RightEnd);
    };
  }

  /// <summary>
  /// Returns an error message, or null if the input is valid
  /// </summary>
  protected Func<string?>? Validate { get; init; }

  public TextField AddTextField(string label, string value = "", bool isSecret = false) =>
    AddField(label, new TextField {Width = Dim.Fill(2), Text = value, Secret = isSecret});

  public ComboBox AddComboBox(string label, IEnumerable<string> items, string selected, bool isEditable = false, Dim? width = null) =>
    AddField(label, new ComboBox(items, selected, isEditable) {Width = width ?? 30});

  public CheckBox AddCheckBox(string text, bool isChecked = false)
  {
    var checkBox = new CheckBox {X = _fieldX, Y = _nextY, Text = text, Value = isChecked ? CheckState.Checked : CheckState.UnChecked};
    AddView(checkBox, 2);
    return checkBox;
  }

  /// <summary>
  /// Adds several short check boxes with a common label next to each other
  /// </summary>
  public IReadOnlyList<CheckBox> AddCheckBoxRow(string label, params (string Text, bool IsChecked)[] items)
  {
    Add(new Label {X = LabelX, Y = _nextY, Text = label});
    return AddCheckBoxRow(items);
  }

  /// <summary>
  /// Adds several short check boxes next to each other
  /// </summary>
  public IReadOnlyList<CheckBox> AddCheckBoxRow(params (string Text, bool IsChecked)[] items)
  {
    var checkBoxes = new List<CheckBox>();
    foreach (var (text, isChecked) in items)
    {
      var x = checkBoxes.Count == 0 ? _fieldX : Pos.Right(checkBoxes[^1]) + 2;
      checkBoxes.Add(new CheckBox {X = x, Y = _nextY, Text = text, Value = isChecked ? CheckState.Checked : CheckState.UnChecked});
      AddView(checkBoxes[^1], 0);
    }

    _nextY += 2;
    Height = _nextY + 5;
    return checkBoxes;
  }

  /// <summary>
  /// Adds an explanation. Lines must not be longer than 68 characters.
  /// </summary>
  public void AddHint(string text)
  {
    var lines = text.Split('\n').Length;
    AddView(new Label {HotKeySpecifier = TuiHelper.NoHotKey, X = LabelX, Y = _nextY, Width = Dim.Fill(2), Height = lines, Text = text}, lines + 1);
  }

  /// <summary>
  /// Shows the dialog
  /// </summary>
  /// <returns>Whether the user has confirmed valid input</returns>
  public bool Run(IApplication app)
  {
    app.Run(this);
    return _isConfirmed;
  }

  /// <summary>
  /// Called for Enter in a field. As in <see cref="InitializableDialog{TResult}"/>, only the button decides
  /// whether the dialog is closed.
  /// </summary>
  protected override bool OnAccepting(CommandEventArgs args)
  {
    // Enter in an open drop-down list only selects an item. In an editable field it confirms, as in a text field.
    if (args.Context?.Source is { } reference && reference.TryGetTarget(out var source) && source is DropDownList {ReadOnly: true} or ListView)
      return true;

    DefaultAcceptView?.InvokeCommand(Command.Accept);
    return true;
  }

  private void Confirm()
  {
    if (Validate?.Invoke() is { } error)
    {
      MessageBox.ErrorQuery(this.App!, "Validation Error", error, "OK");
      return;
    }

    _isConfirmed = true;
    this.App?.RequestStop(this);
  }

  private TField AddField<TField>(string label, TField field) where TField : View
  {
    Add(new Label {X = LabelX, Y = _nextY, Text = label});
    field.X = _fieldX;
    field.Y = _nextY;
    AddView(field, 2);
    _firstField ??= field;
    return field;
  }

  private void AddView(View view, int height)
  {
    Add(view);
    _nextY += height;
    Height = _nextY + 5; // border and buttons
  }

  private void AddButton(string text, Action action)
  {
    var button = new Button {Text = text};
    button.Accepting += (_, e) =>
    {
      action();
      e.Handled = true;
    };
    AddButton(button);
  }
}
