using LinuxCommanderEx.Core.Configuration;
using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Tui.Infrastructure;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Small popup that is shown while the connection to another system is opened
/// </summary>
public class ConnectDialog : Dialog
{
  private readonly CancellationTokenSource _cts = new();
  private readonly Func<CancellationToken, Task> _connect;
  private Task? _connectTask;

  private ConnectDialog(string systemText, Func<CancellationToken, Task> connect)
  {
    _connect = connect;
    HotKeySpecifier = TuiHelper.NoHotKey;
    Title = "Connect";
    Width = Math.Clamp(systemText.Length + 26, 40, 76);
    Height = 8;

    var spinner = new SpinnerView {X = 1, Y = 1, Width = 1, Height = 1, AutoSpin = true};
    var label = new Label
    {
      HotKeySpecifier = TuiHelper.NoHotKey, X = 3, Y = 1, Width = Dim.Fill(1), Height = 1,
      Text = $"Connecting to {systemText} ..."
    };
    Add(spinner, label);

    var cancelButton = new Button {Text = "Cancel"};
    cancelButton.Accepting += (_, e) =>
    {
      e.Handled = true;
      this.App?.RequestStop(this);
    };
    AddButton(cancelButton);

    Initialized += (_, _) => Start();
  }

  /// <summary>
  /// Connects to a remote system and uses it. If this fails, an error is shown and the current system is still used.
  /// </summary>
  /// <returns>Whether the remote system is used now</returns>
  public static bool Run(IApplication app, CommandExecutorProvider provider, RemoteSystemConfig config)
  {
    var systemText = config.GetDisplayText();
    using var dialog = new ConnectDialog(systemText, token => provider.UseSshAsync(config, token));
    app.Run(dialog);

    if (dialog._connectTask is not { IsCompleted: true } task)
    {
      dialog._cts.Cancel(); // closed with Cancel or Escape
      return false;
    }

    if (task.IsCompletedSuccessfully) return true;

    if (task.Exception is { } exception)
      MessageBox.ErrorQuery(app, "Connection Failed", $"{systemText}\n\n{exception.GetBaseException().Message}", "OK");
    return false;
  }

  private void Start()
  {
    var app = this.App!;
    _connectTask = _connect(_cts.Token);

    app.AddTimeout(TimeSpan.FromMilliseconds(50), () =>
    {
      if (_cts.IsCancellationRequested) return false;
      if (!_connectTask.IsCompleted) return true;

      if (IsRunning)
        app.RequestStop(this);
      return false;
    });
  }
}
