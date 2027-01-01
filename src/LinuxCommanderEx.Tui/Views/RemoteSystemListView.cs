using LinuxCommanderEx.Core.Configuration;
using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Tui.Infrastructure;
using Microsoft.Extensions.Logging;
using Terminal.Gui;
using Terminal.Gui.App;  
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using LinuxCommanderEx.Tui;
using Terminal.Gui.Drawing;

namespace LinuxCommanderEx.Tui.Views;

public class RemoteSystemListView : BaseView
{
  private readonly RemoteSystemConfigService _configService;
  private readonly CommandExecutorProvider _executorProvider;
  private readonly ILogger<SshCommandExecutor> _sshLogger;
  private readonly HostKeyVerifier _hostKeyVerifier;
  private readonly ListView _systemListView;
  private readonly ReadOnlyTextView _detailsView;

  private List<RemoteSystemConfig> _systems = new();
  private RemoteSystemConfig? _selectedSystem;
  private readonly IServiceProvider _serviceProvider;

  /// <summary>
  /// Raised after the application was switched to the selected remote system
  /// </summary>
  public event EventHandler? SystemSelected;

  public RemoteSystemListView(IServiceProvider serviceProvider,
    RemoteSystemConfigService configService,
    CommandExecutorProvider executorProvider,
    ILogger<SshCommandExecutor> sshLogger,
    HostKeyVerifier hostKeyVerifier)
  {
    _serviceProvider = serviceProvider;
    _configService = configService;
    _executorProvider = executorProvider;
    _sshLogger = sshLogger;
    _hostKeyVerifier = hostKeyVerifier;

    Title = "Remote System Configuration";
    X = 0;
    Y = 0;
    Width = Dim.Fill();
    Height = Dim.Fill();

    // System List
    _systemListView = new ListView
    {
      X = 0,
      Y = 0,
      Title = "Remote Systems:",
      BorderStyle = LineStyle.Single,
      Width = Dim.Percent(40),
      Height = Dim.Fill() - 3
    };
    
    _systemListView.ViewportSettings |= ViewportSettingsFlags.HasVerticalScrollBar;
    _systemListView.ValueChanged += OnSystemSelected;
    // Enter or double-click
    _systemListView.Accepting += (_, e) =>
    {
      e.Handled = true;
      if (!IsBelowLastSystem(e.Context?.Binding))
        OnSelectAndUse();
    };
    
    Add(_systemListView);

    // Details Panel
    _detailsView = new ReadOnlyTextView
    {
      X = Pos.Right(_systemListView),
      Y = 0,
      Title = "Details",
      BorderStyle = LineStyle.Single,
      Width = Dim.Fill(),
      Height = Dim.Fill() - 3
    };
    Add(_detailsView);
    ResizablePanes.Connect(Orientation.Horizontal, reserved: 0, _systemListView, _detailsView);

    // Buttons
    var buttonY = Pos.AnchorEnd(1);

    var addButton = new Button
    {
      X = 1,
      Y = buttonY,
      Text = "Add"
    };
    addButton.Accepting += (_, e) =>
    {
      OnAdd();
      e.Handled = true;
    };
    Add(addButton);

    var editButton = new Button
    {
      X = Pos.Right(addButton) + 1,
      Y = buttonY,
      Text = "Edit"
    };
    editButton.Accepting += (_, e) =>
    {
      OnEdit();
      e.Handled = true;
    };
    Add(editButton);

    var copyButton = new Button
    {
      X = Pos.Right(editButton) + 1,
      Y = buttonY,
      Text = "Copy and Edit"
    };
    copyButton.Accepting += (_, e) =>
    {
      OnCopyAndEdit();
      e.Handled = true;
    };
    Add(copyButton);

    var deleteButton = new Button
    {
      X = Pos.Right(copyButton) + 1,
      Y = buttonY,
      Text = "Delete"
    };
    deleteButton.Accepting += (_, e) =>
    {
      OnDelete();
      e.Handled = true;
    };
    Add(deleteButton);

    var testButton = new Button
    {
      X = Pos.Right(deleteButton) + 1,
      Y = buttonY,
      Text = "Test"
    };
    testButton.Accepting += (_, e) =>
    {
      OnTestConnection();
      e.Handled = true;
    };
    Add(testButton);

    var selectButton = new Button
    {
      X = Pos.Right(testButton) + 1,
      Y = buttonY,
      Text = "Select"
    };
    selectButton.Accepting += (_, e) =>
    {
      OnSelectAndUse();
      e.Handled = true;
    };
    Add(selectButton);

    LoadSystems();
  }

  /// <summary>
  /// The list also accepts a double-click on the empty area below its items
  /// </summary>
  private bool IsBelowLastSystem(ICommandBinding? binding) =>
    binding is MouseBinding { MouseEvent.Position: { } position } &&
    position.Y + _systemListView.Viewport.Y >= _systems.Count;

