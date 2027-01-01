using LinuxCommanderEx.Core.Features.EnvironmentVariables;
using LinuxCommanderEx.Tui.Infrastructure;
using Microsoft.Extensions.Logging;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// View for showing, adding, changing and deleting system-wide and user-specific environment variables
/// </summary>
public class EnvironmentVariablesView : BaseView
{
  private readonly IServiceProvider _serviceProvider;
  private readonly IEnvironmentVariableService _service;
  private readonly ILogger<EnvironmentVariablesView> _logger;
  private readonly Label _statusLabel;
  private readonly ListTable<EnvironmentVariable> _table;
  private readonly ReadOnlyTextView _detailsView;
  private readonly CancellationTokenSource _disposeCts = new();

  private bool _isBusy;

  public EnvironmentVariablesView(IServiceProvider serviceProvider, IEnvironmentVariableService service,
    ILogger<EnvironmentVariablesView> logger)
  {
    _serviceProvider = serviceProvider;
    _service = service;
    _logger = logger;

    Title = "Environment Variables";

    _statusLabel = new Label {X = 0, Y = 0, Width = Dim.Fill()};

    // The widths are limited to keep all columns visible; the details show the full text
    _table = new ListTable<EnvironmentVariable>("Variables", GetKey, new Dictionary<string, Func<EnvironmentVariable, object>>
    {
      ["Scope"] = v => v.Scope,
      ["Name"] = v => v.Name,
      ["Value"] = v => v.Value.ReplaceLineEndings(" "),
      ["Current"] = v => FormatCurrent(v).ReplaceLineEndings(" "),
      ["Defined in"] = v => v.File?.Path ?? "(login session)",
    }).WithMaxWidth("Name", 24).WithMaxWidth("Value", 26).WithMaxWidth("Current", 30);
    _table.Y = 1;
    _table.Width = Dim.Fill();
    _table.Height = Dim.Fill(8);
    _table.SelectedItemChanged += UpdateDetails;
    _table.Accepting += (_, e) =>
    {
      e.Handled = true;
      _ = EditAsync();
    };

    _detailsView = new ReadOnlyTextView
    {
      X = 0,
      Y = Pos.Bottom(_table),
      Width = Dim.Fill(),
      Height = Dim.Fill(2),
      Title = "Details",
      BorderStyle = LineStyle.Single,
    };

    Add(_statusLabel, _table, _detailsView);
    ResizablePanes.Connect(Orientation.Vertical, reserved: 3, _table, _detailsView); // 3 for status and buttons

    var addButton = AddActionButton("_Add", 1, AddAsync);
    var editButton = AddActionButton("_Edit", Pos.Right(addButton) + 1, EditAsync);
    var deleteButton = AddActionButton("_Delete", Pos.Right(editButton) + 1, DeleteAsync);
    AddActionButton("_Refresh", Pos.Right(deleteButton) + 1, () => RunAsync(_ => Task.CompletedTask));

    // Load once the view is part of the running UI, not while it is still being constructed
    Initialized += async (_, _) => await RunAsync(_ => Task.CompletedTask);
  }

  private static string GetKey(EnvironmentVariable variable) => $"{variable.Scope}|{variable.File?.Path}|{variable.Name}";

  private Button AddActionButton(string text, Pos x, Func<Task> action)
  {
    var button = new Button {X = x, Y = Pos.AnchorEnd(1), Text = text};
    button.Accepting += (_, e) =>
    {
      e.Handled = true;

      // The button takes the focus after this event. Run the action in the next iteration of the main loop,
      // so that the table gets the focus back and the keys work on the selected row again.
      // Neither Invoke nor Task.Yield would defer it: both continue immediately on the UI thread.
      this.App!.AddTimeout(TimeSpan.Zero, () =>
      {
        _ = RunButtonActionAsync(action);
        return false; // do not repeat
      });
    };
    Add(button);
    return button;
  }

  private async Task RunButtonActionAsync(Func<Task> action)
  {
    if (_disposeCts.IsCancellationRequested) return;

    _table.SetFocus();
    await action();
  }

