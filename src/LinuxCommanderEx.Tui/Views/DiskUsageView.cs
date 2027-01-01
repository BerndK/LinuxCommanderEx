using System.Globalization;
using LinuxCommanderEx.Core.Features.Dashboard;
using LinuxCommanderEx.Core.Features.DiskUsage;
using LinuxCommanderEx.Tui.Infrastructure;
using Microsoft.Extensions.Logging;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Shows folder by folder what fills a disk. It starts with the filesystems.
/// </summary>
public class DiskUsageView : ManagementView, INavigationTarget
{
  private readonly IDiskUsageService _service;
  private readonly IDashboardService _dashboardService;
  private readonly ScenarioNavigator _navigator;
  private readonly ListTable<UsageRow> _table;
  private readonly Dictionary<string, FolderUsage> _cache = new(); // measuring a large folder takes minutes
  private IReadOnlyList<FilesystemUsage> _filesystems = [];

  /// <summary>The shown folder, or null for the filesystems</summary>
  private string? _path;

  public DiskUsageView(IDiskUsageService service, IDashboardService dashboardService, ScenarioNavigator navigator, ILogger<DiskUsageView> logger)
    : base("Disk Usage", 1, logger)
  {
    _service = service;
    _dashboardService = dashboardService;
    _navigator = navigator;

    _table = new ListTable<UsageRow>("Filesystems", r => r.Path, new()
    {
      {"Size", r => new ByteSize(r.Size)},
      {"Usage", r => new UsageBar(r.Percent)},
      {"Name", r => r.Name}
    }) {Width = Dim.Fill(), Height = Dim.Fill(), HotKeySpecifier = TuiHelper.NoHotKey};
    AddTable(_table, OpenSelectedAsync);

    AddButtons(1, "",
      ("_Open", OpenSelectedAsync),
      ("_Up", GoUpAsync),
      ("_Go to", GoToAsync),
      ("_Delete", DeleteAsync),
      ("Show in _Files", ShowInFilesAsync));
    AddRefreshButton();
  }

  /// <param name="argument">The folder to measure first</param>
  public void SetArgument(string argument) => _path = argument;

  /// <inheritdoc />
  protected override bool OnKeyDown(Key key)
  {
    if (key != Key.Backspace || IsBusy) return base.OnKeyDown(key);

    _ = GoUpAsync();
    return true;
  }

  // Called for the first display and by Refresh, so it always measures again
  protected override async Task<string> LoadAsync(CancellationToken cancellationToken)
  {
    _filesystems = (await _dashboardService.GetHealthAsync(cancellationToken)).Filesystems;
    cancellationToken.ThrowIfCancellationRequested();
    if (_path is { } path)
    {
      SetStatus($"Measuring {path}, this may take some minutes...");
      _cache[path] = await _service.GetUsageAsync(path, cancellationToken);
      cancellationToken.ThrowIfCancellationRequested();
    }

    return Show(null);
  }

  /// <summary>
  /// Shows a folder. If it cannot be read, the current one stays.
  /// </summary>
  /// <param name="path">The folder, or null for the filesystems</param>
  /// <param name="pathToSelect">The entry to select</param>
  private Task ShowFolderAsync(string? path, string? pathToSelect = null) => RunAsync($"Measuring {path}, this may take some minutes...",
    async token =>
    {
      if (path is not null && !_cache.ContainsKey(path))
        _cache[path] = await _service.GetUsageAsync(path, token);
      _path = path;
    },
    _ => Task.FromResult(Show(pathToSelect)));

  private string Show(string? pathToSelect)
  {
    if (_path is null || !_cache.TryGetValue(_path, out var usage))
    {
      _path = null;
      _table.Title = "Filesystems";
      _table.SetItems(_filesystems.Select(f => new UsageRow(f.MountPoint, f.MountPoint, f.Used, f.Percent, true)).ToList(), pathToSelect);
      return $"{_filesystems.Count} filesystems. Open one to see what needs the space.";
    }

    _table.Title = usage.Path;
    _table.SetItems(usage.Entries.Select(e => new UsageRow(e.Path, e.IsFolder ? $"{e.Name}/" : e.Name, e.Size,
      usage.Size > 0 ? 100.0 * e.Size / usage.Size : 0, e.IsFolder, e)).ToList(), pathToSelect ?? usage.Entries.FirstOrDefault()?.Path);
    return string.Create(CultureInfo.InvariantCulture, $"{usage.Path}: {new ByteSize(usage.Size)} in {usage.Entries.Count} entries")
           + (usage.IsIncomplete ? ", parts could not be read" : "");
  }

  private async Task OpenSelectedAsync()
  {
    if (_table.SelectedItem is { IsFolder: true } row)
      await ShowFolderAsync(row.Path);
  }

  private async Task GoUpAsync()
  {
    if (_path is not { } path) return;

    // A mounted filesystem is not part of the folder above it
    var isMountPoint = path == "/" || _filesystems.Any(f => f.MountPoint == path);
    await ShowFolderAsync(isMountPoint ? null : path.LastIndexOf('/') is > 0 and var end ? path[..end] : "/", path);
  }

  private async Task GoToAsync()
  {
    string path;
    TextField field = null!;
    using (var dialog = new FormDialog("Go to Folder", "_Go", validate: () => field.Text.Trim().StartsWith('/') ? null : "Enter a complete path."))
    {
      field = dialog.AddTextField("Folder:", _path ?? "/");
      if (!dialog.Run(this.App!)) return;
      path = field.Text.Trim();
    }

    await ShowFolderAsync(path.Length > 1 ? path.TrimEnd('/') is { Length: > 0 } trimmed ? trimmed : "/" : path);
  }

  private async Task DeleteAsync()
  {
    if (_table.SelectedItem?.Entry is not { } entry || _path is not { } path) return;
    if (DiskUsageService.IsProtected(entry.Path))
    {
      ShowMessage("Delete", $"The system needs {entry.Path}.\nIt cannot be deleted here.");
      return;
    }

    var content = entry.IsFolder ? " with its complete content" : "";
    if (!Confirm("Confirm Delete", $"Delete {entry.Path}{content}?\nThis frees {new ByteSize(entry.Size)} and cannot be undone.")) return;

    await RunAsync($"Deleting {entry.Path}...", async token =>
    {
      try
      {
        await _service.DeleteAsync(entry, token);
      }
      finally
      {
        // All folders above have another size now, also after a part was deleted
        _cache.Clear();
      }
    }, async token =>
    {
      SetStatus($"Measuring {path}...");
      _cache[path] = await _service.GetUsageAsync(path, token);
      return Show(null);
    });
  }

  private Task ShowInFilesAsync()
  {
    var folder = _table.SelectedItem is { Entry: null } filesystem ? filesystem.Path : _path;
    if (folder is not null)
      _navigator.Open(ScenarioIds.Files, folder);
    return Task.CompletedTask;
  }

  /// <param name="Path">Full path</param>
  /// <param name="Name">Name to show</param>
  /// <param name="Size">Used space</param>
  /// <param name="Percent">Part of the folder, or of the size of a filesystem</param>
  /// <param name="IsFolder">Whether it can be opened</param>
  /// <param name="Entry">Null for a filesystem</param>
  private record UsageRow(string Path, string Name, long Size, double Percent, bool IsFolder, DiskUsageEntry? Entry = null);
}
