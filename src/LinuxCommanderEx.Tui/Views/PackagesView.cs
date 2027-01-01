using LinuxCommanderEx.Core.Features.Packages;
using LinuxCommanderEx.Core.Features.ServiceManagement;
using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Tui.Infrastructure;
using Microsoft.Extensions.Logging;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Installs updates, searches, installs and removes packages, and shows which services still use old versions
/// </summary>
public class PackagesView : TabbedManagementView
{
  private readonly IPackageService _service;
  private readonly IServiceManagementService _serviceManagement;
  private readonly BackgroundJobRunner _runner;
  private readonly ILogger<PackagesView> _logger;
  private readonly ListTable<PackageUpdate> _updateTable;
  private readonly ListTable<Package> _packageTable;
  private readonly ListTable<string> _restartTable;
  private readonly TextField _searchField;
  private PackageUpdates _updates = new([], true);
  private IReadOnlyList<Package> _installed = [];
  private IReadOnlyList<Package>? _searchResult;
  private bool _canUpdateSingle;

  public PackagesView(IPackageService service, IServiceManagementService serviceManagement, BackgroundJobRunner runner, ILogger<PackagesView> logger)
    : base("Updates and Packages", logger)
  {
    _service = service;
    _serviceManagement = serviceManagement;
    _runner = runner;
    _logger = logger;

    var updateTab = AddTab("_Updates",
      ("Chec_k Now", () => RunPackageActionAsync(PackageAction.Refresh, [])),
      ("Update _All", () => RunPackageActionAsync(PackageAction.UpdateAll, [])),
      ("_Security Only", UpdateSecurityAsync),
      ("Update Se_lected", UpdateSelectedAsync));
    _updateTable = new ListTable<PackageUpdate>("Available Updates", u => u.Name, new()
    {
      {"Package", u => u.Name},
      {"Security", u => u.IsSecurity ? "yes" : ""},
      {"Installed", u => u.InstalledVersion},
      {"New", u => u.NewVersion},
      {"Source", u => u.Source}
    }) {Width = Dim.Fill(), Height = Dim.Fill()};
    _updateTable.WithMaxWidth("Package", 30).WithMaxWidth("Installed", 22).WithMaxWidth("New", 22).WithHighlight(u => u.IsSecurity);
    AddTable(_updateTable, UpdateSelectedAsync, updateTab);

    var packageTab = AddTab("_Packages",
      ("_Search Repositories", SearchAsync),
      ("_Install", () => ChangeSelectedAsync(PackageAction.Install)),
      ("Re_move", () => ChangeSelectedAsync(PackageAction.Remove)));
    _packageTable = new ListTable<Package>("Installed Packages", p => p.Name, new()
    {
      {"Package", p => p.Name},
      {"Installed", p => p.IsInstalled ? "yes" : ""},
      {"Version", p => p.Version},
      {"Size", p => p.Size is { } size ? new ByteSize(size) : ""},
      {"Description", p => p.Summary}
    }) {Y = 1, Width = Dim.Fill(), Height = Dim.Fill()};
    _packageTable.WithMaxWidth("Package", 30).WithMaxWidth("Version", 20);
    AddTable(_packageTable, () => ChangeSelectedAsync(_packageTable.SelectedItem is { IsInstalled: true } ? PackageAction.Remove : PackageAction.Install), packageTab);
    _searchField = new TextField {X = 8, Y = 0, Width = Dim.Fill(1)};
    _searchField.TextChanged += (_, _) =>
    {
      _searchResult = null;
      ShowPackages();
    };
    _searchField.Accepting += (_, e) =>
    {
      e.Handled = true;
      _ = SearchAsync();
    };
    packageTab.Add(new Label {X = 0, Y = 0, Text = "Search:"}, _searchField);

    var restartTab = AddTab("Restart _Needed", ("Restart _Service", RestartServiceAsync), ("Restart _All", RestartAllAsync));
    _restartTable = new ListTable<string>("Services That Use Old Versions", s => s, new() {{"Service", s => s}})
      {Width = Dim.Fill(), Height = Dim.Fill()};
    AddTable(_restartTable, RestartServiceAsync, restartTab);

    AddRefreshButton();
  }

  protected override async Task<string> LoadAsync(CancellationToken cancellationToken)
  {
    var updates = _service.GetUpdatesAsync(cancellationToken);
    var installed = _service.GetInstalledAsync(cancellationToken);
    var canUpdateSingle = _service.CanUpdateSingleAsync(cancellationToken);
    var restart = TryGetRestartStateAsync(cancellationToken);
    await Task.WhenAll(updates, installed, canUpdateSingle, restart);
    cancellationToken.ThrowIfCancellationRequested();

    (_updates, _installed, _canUpdateSingle) = (await updates, await installed, await canUpdateSingle);
    _updateTable.SetItems(_updates.Updates);
    if (_searchResult is { } result)
    {
      var names = _installed.Select(p => p.Name).ToHashSet();
      _searchResult = result.Select(p => p with { IsInstalled = names.Contains(p.Name) }).ToList();
    }

    ShowPackages();
    var restartState = await restart;
    _restartTable.SetItems(restartState?.Services ?? []);
    _restartTable.Title = restartState is null ? "Not available on this system" : "Services That Use Old Versions";

    var security = _updates.KnowsSecurity ? $", {_updates.Updates.Count(u => u.IsSecurity)} for security" : "";
    var reboot = restartState?.IsRebootRequired == true ? ", REBOOT REQUIRED" : "";
    var services = restartState?.Services.Count > 0 ? $", {restartState.Services.Count} services to restart" : "";
    return $"{_updates.Updates.Count} updates{security}, {_installed.Count} packages installed{services}{reboot}";
  }