  private async Task AddAsync()
  {
    if (_isBusy) return;

    var input = this.App!.RunDialog<EnvironmentVariableEditDialog, EnvironmentVariableInput>(
      _serviceProvider, null, "Add Environment Variable");
    if (input != null)
    {
      await RunAsync(token => _service.AddAsync(input.Scope, input.Name, input.Value, token), input.Name, new FollowUp(
        EnvironmentVariableEvaluator.CreateExportCommand(input.Scope, input.Name, input.Value),
        input.ApplyToServices ? token => _service.ApplyToServicesAsync(input.Scope, input.Name, input.Value, token) : null));
    }
  }

  private async Task EditAsync()
  {
    if (_isBusy || GetSelectedEditable() is not { } variable) return;

    var input = this.App!.RunDialog<EnvironmentVariableEditDialog, EnvironmentVariableInput>(
      _serviceProvider, new EnvironmentVariableInput(variable.Scope, variable.Name, variable.Value), "Edit Environment Variable");
    if (input is null) return;

    var isRenamed = input.Name != variable.Name;
    var isChanged = isRenamed || input.Value != variable.Value;
    if (!isChanged && !input.ApplyToServices) return;

    var command = EnvironmentVariableEvaluator.CreateExportCommand(input.Scope, input.Name, input.Value);
    if (isRenamed)
      command = $"unset {variable.Name}; {command}";

    await RunAsync(
      token => isChanged ? _service.UpdateAsync(variable, input.Name, input.Value, token) : Task.CompletedTask,
      input.Name,
      new FollowUp(command, input.ApplyToServices ? ApplyToServicesAsync : null));

    async Task ApplyToServicesAsync(CancellationToken token)
    {
      if (isRenamed)
        await _service.ApplyToServicesAsync(input.Scope, variable.Name, null, token);
      await _service.ApplyToServicesAsync(input.Scope, input.Name, input.Value, token);
    }
  }

  private async Task DeleteAsync()
  {
    if (_isBusy || GetSelectedEditable() is not { } variable) return;

    var answer = MessageBox.Query(this.App!, "Confirm Delete",
      $"Delete the variable '{variable.Name}' from {variable.File!.Path}?\n\n"
      + "'Yes + Services' also removes it for newly started services.",
      "Yes", "Yes + Services", "No");
    if (answer is 0 or 1)
    {
      await RunAsync(token => _service.DeleteAsync(variable, token), null, new FollowUp(
        $"unset {variable.Name}",
        answer == 1 ? token => _service.ApplyToServicesAsync(variable.Scope, variable.Name, null, token) : null));
    }
  }

  private EnvironmentVariable? GetSelectedEditable()
  {
    var variable = _table.SelectedItem;
    if (variable is null or { IsEditable: true })
      return variable;

    MessageBox.Query(this.App!, "Read-only", variable.File is null
      ? $"'{variable.Name}' is set at login, but not in a file managed here.\nAdd a variable with this name to override it."
      : $"The definition of '{variable.Name}' is too complex to be edited here.\nEdit {variable.File.Path} instead.", "OK");
    return null;
  }

