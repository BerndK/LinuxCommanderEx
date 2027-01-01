using System;
using System.Collections.Generic;
using System.Text;
using LinuxCommanderEx.Core.Configuration;
using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Core.Scenarios;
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

    public MainWindow(IServiceProvider serviceProvider,
      ScenarioRegistry scenarios,
      StartupScenario startupScenario)
    {
      this.serviceProvider = serviceProvider;
      _scenarios = scenarios;
      _startupScenario = startupScenario;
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

    private void Show(Scenario scenario)
    {
      currentScenario = scenario;
      SwitchView((Runnable)serviceProvider.GetRequiredService(scenario.ViewType));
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
      this.App!.AddTimeout(TimeSpan.Zero, () =>
      {
        var provider = serviceProvider.GetRequiredService<CommandExecutorProvider>();
        if (config is null)
          provider.UseLocal();
        else if (!ConnectDialog.Run(this.App!, provider, config))
          return false; // the current view still shows the current system

        // Show the same view of the other system
        Show(currentScenario is { Group: ScenarioGroup.Main } ? currentScenario : _startupScenario.Current);
        return false; // do not repeat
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