  private async Task<RestartState?> TryGetRestartStateAsync(CancellationToken cancellationToken)
  {
    try
    {
      return await _service.GetRestartStateAsync(cancellationToken);
    }
    catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
    {
      // It needs additional tools on some distributions. The updates are more important.
      _logger.LogWarning("The services to restart are not known: {Error}", ex.Message);
      return null;
    }
  }

  private void ShowPackages()
  {
    if (_searchResult is { } result)
    {
      _packageTable.Title = "Found in the Repositories";
      _packageTable.SetItems(result);
      return;
    }

    var words = _searchField.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    _packageTable.Title = "Installed Packages";
    _packageTable.SetItems(_installed.Where(p => words.All(w => p.Name.Contains(w, StringComparison.OrdinalIgnoreCase)
                                                               || p.Summary.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList());
  }

  private async Task SearchAsync()
  {
    var text = _searchField.Text.Trim();
    if (text.Length == 0)
    {
      _searchField.SetFocus(); // ready for the text
      return;
    }

    if (await TryReadAsync($"Searching {text}...", token => _service.SearchAsync(text, token)) is not { } result) return;

    _searchResult = result;
    ShowPackages();
    _packageTable.SetFocus();
  }

  private async Task UpdateSecurityAsync()
  {
    var names = _updates.Updates.Where(u => u.IsSecurity).Select(u => u.Name).ToList();
    if (!_updates.KnowsSecurity)
      ShowMessage("Updates", "This system does not tell which updates fix security problems.");
    else if (names.Count == 0)
      ShowMessage("Updates", "There are no security updates.");
    else
      await RunPackageActionAsync(PackageAction.UpdateSecurity, names);
  }

  private async Task UpdateSelectedAsync()
  {
    if (_updateTable.SelectedItem is not { } update) return;

    if (_canUpdateSingle)
      await RunPackageActionAsync(PackageAction.Update, [update.Name]);
    else
      ShowMessage("Updates", "This distribution only supports updating all packages together.");
  }

  private async Task ChangeSelectedAsync(PackageAction action)
  {
    if (_packageTable.SelectedItem is not { } package) return;

    if (package.IsInstalled == (action == PackageAction.Install))
      ShowMessage("Packages", package.IsInstalled ? $"{package.Name} is already installed." : $"{package.Name} is not installed.");
    else
      await RunPackageActionAsync(action, [package.Name]);
  }

  /// <summary>
  /// Shows what will happen, and starts the action if the user agrees
  /// </summary>
  private async Task RunPackageActionAsync(PackageAction action, IReadOnlyCollection<string> packages)
  {
    var title = action switch
    {
      PackageAction.Refresh => "Load Package Lists",
      PackageAction.UpdateAll => "Update All Packages",
      PackageAction.UpdateSecurity => "Install Security Updates",
      _ => $"{action} {string.Join(", ", packages)}"
    };
    if (action != PackageAction.Refresh)
    {
      if (_updates.Updates.Count == 0 && action == PackageAction.UpdateAll)
      {
        ShowMessage("Updates", "There are no updates. Use 'Check Now' to search for new ones.");
        return;
      }

      if (await TryReadAsync("Checking what would be changed...", token => _service.PreviewAsync(action, packages, token)) is not { } preview) return;
      if (!ConfirmTextDialog.Run(this.App!, title, preview, "_Continue")) return;
    }

    await RunJobAsync($"{title}...", title, _runner, token => _service.StartAsync(action, packages, token));
  }

  private async Task RestartServiceAsync()
  {
    if (_restartTable.SelectedItem is { } service && Confirm("Confirm Restart", $"Restart {service}?"))
      await RunAsync($"Restarting {service}...", token => _serviceManagement.RestartServiceAsync(service, token));
  }

  private async Task RestartAllAsync()
  {
    var services = _restartTable.Items.ToList();
    if (services.Count == 0 || !Confirm("Confirm Restart", $"Restart all {services.Count} services?\nThis may interrupt users of this system.")) return;

    await RunAsync($"Restarting {services.Count} services...", async token =>
    {
      // One that fails must not prevent the others
      var errors = new List<string>();
      foreach (var service in services)
      {
        try
        {
          await _serviceManagement.RestartServiceAsync(service, token);
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
          errors.Add(ex.Message);
        }
      }

      if (errors.Count > 0) throw new InvalidOperationException(string.Join('\n', errors));
    });
  }
}
