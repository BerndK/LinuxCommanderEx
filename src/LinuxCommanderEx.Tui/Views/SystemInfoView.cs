using Terminal.Gui;
using LinuxCommanderEx.Core.Features.SystemInfo;
using Microsoft.Extensions.Logging;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// View for displaying system information
/// </summary>
public class SystemInfoView : BaseView
{
  private readonly ISystemInfoService _service;
  private readonly ILogger<SystemInfoView> _logger;
  private readonly ReadOnlyTextView _outputView;
  private CancellationTokenSource? _loadCts;
  private bool _isDisposed;

  public SystemInfoView(ISystemInfoService service, ILogger<SystemInfoView> logger)
  {
    _service = service;
    _logger = logger;

    Title = "System Information";
    X = 0;
    Y = 0;
    Width = Dim.Fill();
    Height = Dim.Fill();

    _outputView = new ReadOnlyTextView
    {
      X = 0,
      Y = 0,
      Width = Dim.Fill(),
      Height = Dim.Fill() - 2
    };

    var refreshButton = new Button()
    {
      Text = "_Refresh",
      X = Pos.Center(),
      Y = Pos.AnchorEnd(1),
      IsDefault = true
    };
    refreshButton.Accepting += async (_, e) =>
    {
      e.Handled = true; // must be set before the first await
      await LoadSystemInfoAsync();
    };
    Add(_outputView, refreshButton);

    // Load once the view is part of the running UI, not while it is still being constructed
    Initialized += async (_, _) => await LoadSystemInfoAsync();
  }

  /// <summary>
  /// Loads system information and displays each part as soon as it is available. Loading is cancelled when it is
  /// started again or when the view is disposed.
  /// </summary>
  public async Task LoadSystemInfoAsync()
  {
    CancelLoading();
    if (_isDisposed) return;

    _loadCts = new CancellationTokenSource();
    var cancellationToken = _loadCts.Token;
    try
    {
      _outputView.Text = FormatSystemInfo(new SystemInfoData());
      await _service.GetSystemInfoAsync(ShowProgress, cancellationToken);
    }
    catch (Exception) when (cancellationToken.IsCancellationRequested)
    {
      // The view is gone or is loading again: nothing to display
      _logger.LogInformation("Loading system information cancelled");
    }
    catch (Exception ex)
    {
      _logger.LogError(ex, "Error loading system information");
      _outputView.Text = $"Error: {ex.Message}";
    }

    void ShowProgress(SystemInfoData data)
    {
      // A command that is already running is not aborted, so the view may be disposed by now
      if (cancellationToken.IsCancellationRequested) return;

      // The user may have scrolled already
      var top = _outputView.Viewport.Y;
      _outputView.Text = FormatSystemInfo(data);
      if (top > 0)
        _outputView.Viewport = _outputView.Viewport with { Y = top };
    }
  }

  private void CancelLoading()
  {
    _loadCts?.Cancel();
    _loadCts?.Dispose();
    _loadCts = null;
  }

  /// <inheritdoc />
  protected override void Dispose(bool disposing)
  {
    // Dispose may be called twice (by MainWindow and by the DI container)
    if (disposing && !_isDisposed)
    {
      _isDisposed = true;
      CancelLoading();
    }

    base.Dispose(disposing);
  }

  /// <summary>
  /// Formats system info data for display. Parts that are not loaded yet are marked.
  /// </summary>
  private static string FormatSystemInfo(SystemInfoData data)
  {
    const string loading = "Loading...";
    var sb = new System.Text.StringBuilder();

    sb.AppendLine("=== SYSTEM INFORMATION ===\n");
    sb.AppendLine($"Hostname: {ValueOf(SystemInfoParts.Hostname, data.Hostname)}");
    sb.AppendLine($"Uptime: {ValueOf(SystemInfoParts.Uptime, data.Uptime)}");
    sb.AppendLine($"CPU Usage: {ValueOf(SystemInfoParts.CpuUsage, $"{data.CpuUsage:F2}%")}");
    var memory = $"{TuiHelper.FormatBytes(data.Memory.Used)} / {TuiHelper.FormatBytes(data.Memory.Total)} ({data.Memory.UsagePercent:F2}%)";
    sb.AppendLine($"Memory: {ValueOf(SystemInfoParts.Memory, memory)}");
    sb.AppendLine();

    sb.AppendLine("=== VERSIONS ===");
    List<VersionInfo> versions = [.. data.Versions ?? [], .. data.ToolVersions ?? []];
    var areVersionsLoaded = IsLoaded(SystemInfoParts.Versions | SystemInfoParts.ToolVersions);
    if (versions.Count > 0)
    {
      var nameWidth = versions.Max(v => v.Name.Length) + 1;
      foreach (var version in versions)
      {
        sb.AppendLine($"{(version.Name + ":").PadRight(nameWidth)} {version.Version}");
      }
      if (!areVersionsLoaded)
        sb.AppendLine(loading);
    }
    else
    {
      sb.AppendLine(areVersionsLoaded ? "No version information available." : loading);
    }
    sb.AppendLine();

    sb.AppendLine("=== DISK USAGE ===");
    if (data.Disks != null)
    {
      foreach (var disk in data.Disks)
      {
        sb.AppendLine($"{disk.MountPoint} ({disk.Type}/{disk.Filesystem}): {disk.Used} / {disk.Size} ({disk.UsePercent})");
      }
    }
    else
    {
      sb.AppendLine(ValueOf(SystemInfoParts.Disks, "No disk information available."));
    }

    sb.AppendLine();

    sb.AppendLine("=== NETWORK INTERFACES ===");
    if (data.NetworkInterfaces != null)
    {
      foreach (var net in data.NetworkInterfaces)
      {
        sb.AppendLine($"{net.Interface}: RX {TuiHelper.FormatBytes(net.RxBytes)}, TX {TuiHelper.FormatBytes(net.TxBytes)}");
      }
    }
    else
    {
      sb.AppendLine(ValueOf(SystemInfoParts.NetworkInterfaces, "No network interface information available."));
    }
    sb.AppendLine();

    sb.AppendLine("=== IP ADDRESSES ===");
    if (data.IpAddresses != null)
    {
      foreach (var ip in data.IpAddresses)
      {
        sb.AppendLine($"{ip.Interface}: {ip.Address}");
      }
    }
    else
    {
      sb.AppendLine(ValueOf(SystemInfoParts.IpAddresses, "No IP address information available."));
    }
    sb.AppendLine();

    sb.AppendLine("=== TOP PROCESSES (CPU) ===");
    if (data.TopProcessesByCpu != null)
    {
      foreach (var proc in data.TopProcessesByCpu)
      {
        sb.AppendLine($"{proc.User,-10} {proc.Pid,-8} {proc.CpuPercent,6}% {proc.Command}");
      }
    }
    else
    {
      sb.AppendLine(ValueOf(SystemInfoParts.TopProcesses, "No process information available."));
    }

    sb.AppendLine();

    sb.AppendLine("=== TOP PROCESSES (Memory) ===");
    if (data.TopProcessesByMemory != null)
    {
      foreach (var proc in data.TopProcessesByMemory)
      {
        sb.AppendLine($"{proc.User,-10} {proc.Pid,-8} {proc.MemPercent,6}% {proc.Command}");
      }
    }
    else
    {
      sb.AppendLine(ValueOf(SystemInfoParts.TopProcesses, "No process information available."));
    }

    return sb.ToString();

    bool IsLoaded(SystemInfoParts parts) => (data.LoadedParts & parts) == parts;
    string ValueOf(SystemInfoParts part, string value) => IsLoaded(part) ? value : loading;
  }
}
