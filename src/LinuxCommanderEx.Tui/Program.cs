using LinuxCommanderEx.Core;
using LinuxCommanderEx.Core.Configuration;
using LinuxCommanderEx.Core.Features.BtrfsManagement;
using LinuxCommanderEx.Core.Features.Containers;
using LinuxCommanderEx.Core.Features.Dashboard;
using LinuxCommanderEx.Core.Features.DiskManagement;
using LinuxCommanderEx.Core.Features.DiskUsage;
using LinuxCommanderEx.Core.Features.EnvironmentVariables;
using LinuxCommanderEx.Core.Features.FileBrowser;
using LinuxCommanderEx.Core.Features.Firewall;
using LinuxCommanderEx.Core.Features.Logs;
using LinuxCommanderEx.Core.Features.MountManagement;
using LinuxCommanderEx.Core.Features.Network;
using LinuxCommanderEx.Core.Features.Packages;
using LinuxCommanderEx.Core.Features.Processes;
using LinuxCommanderEx.Core.Features.SambaManagement;
using LinuxCommanderEx.Core.Features.ScheduledTasks;
using LinuxCommanderEx.Core.Features.ServerOverview;
using LinuxCommanderEx.Core.Features.ServiceManagement;
using LinuxCommanderEx.Core.Features.SnapperManagement;
using LinuxCommanderEx.Core.Features.SshManagement;
using LinuxCommanderEx.Core.Features.SystemInfo;
using LinuxCommanderEx.Core.Features.UserManagement;
using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Core.Logging;
using LinuxCommanderEx.Core.Scenarios;
using LinuxCommanderEx.Core.Themes;
using LinuxCommanderEx.Tui.Infrastructure;
using LinuxCommanderEx.Tui.Theme;
using LinuxCommanderEx.Tui.Views;
using LinuxCommanderEx.UI.Theme;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.CommandLine;
using System.CommandLine.Help;
using Terminal.Gui.App;
using Terminal.Gui.Drivers;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui
{
  internal class Program
  {
    static int Main(string[] args)
    {
      // Best Practice: OutputEncoding must be set before any UI initialization
      // and is required for Emojis to render correctly.
      Console.OutputEncoding = System.Text.Encoding.UTF8;

      var commandLine = new CommandLine($"V{typeof(Program).Assembly.GetName().Version}");
      commandLine.RootCommand.SetAction(parseResult => Run(parseResult, useRemote: false));
      commandLine.RemoteCommand.SetAction(parseResult => Run(parseResult, useRemote: true));

      return commandLine.RootCommand.Parse(args).Invoke();
    }

    private static int Run(ParseResult parseResult, bool useRemote)
    {
      // Earlier versions stored the user data in the current directory, which usually was the program folder
      var userFolder = UserDataFolder.DefaultPath;
      var migrationErrors = UserDataFolder.Migrate(userFolder, Directory.GetCurrentDirectory(), AppContext.BaseDirectory);

      // Build configuration: the settings of the user override the defaults, which are replaced by updates
      var configuration = new ConfigurationBuilder()
        .AddJsonFile(Path.Combine(AppContext.BaseDirectory, AppSettingsStore.DefaultsFileName), optional: true)
        .AddJsonFile(Path.Combine(userFolder, AppSettingsStore.FileName), optional: true)
        .Build();

      // Setup dependency injection
      var services = new ServiceCollection();
      ConfigureServices(services, configuration, userFolder);
      using (var serviceProvider = services.BuildServiceProvider())
      {
        foreach (var error in migrationErrors)
          serviceProvider.GetRequiredService<ILogger<Program>>().LogWarning("{Error}", error);

        try
        {
          if (parseResult.GetValue(CommandLine.ScenarioOption) is { } scenarioId)
            serviceProvider.GetRequiredService<StartupScenario>().Override(scenarioId);

          InitCommandExecutorProvider(serviceProvider, parseResult, useRemote);
        }
        catch (ArgumentException ex)
        {
          // Same output as for parse errors: the message followed by the help of the command
          Console.Error.WriteLine(ex.Message);
          Console.Error.WriteLine();
          new HelpAction().Invoke(parseResult);
          return 1;
        }

        // The shell of the terminal view needs the console, so the user interface is closed meanwhile and then started again
        Scenario? scenario = null;
        TerminalRequest? terminal;
        do
        {
          (terminal, scenario) = RunUserInterface(serviceProvider, scenario, NeedsRemoteSelection(useRemote) && scenario is null);
          if (terminal is not null)
            TerminalSession.Run(serviceProvider.GetRequiredService<CommandExecutorProvider>(), terminal);
        } while (terminal is not null);
      }

      return 0;
    }

    /// <param name="serviceProvider">The services</param>
    /// <param name="scenario">The view to show; null for the startup view</param>
    /// <param name="needsRemoteSelection">Whether to select a remote system first</param>
    /// <returns>The shell to open now, or null to end the application, and the last view</returns>
    private static (TerminalRequest? Terminal, Scenario? Scenario) RunUserInterface(IServiceProvider serviceProvider, Scenario? scenario, bool needsRemoteSelection)
    {
      // With using statement for automatic disposal
      using IApplication app = Application.Create().Init(); //DriverRegistry.Names.DOTNET ?
      var themes = serviceProvider.GetRequiredService<ThemeService>();
      // After a terminal, the user may have selected another theme than the one in the settings at the start
      themes.Initialize(scenario is null ? serviceProvider.GetRequiredService<IOptions<AppSettings>>().Value.Theme : themes.SavedTheme);
      ComboBox.AddBorderToPopups(app);
      KeypadKeys.Translate(app);
      serviceProvider.GetRequiredService<HostKeyConfirmation>().App = app;

      using var mainWindow = serviceProvider.GetRequiredService<MainWindow>();
      if (needsRemoteSelection)
        mainWindow.ShowRemoteSelection();
      else if (scenario is null)
        mainWindow.ShowStartupScenario();
      else
        mainWindow.Show(scenario, serviceProvider.GetRequiredService<ScenarioNavigator>().LastFolder);
      app.Run(mainWindow);
      serviceProvider.GetRequiredService<HostKeyConfirmation>().App = null;
      return (mainWindow.RequestedTerminal, mainWindow.CurrentScenario);
    }

    /// <summary>
    /// Only Linux can be managed locally. On other systems the user has to select a remote system first.
    /// </summary>
    private static bool NeedsRemoteSelection(bool useRemote) => !useRemote && !ManagedSystem.IsLocalSupported;

    private static void InitCommandExecutorProvider(ServiceProvider serviceProvider, ParseResult parseResult, bool useRemote)
    {
      var provider = serviceProvider.GetRequiredService<CommandExecutorProvider>();
      if (useRemote)
      {
        var configService = serviceProvider.GetRequiredService<RemoteSystemConfigService>();
        provider.UseSsh(CommandLine.CreateRemoteConfig(parseResult, configService.GetByName));
      }
      else if (!NeedsRemoteSelection(useRemote))
      {
        provider.UseLocal();
      }
    }

    /// <summary>
    /// Configures dependency injection services
    /// </summary>
    private static void ConfigureServices(IServiceCollection services, IConfiguration configuration, string userFolder)
    {
      // Configuration
      services.AddSingleton(configuration);
      services.Configure<AppSettings>(configuration.GetSection(AppSettingsStore.SectionName));

      services.AddSingleton(new AppSettingsStore(
        Path.Combine(userFolder, AppSettingsStore.FileName)));
      services.AddSingleton(new CustomThemeStore(
        Path.Combine(userFolder, CustomThemeStore.FileName)));
      services.AddSingleton<ThemeService>();

      // Logging
      var loggingSettings = configuration
        .GetSection($"{AppSettingsStore.SectionName}:{nameof(AppSettings.Logging)}")
        .Get<LoggingSettings>() ?? new LoggingSettings();
      services.AddLogging(builder =>
      {
        //builder.AddConsole();
        builder.AddFileLogger(loggingSettings);
        // Defaults if there is no level in the configuration. Keep them in sync with appsettings.json, which lists them as a hint
        builder.SetMinimumLevel(LogLevel.Information);
        builder.AddFilter("Microsoft", LogLevel.Warning);
        builder.AddFilter("System", LogLevel.Warning);
        builder.AddConfiguration(configuration.GetSection("Logging"));
      });

      // Theme / Icons
      // Detect functionality or allow override via config/args
      bool useEmoji = true; // ShouldUseEmoji();
      if (useEmoji)
      {
        services.AddSingleton<IIconTheme, EmojiIconTheme>();
      }
      else
      {
        services.AddSingleton<IIconTheme, AsciiIconTheme>();
      }

      services.AddSingleton<HostKeyConfirmation>();
      services.AddSingleton<IHostKeyConfirmation>(provider => provider.GetRequiredService<HostKeyConfirmation>());
      services.AddSingleton(new KnownHostsFile(KnownHostsFile.DefaultPath));
      services.AddSingleton<HostKeyVerifier>();
      services.AddSingleton<CommandExecutorProvider>();
      services.AddSingleton<IConnectionTester>(provider => provider.GetRequiredService<CommandExecutorProvider>());
      // The container also disposes the executor, but only at the end, because there are no scopes. A scope would close the shared connection.
      services.AddTransient<ICommandExecutor>(provider => provider.GetRequiredService<CommandExecutorProvider>().Get);

      // Remote system configuration service
      services.AddSingleton(new RemoteSystemConfigService(
        Path.Combine(userFolder, RemoteSystemConfigService.FileName)));

      // Feature services (transient: they must pick up the current executor after switching the remote system)
      services.AddTransient<ISystemInfoService, SystemInfoService>();
      services.AddTransient<IEnvironmentVariableService, EnvironmentVariableService>();
      services.AddTransient<IUserManagementService, UserManagementService>();
      services.AddTransient<IServiceManagementService, ServiceManagementService>();
      services.AddTransient<IBtrfsManagementService, BtrfsManagementService>();
      services.AddTransient<ISnapperManagementService, SnapperManagementService>();
      services.AddTransient<IDiskManagementService, DiskManagementService>();
      services.AddTransient<IMountManagementService, MountManagementService>();
      services.AddTransient<ISshManagementService, SshManagementService>();
      services.AddTransient<ISambaManagementService, SambaManagementService>();
      services.AddTransient<IDashboardService, DashboardService>();
      services.AddTransient<ILogService, LogService>();
      services.AddTransient<IProcessService, ProcessService>();
      services.AddTransient<IPackageService, PackageService>();
      services.AddTransient<INetworkService, NetworkService>();
      services.AddTransient<IFirewallService, FirewallService>();
      services.AddTransient<IScheduledTaskService, ScheduledTaskService>();
      services.AddTransient<IContainerService, ContainerService>();
      services.AddTransient<IDiskUsageService, DiskUsageService>();
      services.AddTransient<IServerOverviewService, ServerOverviewService>();
      services.AddTransient<BackgroundJobRunner>();
      services.AddSingleton<FileSystemFactory>();

      // UI Views
      services.AddSingleton<ScenarioNavigator>();
      services.AddTransient<MainWindow>();
      services.AddTransient<WelcomeView>();
      services.AddTransient<EnvironmentVariableEditDialog>();
      services.AddTransient<RemoteSystemEditDialog>();

      // Scenarios: views that are available in the menus, in this order
      var scenarios = new ScenarioRegistry();
      services.AddScenario<DashboardView>(scenarios, ScenarioIds.Dashboard, "_Dashboard", "Shows the health of the system and what needs attention");
      services.AddScenario<ServerOverviewView>(scenarios, "serverOverview", "Server Overvie_w", "Shows the health of all stored systems");
      services.AddScenario<SystemInfoView>(scenarios, "systemInfo", "S_ystem Info", "Shows system info");
      services.AddScenario<LogsView>(scenarios, ScenarioIds.Logs, "_Logs", "Searches and follows the journal");
      services.AddScenario<ProcessesView>(scenarios, ScenarioIds.Processes, "_Processes", "Shows and controls processes");
      services.AddScenario<ServiceManagementView>(scenarios, ScenarioIds.Services, "Ser_vices", "Controls systemd services and shows their logs");
      services.AddScenario<ScheduledTasksView>(scenarios, "scheduledTasks", "Sc_heduled Tasks", "Manages timers and cron jobs");
      services.AddScenario<PackagesView>(scenarios, ScenarioIds.Updates, "Updates _and Packages", "Installs updates and packages");
      services.AddScenario<ContainersView>(scenarios, "containers", "_Containers", "Manages containers of docker and podman");
      services.AddScenario<UserManagementView>(scenarios, "users", "_Users and Groups", "Manages users and groups");
      services.AddScenario<EnvironmentVariablesView>(scenarios, "environmentVariables", "_Environment Variables", "Shows and edits environment variables");
      services.AddScenario<TerminalView>(scenarios, "terminal", "_Terminal", "Opens a shell on the system");
      services.AddScenario<SpecialFoldersView>(scenarios, "specialFolders", "_Special Folders", "Shows the special folders of the local system");
      services.AddScenario<FileBrowserView>(scenarios, ScenarioIds.Files, "_Files", "Browses and copies files of the local and remote systems", ScenarioGroup.Storage);
      services.AddScenario<DiskUsageView>(scenarios, ScenarioIds.DiskUsage, "Disk _Usage", "Finds what fills a disk", ScenarioGroup.Storage);
      services.AddScenario<DiskManagementView>(scenarios, "disks", "_Disks", "Shows disks, partitions and filesystems", ScenarioGroup.Storage);
      services.AddScenario<MountManagementView>(scenarios, "mounts", "_Mounts", "Manages mounts and /etc/fstab", ScenarioGroup.Storage);
      services.AddScenario<BtrfsManagementView>(scenarios, "btrfs", "_Btrfs", "Manages Btrfs subvolumes and snapshots", ScenarioGroup.Storage);
      services.AddScenario<SnapperManagementView>(scenarios, "snapper", "S_napper", "Manages Snapper configurations and snapshots", ScenarioGroup.Storage);
      services.AddScenario<NetworkView>(scenarios, "network", "_Network", "Shows interfaces, routes, DNS and open ports", ScenarioGroup.Network);
      services.AddScenario<FirewallView>(scenarios, "firewall", "_Firewall", "Manages the rules of ufw, firewalld or nftables", ScenarioGroup.Network);
      services.AddScenario<SshManagementView>(scenarios, "ssh", "SS_H Server", "Manages settings, connections and users of the SSH server", ScenarioGroup.Network);
      services.AddScenario<SambaManagementView>(scenarios, "samba", "S_amba", "Manages shares, users and connections of the Samba server", ScenarioGroup.Network);
      services.AddScenario<RemoteSystemListView>(scenarios, "remoteSystems", "_Remote System", "Configure remote systems", ScenarioGroup.Settings);
      services.AddScenario<SettingsView>(scenarios, "settings", "_Settings", "Choose the startup view", ScenarioGroup.Settings);
      services.AddScenario<ThemesView>(scenarios, "themes", "_Themes", "Choose a theme or design your own", ScenarioGroup.Settings);
      services.AddSingleton(scenarios);
      services.AddSingleton(provider => new StartupScenario(scenarios,
        provider.GetRequiredService<IOptions<AppSettings>>().Value.StartupScenario));
    }

  }
}
