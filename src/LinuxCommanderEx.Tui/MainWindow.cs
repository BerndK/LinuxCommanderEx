using System;
using System.Collections.Generic;
using System.Text;
using LinuxCommanderEx.Core.Configuration;
using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Core.Scenarios;
using LinuxCommanderEx.Tui.Infrastructure;
using LinuxCommanderEx.Tui.Views;
using Microsoft.Extensions.DependencyInjection;
using Terminal.Gui;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui
{
  public class MainWindow : Runnable
  {
    private readonly IServiceProvider serviceProvider;
    private readonly ScenarioRegistry _scenarios;
    private readonly StartupScenario _startupScenario;
    private readonly ScenarioNavigator _navigator;

    public MainWindow(IServiceProvider serviceProvider,
      ScenarioRegistry scenarios,
      StartupScenario startupScenario,
      ScenarioNavigator navigator)
    {
      this.serviceProvider = serviceProvider;
      _scenarios = scenarios;
      _startupScenario = startupScenario;
      _navigator = navigator;
      _navigator.OpenRequested += OnOpenRequested;
      _navigator.TerminalRequested += OnTerminalRequested;
      _navigator.SystemRequested += OnSystemRequested;
      Title = "MainWindow";
      // Initialize the main window
      mainMenu = BuildMainMenu();
      //menu.Y = new PosView(this, Side.Top) - 1;


      systemStatus = ActivatorUtilities.CreateInstance<SystemStatusView>(serviceProvider);
      systemStatus.GetMaxWidth = GetMaxStatusWidth;
      systemStatus.X = Pos.AnchorEnd();
      systemStatus.Activating += (_, e) =>
      {
        e.Handled = true;
        ShowSystemSelection();
      };
      this.Add(mainMenu, systemStatus);

      //var firstView = new Window()
      //{
      //  Title = "First View",
      //  X = 0,
      //  Y = 0,
      //  Width = Dim.Fill(),
      //  Height = Dim.Fill(),
      //};

      //var refreshButton = new Button()
      //{
      //  Text = "_Refresh",
      //  X = Pos.Center(),
      //  Y = Pos.Center(),
      //};
      //refreshButton.Accepting += (_, e) =>
      //{
      //  e.Handled = true;
      //};

      //firstView.Add(refreshButton);

      //SwitchView(firstView);
    }

    private MenuBar BuildMainMenu()
    {
      return new MenuBar(new MenuBarItem[] {
        new MenuBarItem ("_Views", (MenuItem[])[
          .. CreateMenuItems(ScenarioGroup.Main),
          new MenuItem ("_Quit", "", () => this.App?.RequestStop ()),
        ]),
        new MenuBarItem ("St_orage", CreateMenuItems(ScenarioGroup.Storage).ToArray()),
        new MenuBarItem ("Net_work", CreateMenuItems(ScenarioGroup.Network).ToArray()),
        new MenuBarItem ("_Settings", CreateMenuItems(ScenarioGroup.Settings).ToArray()),
      });
    }

    private IEnumerable<MenuItem> CreateMenuItems(ScenarioGroup group) =>
      _scenarios.InGroup(group).Select(s => new MenuItem(s.MenuText, s.Description, () => Show(s)));

    Runnable? currentView = null;
    private readonly MenuBar mainMenu;
    private readonly SystemStatusView systemStatus;
    private SystemSelectionPopup? systemSelection;
    private List<(ManagedSystem System, RemoteSystemConfig? Config)> selectableSystems = [];
    private Scenario? currentScenario;

    /// <summary>
    /// The status is in the same line as the menus, but must not cover them
    /// </summary>
    private int GetMaxStatusWidth() =>
      Viewport.Width - mainMenu.SubViews.Select(v => v.Frame.Right).DefaultIfEmpty(0).Max() - 1;

    //public void CreateSwitch<TWindow>() where TWindow : Window
    //{
    //  var newWin = serviceProvider.GetRequiredService<TWindow>();
    //  SwitchViewAsync(newWin).Wait();
    //}

    //public async Task CreateSwitchAsync<TWindow>() where TWindow : Window
    //{
    //  var newWin = serviceProvider.GetRequiredService<TWindow>();
    //  await SwitchViewAsync(newWin);
    //}

    //private async Task SwitchViewAsync(Runnable newView)
    //{
    //  await Task.Run(() =>
    //  {

    //    if (currentView != null)
    //    {
    //      //currentView.Visible = false;
    //      Remove(currentView);
    //      currentView.Dispose();
    //    }

    //    currentView = newView;
    //    //currentView.X = 0;
    //    currentView.Y = Pos.Bottom(mainMenu); // Below menu
    //    currentView.Width = Dim.Fill();
    //    currentView.Height = Dim.Fill();

    //    Add(currentView);
    //    currentView.SetFocus();
    //  });
    //}

    public void ShowStartupScenario() => Show(_startupScenario.Current);

    public void ShowRemoteSelection()
    {
      currentScenario = null;
      SwitchView(serviceProvider.GetRequiredService<RemoteSystemListView>());
    }

    private void Show(Scenario scenario) => Show(scenario, null);

    /// <param name="scenario">The view to show</param>
    /// <param name="argument">What the view should show, or null</param>
    public void Show(Scenario scenario, string? argument)
    {
      currentScenario = scenario;
      var view = (Runnable)serviceProvider.GetRequiredService(scenario.ViewType);
      if (argument is not null && view is INavigationTarget target)
        target.SetArgument(argument);
      SwitchView(view);
    }

    /// <summary>
    /// The shell to open after the window was closed, or null to end the application
    /// </summary>
    public TerminalRequest? RequestedTerminal { get; private set; }

    /// <summary>
    /// The shown scenario, or null if a system has to be selected first
    /// </summary>
    public Scenario? CurrentScenario => currentScenario;

    // Switching disposes the sender, so the following methods wait until it has finished processing the key or mouse event

    private void OnOpenRequested(string scenarioId, string? argument) => InvokeLater(() =>
    {
      if (_scenarios.Find(scenarioId) is { } scenario)
        Show(scenario, argument);
    });

    private void OnTerminalRequested(TerminalRequest request) => InvokeLater(() =>
    {
      RequestedTerminal = request;
      this.App!.RequestStop(this);
    });

    private void OnSystemRequested(RemoteSystemConfig? config, string scenarioId) => InvokeLater(() =>
    {
      if (UseSystem(config) && _scenarios.Find(scenarioId) is { } scenario)
        Show(scenario);
    });

    private void InvokeLater(Action action) => this.App!.AddTimeout(TimeSpan.Zero, () =>
    {
      action();
      return false; // do not repeat
    });

    /// <returns>Whether the system is used now</returns>
    private bool UseSystem(RemoteSystemConfig? config)
    {
      var provider = serviceProvider.GetRequiredService<CommandExecutorProvider>();
      if (config is null)
        provider.UseLocal();
      else if (!ConnectDialog.Run(this.App!, provider, config))
        return false; // the current view still shows the current system

      _navigator.LastFolder = null;
      return true;
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
      if (disposing)
      {
        _navigator.OpenRequested -= OnOpenRequested;
        _navigator.TerminalRequested -= OnTerminalRequested;
        _navigator.SystemRequested -= OnSystemRequested;
      }

      base.Dispose(disposing);
    }

    /// <inheritdoc />
    protected override bool OnKeyDown(Key key)
    {
      if (key != Key.F9) return base.OnKeyDown(key);

      ShowSystemSelection();
      return true;
    }

    /// <summary>
    /// Opens the list of the local and all remote systems below the current system
    /// </summary>
    private void ShowSystemSelection()
    {
      selectableSystems = [];
      if (ManagedSystem.IsLocalSupported)
        selectableSystems.Add((ManagedSystem.Local, null));
      selectableSystems.AddRange(serviceProvider.GetRequiredService<RemoteSystemConfigService>().LoadAll()
        .Select(config => (ManagedSystem.FromConfig(config), (RemoteSystemConfig?)config)));

      if (selectableSystems.Count == 0)
      {
        ShowRemoteSelection(); // to add a system
        return;
      }

      if (systemSelection is null)
      {
        systemSelection = new SystemSelectionPopup();
        systemSelection.SystemSelected += OnSystemSelected;
      }

      var status = systemStatus.FrameToScreen();
      systemSelection.Show(this.App!, selectableSystems.Select(s => s.System).ToList(),
        serviceProvider.GetRequiredService<CommandExecutorProvider>().CurrentSystem, new System.Drawing.Point(status.X, status.Bottom));
    }

    private void OnSystemSelected(int index)
    {
      var config = selectableSystems[index].Config;
      // Wait until the popup has finished processing the key or mouse event
      InvokeLater(() =>
      {
        // Show the same view of the other system
        if (UseSystem(config))
          Show(currentScenario is { Group: not ScenarioGroup.Settings } ? currentScenario : _startupScenario.Current);
      });
    }

    private void SwitchView(Runnable newView)
    {
      if (currentView != null)
      {
        Remove(currentView);
        currentView.Dispose();
      }
      currentView = newView;
      if (newView is RemoteSystemListView remoteSystems)
        remoteSystems.SystemSelected += OnRemoteSystemSelected;
      currentView.Y = Pos.Bottom(mainMenu);
      currentView.Width = Dim.Fill();
      currentView.Height = Dim.Fill();
      Add(currentView);
      currentView.SetFocus();
      systemStatus.RetryIfFailed();
    }

    private void OnRemoteSystemSelected(object? sender, EventArgs e)
    {
      // Switching disposes the sender, so wait until it has finished processing the key or mouse event
      this.App!.AddTimeout(TimeSpan.Zero, () =>
      {
        _navigator.LastFolder = null;
        if (currentView == sender)
          ShowStartupScenario();
        return false; // do not repeat
      });
    }

    //public class MainWindow : Window  
    //{
    //  public MainWindow()
    //  {
    //    Title = "MainWindow";
    //    // Initialize the main window
    //    var menu = new MenuBar(new MenuBarItem[] {
    //      new MenuBarItem ("_File", new MenuItem [] {
    //        new MenuItem ("_Quit", "", () => {
    //          this.App.RequestStop ();
    //        })
    //      }),
    //    });
    //    //menu.Y = new PosView(this, Side.Top) - 1;
    //    this.Add(menu);
    //  }
    //}
  }
}
