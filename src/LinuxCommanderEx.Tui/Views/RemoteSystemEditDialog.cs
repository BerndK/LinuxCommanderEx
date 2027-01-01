using LinuxCommanderEx.Core.Configuration;
using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Tui.Infrastructure;
using Terminal.Gui;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

public class RemoteSystemEditDialog : InitializableDialog<RemoteSystemConfig>
{
  private readonly TextField _nameField;
  private readonly TextField _hostField;
  private readonly TextField _usernameField;
  private readonly TextField _portField;
  private readonly TextField _privateKeyPathField;
  private readonly TextField _passwordField;
  private readonly TextField _hostKeyField;
  private readonly RemoteSystemConfigService _configService;
  private readonly Button _saveButton;
  private RemoteSystemConfig? _originalConfig;

  public RemoteSystemEditDialog(RemoteSystemConfigService configService)
  {
    _configService = configService;
    Title = "Remote System Configuration";
    Width = 76;
    Height = 24;

    // Layout-Konfiguration
    const int labelX = 2;
    const int fieldX = 20;
    const int fieldWidth = 51; // a fingerprint fits
    const int portFieldWidth = 10;
    const int browseButtonWidth = 3;
    const int verticalSpacing = 1;
    Pos currentY = 1;

    // Name field
    var nameLabel = new Label {X = labelX, Y = currentY, Text = "Name:"};
    Add(nameLabel);
    _nameField = new TextField
    {
      X = fieldX,
      Y = currentY,
      Width = fieldWidth,
    };
    Add(_nameField);
    _nameField.HasFocusChanged += (sender, args) =>
    {
      if (_hostField != null) //avoid warning when the field is not yet initialized
      {
        //copy name to host (if empty)
        if (!args.NewValue && string.IsNullOrEmpty(_hostField.Text))
          _hostField.Text = _nameField.Text;
      }
    };

    currentY = Pos.Bottom(_nameField) + verticalSpacing;

    // Host field
    var hostLabel = new Label {X = labelX, Y = currentY, Text = "Host:"};
    Add(hostLabel);
    _hostField = new TextField
    {
      X = fieldX,
      Y = currentY,
      Width = fieldWidth,
    };
    Add(_hostField);
    currentY = Pos.Bottom(_hostField) + verticalSpacing;

    // Username field
    var usernameLabel = new Label {X = labelX, Y = currentY, Text = "Username:"};
    Add(usernameLabel);
    _usernameField = new TextField
    {
      X = fieldX,
      Y = currentY,
      Width = fieldWidth,
    };
    Add(_usernameField);
    currentY = Pos.Bottom(_usernameField) + verticalSpacing;

    // Port field
    var portLabel = new Label {X = labelX, Y = currentY, Text = "Port:"};
    Add(portLabel);
    _portField = new TextField
    {
      X = fieldX,
      Y = currentY,
      Text = "22",
      Width = portFieldWidth,
    };
    Add(_portField);
    currentY = Pos.Bottom(_portField) + verticalSpacing;

    // Private Key Path field
    var privateKeyLabel = new Label {X = labelX, Y = currentY, Text = "Private Key Path:"};
    Add(privateKeyLabel);
    _privateKeyPathField = new TextField
    {
      X = fieldX,
      Y = currentY,
      Width = fieldWidth - browseButtonWidth - 1,
    };
    Add(_privateKeyPathField);

    var browseButton = new Button
    {
      X = Pos.Right(_privateKeyPathField) + 1,
      Y = currentY,
      Width = browseButtonWidth,
      Text = "...",
      NoDecorations = true,
      NoPadding = true,
    };
    browseButton.Accepting += (_, e) =>
    {
      OnBrowsePrivateKey();
      e.Handled = true;
    };
    Add(browseButton);
    currentY = Pos.Bottom(_privateKeyPathField) + verticalSpacing;

    // Password field (optional)
    var passwordLabel = new Label {X = labelX, Y = currentY, Text = "Password:"};
    Add(passwordLabel);
    _passwordField = new TextField
    {
      X = fieldX,
      Y = currentY,
      Width = fieldWidth,
      Secret = true,
    };
    Add(_passwordField);
    currentY = Pos.Bottom(_passwordField) + verticalSpacing;

    // Host key field (optional)
    var hostKeyLabel = new Label {X = labelX, Y = currentY, Text = "Host Key:"};
    Add(hostKeyLabel);
    _hostKeyField = new TextField
    {
      X = fieldX,
      Y = currentY,
      Width = fieldWidth,
    };
    Add(_hostKeyField);
    var hostKeyHint = new Label
    {
      HotKeySpecifier = TuiHelper.NoHotKey, // because of the underscore
      X = fieldX,
      Y = Pos.Bottom(_hostKeyField),
      Width = fieldWidth,
      Height = 2,
      Text = "Optional: SHA256 fingerprint or public key.\nLeave blank to use known_hosts, or to be asked."
    };
    Add(hostKeyHint);
    currentY = Pos.Bottom(hostKeyHint) + verticalSpacing;

    // Info label
    var infoLabel = new Label
    {
      X = labelX,
      Y = currentY,
      Width = fieldX + fieldWidth - labelX,
      Height = 2,
      Text =
        "Required: Name, Host, Username, and either a\nPrivate Key Path or a Password."
    };
    Add(infoLabel);

    // Buttons
    _saveButton = new Button {Text = "Save"};
    _saveButton.Accepting += async (_, e) =>
    {
      e.Handled = true; // must be set before the first await
      await OnSaveAsync();
    };

    var cancelButton = new Button {Text = "Cancel"};
    cancelButton.Accepting += (_, e) =>
    {
      this.App?.RequestStop(this);
      e.Handled = true;
    };

    AddButton(cancelButton);
    AddButton(_saveButton);
  }