  /// <summary>
  /// Executes a change and reloads the variables, also after an error. Cancelled when the view is disposed.
  /// </summary>
  /// <param name="change">The change to execute</param>
  /// <param name="nameToSelect">The variable to select afterwards; null keeps the selected row</param>
  /// <param name="followUp">What to do after a successful change</param>
  private async Task RunAsync(Func<CancellationToken, Task> change, string? nameToSelect = null, FollowUp? followUp = null)
  {
    if (_isBusy) return;

    _isBusy = true;
    var cancellationToken = _disposeCts.Token;
    try
    {
      _statusLabel.Text = "Loading...";
      Exception? changeError = null;
      Exception? servicesError = null;
      try
      {
        await change(cancellationToken);
      }
      catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
      {
        _logger.LogError(ex, "Error changing an environment variable");
        changeError = ex;
      }

      if (changeError is null && followUp?.ApplyToServices is { } applyToServices)
      {
        try
        {
          await applyToServices(cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
          _logger.LogError(ex, "Error applying an environment variable to services");
          servicesError = ex;
        }
      }

      var variables = await _service.GetAllAsync(cancellationToken);

      // A command that is already running is not aborted, so the view may be disposed by now
      cancellationToken.ThrowIfCancellationRequested();

      ShowVariables(variables, nameToSelect);
      _statusLabel.Text = "Current: = as defined, ≠ differs, ? cannot be checked";
      if (changeError != null)
        MessageBox.ErrorQuery(this.App!, "Error", changeError.Message, "OK");
      else if (followUp != null)
        ShowFollowUp(followUp, servicesError);
    }
    catch (Exception) when (cancellationToken.IsCancellationRequested)
    {
      _logger.LogInformation("Loading environment variables cancelled");
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Error loading environment variables");
      ShowVariables([], null);
      _statusLabel.Text = "Loading failed.";
      _detailsView.Text = $"Error: {ex.Message}";
    }
    finally
    {
      _isBusy = false;
    }
  }

  /// <summary>
  /// Explains where a saved change is effective, and offers the command for shells that are already open
  /// </summary>
  private void ShowFollowUp(FollowUp followUp, Exception? servicesError)
  {
    if (servicesError != null)
    {
      MessageBox.ErrorQuery(this.App!, "Services not updated",
        $"The change was saved, but not applied to services.\n{servicesError.Message}", "OK");
    }

    var services = followUp.ApplyToServices != null && servicesError is null
      ? "Services started from now on use it, too.\n"
      : string.Empty;
    var answer = MessageBox.Query(this.App!, "Saved",
      $"The change takes effect at the next login.\n{services}"
      + $"Open terminals and running programs are not changed.\nTo update an open shell, run there:\n\n{followUp.ShellCommand}",
      "Copy Command", "OK");

    if (answer == 0 && this.App!.Clipboard?.TrySetClipboardData(followUp.ShellCommand) != true)
      MessageBox.ErrorQuery(this.App!, "Copy Command",
        $"The clipboard is not available here. Select the command with the mouse\n(in most terminals with Shift pressed) and copy it:\n\n{followUp.ShellCommand}", "OK");
  }

  private void ShowVariables(List<EnvironmentVariable> variables, string? nameToSelect)
  {
    var toSelect = nameToSelect is null
      ? null
      : variables.Find(v => v.Name == nameToSelect && v.Scope != EnvironmentVariableScope.Session);
    _table.SetItems(variables, toSelect is null ? null : GetKey(toSelect));
    UpdateDetails();
  }

  private void UpdateDetails()
  {
    _detailsView.Text = _table.SelectedItem is not { } variable
      ? string.Empty
      : $"""
         {variable.Name} ({(variable.IsEditable ? "editable" : "read-only")})
         Defined: {(variable.File is null ? "(login session)" : variable.Value)}
         Current: {variable.CurrentValue ?? "(not set)"}
         {GetStateHint(variable)}
         """;
  }

  private static string FormatCurrent(EnvironmentVariable variable) => variable.State switch
  {
    EnvironmentVariableState.Matches => "=",
    EnvironmentVariableState.NotSet => "≠ (not set)",
    EnvironmentVariableState.Differs => $"≠ {variable.CurrentValue}",
    _ => $"? {variable.CurrentValue ?? "(not set)"}",
  };

  private static string GetStateHint(EnvironmentVariable variable) => variable.State switch
  {
    EnvironmentVariableState.NotSet => "Not applied yet: log in or connect again.",
    EnvironmentVariableState.Differs => "Not applied yet (log in or connect again), or changed by another file.",
    EnvironmentVariableState.Unknown when variable.IsEditable => "Cannot be checked: only set in interactive shells.",
    EnvironmentVariableState.Unknown => "Cannot be checked: the definition is too complex.",
    _ => string.Empty,
  };

  /// <summary>
  /// Steps after a change was saved
  /// </summary>
  /// <param name="ShellCommand">The command that makes the change in an open shell</param>
  /// <param name="ApplyToServices">Applies the change to new services, or null if not requested</param>
  private sealed record FollowUp(string ShellCommand, Func<CancellationToken, Task>? ApplyToServices);

  /// <inheritdoc />
  protected override void Dispose(bool disposing)
  {
    // Dispose may be called twice (by MainWindow and by the DI container)
    if (disposing && !_disposeCts.IsCancellationRequested)
    {
      _disposeCts.Cancel();
      _disposeCts.Dispose();
    }

    base.Dispose(disposing);
  }
}
