using LinuxCommanderEx.Core.Features.SystemInfo;
using LinuxCommanderEx.Core.Infrastructure;
using LinuxCommanderEx.Tui.Infrastructure;
using LinuxCommanderEx.Tui.Theme;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Terminal.Gui.Drawing;
using Terminal.Gui.Text;
using Terminal.Gui.ViewBase;

namespace LinuxCommanderEx.Tui.Views;

/// <summary>
/// Shows the managed system in its color, followed by its distribution. The arrow shows that a click opens a list.
/// Its width is that of the text, but limited by <see cref="GetMaxWidth"/>.
/// </summary>
public class SystemStatusView : View
{
  private readonly IServiceProvider _serviceProvider;
  private readonly CommandExecutorProvider _executorProvider;
  private readonly ILogger<SystemStatusView> _logger;
  private CancellationTokenSource? _loadCts;
  private string _distribution = string.Empty;
  private bool _hasFailed;
  private bool _isDisposed;

  public SystemStatusView(IServiceProvider serviceProvider, CommandExecutorProvider executorProvider, ILogger<SystemStatusView> logger)
  {
    _serviceProvider = serviceProvider;
    _executorProvider = executorProvider;
    _logger = logger;

    CanFocus = false;
    SchemeName = "Menu"; // it is part of the menu line
    Height = 1;
    Width = Dim.Func(_ => Math.Clamp(SystemText.GetColumns() + DistributionText.GetColumns(), 0, Math.Max(0, GetMaxWidth())));

    _executorProvider.SystemChanged += OnSystemChanged;
    Initialized += async (_, _) => await LoadAsync();
  }

  /// <summary>
  /// Returns the available width
  /// </summary>
  public Func<int> GetMaxWidth { get; set; } = () => int.MaxValue;

  private string SystemText => _executorProvider.CurrentSystem is { } system ? $" {system.DisplayText} ▼ " : string.Empty;

  private string DistributionText => _executorProvider.CurrentSystem is null ? " Not connected ▼ " : $" {_distribution} ";

  /// <summary>
  /// Tries it again if the distribution could not be read, e.g. because the system was not reachable
  /// </summary>
  public void RetryIfFailed()
  {
    if (_hasFailed)
      _ = LoadAsync();
  }

  private async void OnSystemChanged(object? sender, EventArgs e)
  {
    if (IsInitialized)
      await LoadAsync();
  }

  private async Task LoadAsync()
  {
    // A late answer of the previous system must not be shown
    _loadCts?.Cancel();
    _loadCts?.Dispose();
    _loadCts = null;
    _hasFailed = false;
    if (_isDisposed) return;

    if (_executorProvider.CurrentSystem is null)
    {
      ShowDistribution(string.Empty);
      return;
    }

    _loadCts = new CancellationTokenSource();
    var cancellationToken = _loadCts.Token;
    ShowDistribution("...");
    string distribution;
    var hasFailed = false;
    try
    {
      // The service is bound to the current system, so a new one is needed each time
      distribution = await _serviceProvider.GetRequiredService<ISystemInfoService>().GetDistributionAsync(cancellationToken);
    }
    catch (Exception ex)
    {
      if (cancellationToken.IsCancellationRequested) return;

      // No message box: the current view shows the reason, too
      _logger.LogWarning(ex, "The distribution could not be read");
      distribution = ex is CommandException ? "unknown distribution" : "connection failed";
      hasFailed = true;
    }

    if (cancellationToken.IsCancellationRequested) return;
    _hasFailed = hasFailed;
    ShowDistribution(distribution);
  }

  private void ShowDistribution(string distribution)
  {
    _distribution = distribution;
    SetNeedsLayout();
    SuperView?.SetNeedsLayout();
    SuperView?.SetNeedsDraw();
  }

  /// <inheritdoc />
  protected override bool OnDrawingContent(DrawContext? context)
  {
    var normal = GetAttributeForRole(VisualRole.Normal);
    var writer = new LineWriter(this, 0, 0, Viewport.Width);
    if (_executorProvider.CurrentSystem is { } system)
      writer.Write(SystemText, HostColors.GetAttribute(system));
    writer.Write(DistributionText, normal).Fill(normal);
    return true;
  }

  /// <inheritdoc />
  protected override void Dispose(bool disposing)
  {
    // Dispose may be called twice (by MainWindow and by the DI container)
    if (disposing && !_isDisposed)
    {
      _isDisposed = true;
      _executorProvider.SystemChanged -= OnSystemChanged;
      _loadCts?.Cancel();
      _loadCts?.Dispose();
      _loadCts = null;
    }

    base.Dispose(disposing);
  }
}