  public override void InitData(RemoteSystemConfig config)
  {
    _nameField.Text = config?.Name ?? string.Empty;
    _hostField.Text = config?.Host ?? string.Empty;
    _usernameField.Text = config?.Username ?? string.Empty;
    _portField.Text = config?.Port.ToString() ?? "22";
    _privateKeyPathField.Text = config?.PrivateKeyPath ?? string.Empty;
    _passwordField.Text = config?.Password ?? string.Empty;
    _hostKeyField.Text = config?.HostKey ?? string.Empty;

    _originalConfig = config;
  }

  /// <summary>
  /// Lets the user select the private key file. Starts at the current key file or in the user's .ssh folder.
  /// </summary>
  private void OnBrowsePrivateKey()
  {
    using var openDialog = new OpenDialog
    {
      Title = "Select Private Key File",
      OpenMode = OpenMode.File,
      AllowsMultipleSelection = false,
      MustExist = true,
    };

    var currentPath = string.IsNullOrWhiteSpace(_privateKeyPathField.Text) ? null : UserPath.Resolve(_privateKeyPathField.Text);
    var sshFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");
    if (File.Exists(currentPath))
      openDialog.Path = currentPath;
    else if (Directory.Exists(sshFolder))
      openDialog.Path = sshFolder;

    this.App!.Run(openDialog);

    if (!openDialog.Canceled && openDialog.FilePaths.Count > 0)
      _privateKeyPathField.Text = openDialog.FilePaths[0];
  }

