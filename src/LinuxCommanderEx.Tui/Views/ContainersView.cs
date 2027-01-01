using LinuxCommanderEx.Core.Features.Containers;
using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Tui.Infrastructure;
using Microsoft.Extensions.Logging;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Manages containers, images and volumes of docker and podman
/// </summary>
public class ContainersView : TabbedManagementView
{
  private const int LogLines = 500;

  private static readonly TimeSpan UsageInterval = TimeSpan.FromSeconds(4);

  private readonly IContainerService _service;
  private readonly BackgroundJobRunner _runner;
  private readonly ScenarioNavigator _navigator;
  private readonly View _engineSelection;
  private readonly ListTable<ContainerRow> _containerTable;
  private readonly ListTable<ContainerImage> _imageTable;
  private readonly ListTable<ContainerVolume> _volumeTable;
  private ComboBox? _engineList;
  private IReadOnlyList<ContainerEngine> _engines = [];
  private ContainerEngine? _engine;
  private ContainerState _state = new([], [], []);
  private IReadOnlyList<ContainerUsage> _usage = [];

  public ContainersView(IContainerService service, BackgroundJobRunner runner, ScenarioNavigator navigator, ILogger<ContainersView> logger)
    : base("Containers", logger)
  {
    _service = service;
    _runner = runner;
    _navigator = navigator;

    _engineSelection = new View {Width = 20, Height = 1, CanFocus = true, TabStop = TabBehavior.TabStop};
    SetStatusLineView(_engineSelection);

    var containerTab = AddTab("_Containers",
      ("_Start", () => ChangeAsync(ContainerAction.Start, "Starting")),
      ("St_op", () => ChangeAsync(ContainerAction.Stop, "Stopping")),
      ("R_estart", () => ChangeAsync(ContainerAction.Restart, "Restarting")),
      ("_Logs", ShowLogsAsync),
      ("S_hell", OpenShellAsync),
      ("Re_move", () => ChangeAsync(ContainerAction.Remove, "Removing")));
    _containerTable = new ListTable<ContainerRow>("Containers", r => r.Container.Id, new()
    {
      {"Name", r => r.Container.Name},
      {"Status", r => r.Container.Status},
      {"CPU", r => r.Usage?.Cpu ?? ""},
      {"Memory", r => r.Usage?.Memory ?? ""},
      {"Image", r => r.Container.Image},
      {"Ports", r => r.Container.Ports}
    }) {Width = Dim.Fill(), Height = Dim.Fill()};
    _containerTable.WithMaxWidth("Name", 25).WithMaxWidth("Status", 24).WithMaxWidth("Image", 35);
    AddTable(_containerTable, () => InspectAsync("container", _containerTable.SelectedItem?.Container.Id, _containerTable.SelectedItem?.Container.Name), containerTab);

    var imageTab = AddTab("_Images",
      ("_Pull", PullAsync),
      ("_Details", InspectImageAsync),
      ("Re_move", RemoveImageAsync),
      ("Remove _Unused", PruneAsync));
    _imageTable = new ListTable<ContainerImage>("Images", i => $"{i.Id}|{i.Name}", new()
    {
      {"Name", i => i.Name.Length > 0 ? i.Name : "(no name)"},
      {"Size", i => i.Size},
      {"Created", i => i.Created},
      {"Id", i => i.Id}
    }) {Width = Dim.Fill(), Height = Dim.Fill()};
    _imageTable.WithMaxWidth("Name", 50);
    AddTable(_imageTable, InspectImageAsync, imageTab);

    var volumeTab = AddTab("_Volumes", ("_Details", InspectVolumeAsync), ("Re_move", RemoveVolumeAsync));
    _volumeTable = new ListTable<ContainerVolume>("Volumes", v => v.Name, new()
    {
      {"Name", v => v.Name},
      {"Driver", v => v.Driver},
      {"Folder", v => v.MountPoint}
    }) {Width = Dim.Fill(), Height = Dim.Fill()};
    _volumeTable.WithMaxWidth("Name", 40);
    AddTable(_volumeTable, InspectVolumeAsync, volumeTab);

    AddRefreshButton();

    StartAutoRefresh(UsageInterval, () => _engine is not null && _state.Containers.Any(c => c.IsRunning), async token =>
    {
      var usage = await _service.GetUsageAsync(_engine!, token);
      return () =>
      {
        _usage = usage;
        ShowContainers();
        return GetStatus();
      };
    });
  }

  protected override async Task<string> LoadAsync(CancellationToken cancellationToken)
  {
    if (_engine is null)
    {
      _engines = await _service.GetEnginesAsync(cancellationToken);
      cancellationToken.ThrowIfCancellationRequested();
      _engine = _engines[0]; // without an engine, the service throws an exception
      ShowEngines();
    }

    _state = await _service.GetStateAsync(_engine, cancellationToken);
    cancellationToken.ThrowIfCancellationRequested();
    ShowContainers();
    _imageTable.SetItems(_state.Images);
    _volumeTable.SetItems(_state.Volumes);
    return GetStatus();
  }