  private void LoadSystems()
  {
    var previousIndex = _systemListView.SelectedItem ?? 0;
    _systems = _configService.LoadAll();

    _systemListView.Source = new SystemListSource(_systems.Select(ManagedSystem.FromConfig).ToList());

    if (_systems.Count == 0)
    {
      _detailsView.Text = "No remote systems configured.\nClick 'Add' to create a new configuration.";
      _selectedSystem = null;
    }
    else
    {
      // Always select a system, so that Enter works immediately
      var index = Math.Clamp(previousIndex, 0, _systems.Count - 1);
      _systemListView.SelectedItem = index;
      _selectedSystem = _systems[index];
      UpdateDetailsView();
    }
  }

  private void OnSystemSelected(object? sender, ValueChangedEventArgs<int?> e)
  {
    if (e.NewValue is int index && index >= 0 && index < _systems.Count)
    {
      _selectedSystem = _systems[index];
      UpdateDetailsView();
    }
  }

  private void UpdateDetailsView()
  {
    if (_selectedSystem == null)
    {
      _detailsView.Text = "";
      return;
    }

    var details = $"""
                   Name: {_selectedSystem.Name}
                   Host: {_selectedSystem.Host}
                   Username: {_selectedSystem.Username}
                   Port: {_selectedSystem.Port}
                   Private Key Path: {_selectedSystem.PrivateKeyPath ?? "(not set)"}
                   Password: {(string.IsNullOrEmpty(_selectedSystem.Password) ? "(not set)" : "********")}
                   Host Key: {(string.IsNullOrWhiteSpace(_selectedSystem.HostKey) ? "(not set, known_hosts is used)" : _selectedSystem.HostKey)}

                   Authentication Method: {GetAuthMethod(_selectedSystem)}
                   """;

    _detailsView.Text = details;
  }

  private string GetAuthMethod(RemoteSystemConfig config)
  {
    if (!string.IsNullOrEmpty(config.PrivateKeyPath))
      return "SSH Key";
    if (!string.IsNullOrEmpty(config.Password))
      return "Password";
    return "Not configured";
  }

  private void OnAdd()
  {
    var result =
      this.App!.RunDialog<RemoteSystemEditDialog, RemoteSystemConfig>(_serviceProvider, null, "Add Remote System");

    if (result != null)
      Save(() => _configService.Add(result), "Remote system added successfully.");
  }

  private void Save(Action change, string successMessage)
  {
    try
    {
      change();
    }
    catch (Exception ex)
    {
      MessageBox.ErrorQuery(this.App!, "Error", $"Failed to save the remote systems: {ex.Message}", "OK");
      return;
    }

    LoadSystems();
    MessageBox.Query(this.App!, "Success", successMessage, "OK");
  }

  private void OnEdit()
  {
    if (_selectedSystem is not { } system) return;

    var result =
      this.App!.RunDialog<RemoteSystemEditDialog, RemoteSystemConfig>(_serviceProvider, system, "Edit Remote System");

    if (result != null)
      Save(() => _configService.Update(system, result), "Remote system updated successfully.");
  }

  /// <summary>
  /// Edits a copy of the selected system. The copy is only added if the dialog is saved.
  /// </summary>
  private void OnCopyAndEdit()
  {
    if (_selectedSystem is not { } system) return;

    var result = this.App!.RunDialog<RemoteSystemEditDialog, RemoteSystemConfig>(_serviceProvider,
      _configService.CreateCopy(system), "Copy Remote System");

    if (result != null)
      Save(() => _configService.Add(result), "Remote system copied successfully.");
  }

  private void OnDelete()
  {
    if (_selectedSystem is not { } system) return;

    var result = MessageBox.Query(this.App!, "Confirm Delete",
      $"Are you sure you want to delete the remote system '{system.GetDisplayText()}'?",
      "Yes", "No");

    if (result == 0)
      Save(() => _configService.Delete(system), "Remote system deleted successfully.");
  }

  private async void OnTestConnection()
  {
    if (_selectedSystem is not { } system) return;

    try
    {
      await _configService.TestConnectionAsync(system, _sshLogger, _hostKeyVerifier);

      MessageBox.Query(this.App!, "Connection Test",
        $"Successfully connected to {system.Host}!",
        "OK");
    }
    catch (Exception ex)
    {
      MessageBox.ErrorQuery(this.App!, "Connection Test Error",
        $"Error testing connection: {ex.Message}",
        "OK");
    }
  }

  private void OnSelectAndUse()
  {
    if (_selectedSystem == null || !ConnectDialog.Run(this.App!, _executorProvider, _selectedSystem)) return;

    SystemSelected?.Invoke(this, EventArgs.Empty);
  }
}