  private async Task OnSaveAsync()
  {
    var name = _nameField.Text?.ToString()?.Trim() ?? string.Empty;
    var host = _hostField.Text?.ToString()?.Trim() ?? string.Empty;
    var username = _usernameField.Text?.ToString()?.Trim() ?? string.Empty;
    var portText = _portField.Text?.ToString()?.Trim() ?? "22";
    var privateKeyPath = _privateKeyPathField.Text?.ToString()?.Trim();
    var password = _passwordField.Text?.ToString()?.Trim();
    var hostKey = _hostKeyField.Text?.ToString()?.Trim();

    // Validation
    if (string.IsNullOrEmpty(name))
    {
      MessageBox.ErrorQuery(this.App!, "Validation Error", "Name is required.", "OK");
      return;
    }

    if (_configService.IsNameUsed(name, _originalConfig))
    {
      MessageBox.ErrorQuery(this.App!, "Duplicate Name", $"A remote system with the name '{name}' already exists.", "OK");
      _nameField.SetFocus();
      return;
    }

    if (string.IsNullOrEmpty(host))
    {
      MessageBox.ErrorQuery(this.App!, "Validation Error", "Host is required.", "OK");
      return;
    }

    if (string.IsNullOrEmpty(username))
    {
      MessageBox.ErrorQuery(this.App!, "Validation Error", "Username is required.", "OK");
      return;
    }

    if (!int.TryParse(portText, out var port) || port <= 0 || port > 65535)
    {
      MessageBox.ErrorQuery(this.App!, "Validation Error", "Port must be a valid number between 1 and 65535.", "OK");
      return;
    }

    if (string.IsNullOrEmpty(privateKeyPath) && string.IsNullOrEmpty(password))
    {
      MessageBox.ErrorQuery(this.App!, "Validation Error", "Either Private Key Path or Password must be provided.",
        "OK");
      return;
    }

    // The key of the previous host would be refused
    if (_originalConfig is { } original && hostKey == original.HostKey?.Trim()
        && !string.Equals(host, original.Host, StringComparison.OrdinalIgnoreCase))
      hostKey = null;

    if (!string.IsNullOrEmpty(hostKey))
    {
      hostKey = HostKey.ParseFingerprint(hostKey);
      if (hostKey is null)
      {
        MessageBox.ErrorQuery(this.App!, "Validation Error",
          "The host key must be a SHA256 fingerprint (SHA256:...) or a public key (ssh-ed25519 AAAA...).\nLeave it blank to use known_hosts, or to be asked.", "OK");
        _hostKeyField.SetFocus();
        return;
      }
    }

    if (HostNames.IsShortName(host))
    {
      if (await SelectHostNameAsync(host) is not { } selectedHost) return;
      host = selectedHost;
    }

    if (!string.IsNullOrEmpty(password) && !ConfirmPlainTextPassword(hasPrivateKey: !string.IsNullOrEmpty(privateKeyPath)))
    {
      _passwordField.SetFocus();
      return;
    }

    // Create result
    Result = new RemoteSystemConfig
    {
      Name = name,
      Host = host,
      Username = username,
      Port = port,
      PrivateKeyPath = string.IsNullOrEmpty(privateKeyPath) ? null : privateKeyPath,
      Password = string.IsNullOrEmpty(password) ? null : password,
      HostKey = string.IsNullOrEmpty(hostKey) ? null : hostKey
    };

    this.App?.RequestStop(this);
  }

  /// <summary>
  /// Warns that the password is not encrypted
  /// </summary>
  /// <returns>Whether to save it anyway</returns>
  private bool ConfirmPlainTextPassword(bool hasPrivateKey)
  {
    var advice = hasPrivateKey
      ? "It is not needed, because the private key is used.\nPlease clear the password."
      : "Please use a private key file instead.";
    return MessageBox.Query(this.App!, "Password Is Not Encrypted",
      $"The password is stored as plain text in\n{RemoteSystemConfigService.FileName} in your user folder.\n\n{advice}",
      "Save Anyway", "Back") == 0; // the last button is the default
  }

  /// <summary>
  /// Offers to use the full name of the host, because connecting with a short name is often slower
  /// </summary>
  /// <returns>The host name to save, or null to continue editing</returns>
  private async Task<string?> SelectHostNameAsync(string host)
  {
    var title = Title;
    Title = $"Looking up {host} ...";
    _saveButton.Enabled = false;
    var fullName = await HostNames.FindFullNameAsync(host);
    if (!IsRunning) return null; // cancelled in the meantime

    Title = title;
    _saveButton.Enabled = true;
    if (fullName is null) return host;

    return MessageBox.Query(this.App!, "Use Full Host Name?",
      $"The full name of '{host}' is '{fullName}'.\nConnecting is often faster with the full name.",
      "Keep Short Name", "Use Full Name") switch // the last button is the default
    {
      0 => host,
      1 => fullName,
      _ => null
    };
  }
}