  private void ShowEngines()
  {
    if (_engineList is not null)
    {
      _engineSelection.Remove(_engineList);
      _engineList.Dispose();
      _engineList = null;
    }

    if (_engine is null || _engines.Count < 2) return;

    _engineList = new ComboBox(_engines.Select(e => e.DisplayName), _engine.DisplayName) {Width = 20};
    _engineList.ValueChanged += (_, _) =>
    {
      if (_engines.FirstOrDefault(e => e.DisplayName == _engineList?.Text) is not { } engine || engine == _engine) return;

      _engine = engine;
      _usage = [];
      _ = ReloadAsync();
    };
    _engineSelection.Add(_engineList);
  }

  private void ShowContainers() => _containerTable.SetItems(_state.Containers
    .Select(c => new ContainerRow(c, c.IsRunning ? _usage.FirstOrDefault(u => u.Name == c.Name) : null)).ToList());

  private string GetStatus()
  {
    // The list with the engines already shows the name
    var engine = _engines.Count > 1 ? "" : $"{_engine?.DisplayName}: ";
    return $"{engine}{_state.Containers.Count(c => c.IsRunning)} of {_state.Containers.Count} containers running, "
           + $"{_state.Images.Count} images, {_state.Volumes.Count} volumes";
  }

  private async Task ChangeAsync(ContainerAction action, string progress)
  {
    if (_engine is not { } engine || _containerTable.SelectedItem?.Container is not { } container) return;

    if (action == ContainerAction.Remove && container.IsRunning)
    {
      ShowMessage("Containers", "Stop the container first.");
      return;
    }

    var note = action == ContainerAction.Remove ? "\nData that is not in a volume is lost." : "";
    if (action != ContainerAction.Start && !Confirm($"Confirm {action}", $"{action} {container.Name}?{note}")) return;

    await RunAsync($"{progress} {container.Name}...", token => _service.ChangeAsync(engine, container, action, token));
  }

  private async Task ShowLogsAsync()
  {
    if (_engine is not { } engine || _containerTable.SelectedItem?.Container is not { } container) return;

    await ShowTextAsync("Loading the logs...", token => _service.GetLogsAsync(engine, container, LogLines, token), $"Logs of {container.Name}", startAtEnd: true,
      new FullText("_All", $"All Logs of {container.Name}", text => text.Count(c => c == '\n') >= LogLines - 1,
        token => _service.GetLogsAsync(engine, container, null, token)));
  }

  private Task OpenShellAsync()
  {
    if (_engine is not { } engine || _containerTable.SelectedItem?.Container is not { } container) return Task.CompletedTask;

    if (container.IsRunning)
      _navigator.OpenTerminal(new TerminalRequest(null, _service.GetShellCommand(engine, container)));
    else
      ShowMessage("Containers", "The container is not running.");
    return Task.CompletedTask;
  }

  private async Task InspectAsync(string type, string? id, string? name)
  {
    if (_engine is { } engine && id is not null)
      await ShowTextAsync("Loading...", token => _service.InspectAsync(engine, type, id, token), name is { Length: > 0 } ? name : id);
  }

  private Task InspectImageAsync() => InspectAsync("image", _imageTable.SelectedItem?.Id, _imageTable.SelectedItem?.Name);

  private Task InspectVolumeAsync() => InspectAsync("volume", _volumeTable.SelectedItem?.Name, _volumeTable.SelectedItem?.Name);

  private async Task PullAsync()
  {
    if (_engine is not { } engine) return;

    string name;
    TextField field = null!;
    using (var dialog = new FormDialog("Pull Image", "_Pull", validate: () => ContainerService.ValidateImageName(field.Text.Trim())))
    {
      field = dialog.AddTextField("Image:", _imageTable.SelectedItem?.Name ?? "");
      dialog.AddHint("Downloads a new image, or the newest version of an existing one.\nContainers keep their old image until they are created again.");
      if (!dialog.Run(this.App!)) return;
      name = field.Text.Trim();
    }

    await RunJobAsync($"Pulling {name}...", $"Pull {name}", _runner, token => _service.PullImageAsync(engine, name, token));
  }

  private async Task RemoveImageAsync()
  {
    if (_engine is not { } engine || _imageTable.SelectedItem is not { } image) return;

    var name = image.Name.Length > 0 ? image.Name : image.Id;
    if (Confirm("Confirm Remove", $"Remove the image {name}?"))
      await RunAsync($"Removing {name}...", token => _service.RemoveImageAsync(engine, image, token));
  }

  private async Task PruneAsync()
  {
    if (_engine is not { } engine || !Confirm("Confirm Remove", "Remove all images that have no name and are not used by a container?")) return;

    string? output = null;
    await RunAsync("Removing unused images...", async token => output = await _service.PruneImagesAsync(engine, token));
    if (output is not null)
      ShowMessage("Unused Images", output.Trim() is { Length: > 0 } text ? text.Split('\n')[^1] : "There was nothing to remove.");
  }

  private async Task RemoveVolumeAsync()
  {
    if (_engine is { } engine && _volumeTable.SelectedItem is { } volume
        && Confirm("Confirm Remove", $"Remove the volume {volume.Name} with all its data?\nThis cannot be undone."))
      await RunAsync($"Removing {volume.Name}...", token => _service.RemoveVolumeAsync(engine, volume, token));
  }

  private record ContainerRow(Container Container, ContainerUsage? Usage);
}
