using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Tui.Infrastructure;
using Microsoft.Extensions.Logging;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Opens a shell on the managed system. The shell uses the complete console.
/// </summary>
public class TerminalView : ManagementView
{
  private readonly CommandExecutorProvider _provider;
  private readonly ScenarioNavigator _navigator;
  private readonly TextField _folderField;

  public TerminalView(CommandExecutorProvider provider, ScenarioNavigator navigator, ILogger<TerminalView> logger) : base("Terminal", 1, logger)
  {
    _provider = provider;
    _navigator = navigator;

    _folderField = new TextField {X = 9, Y = 1, Width = Dim.Fill(1), Text = navigator.LastFolder ?? ""};
    _folderField.Accepting += (_, e) =>
    {
      e.Handled = true;
      _ = OpenAsync();
    };
    Content.Add(
      new Label {X = 0, Y = 1, Text = "Folder:"},
      _folderField,
      new Label
      {
        X = 0, Y = 3, Width = Dim.Fill(), Height = 6,
        Text = """
               The shell uses the whole window. This application continues when you
               close it with 'exit' or Ctrl+D.

               Without a folder, the shell starts in your home folder. The folder that
               was shown last in the view 'Files' is suggested.
               """
      });

    AddButtons(1, "", ("_Open Terminal", OpenAsync));
  }

  protected override Task<string> LoadAsync(CancellationToken cancellationToken)
  {
    _folderField.SetFocus();
    return Task.FromResult(_provider.IsRemote
      ? $"Shell on {_provider.CurrentSystem?.DisplayText}, with the existing connection"
      : $"Shell on {_provider.CurrentSystem?.DisplayText}");
  }

  private Task OpenAsync()
  {
    var folder = _folderField.Text.Trim();
    if (folder.Length > 0 && (!folder.StartsWith('/') || folder.Any(char.IsControl)))
    {
      ShowMessage("Terminal", "Enter a complete path, or nothing for your home folder.");
      return Task.CompletedTask;
    }

    _navigator.OpenTerminal(new TerminalRequest(folder.Length > 0 ? folder : null));
    return Task.CompletedTask;
  }
}
