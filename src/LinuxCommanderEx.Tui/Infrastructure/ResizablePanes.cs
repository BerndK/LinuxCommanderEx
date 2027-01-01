using Terminal.Gui.App;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;

namespace LinuxCommanderEx.Tui.Infrastructure;

/// <summary>
/// Lets the user resize panes below or next to each other by dragging the borders between them.
/// Terminal.Gui supports dragging, but replaces the layout of the dragged pane with fixed numbers. This class
/// restores the layout and only changes the size of the pane in front of the border, so that the other panes follow.
/// Panes at the end may be hidden: the last visible one then fills the remaining space, if its original size does so, too.
/// </summary>
public sealed class ResizablePanes
{
  private const int MinHeight = 4;
  private const int MinWidth = 15;

  private readonly bool _isVertical;
  private readonly int _reserved;
  private readonly Pane[] _panes;
  private bool _isRestoring;
  private IApplication? _appWithDrag;

  private ResizablePanes(Orientation orientation, int reserved, View[] views)
  {
    _isVertical = orientation == Orientation.Vertical;
    _reserved = reserved;
    _panes = views.Select(v => new Pane(v)).ToArray();

    for (var i = 0; i < _panes.Length; i++)
    {
      var index = i;
      var view = _panes[i].View;
      if (i > 0)
        view.Arrangement |= _isVertical ? ViewArrangement.TopResizable : ViewArrangement.LeftResizable;
      if (i < _panes.Length - 1)
        view.Arrangement |= _isVertical ? ViewArrangement.BottomResizable : ViewArrangement.RightResizable;

      // Dragging the bottom border sets the height, dragging any other border sets the frame. The height is
      // corrected before it is used, as changes during a layout would not cause another one.
      view.HeightChanging += (_, e) => e.Handled = TrySetDraggedHeight(index, e.NewValue);
      view.SubViewsLaidOut += (_, _) => OnLaidOut(index);
    }
  }

  /// <summary>
  /// Makes the panes resizable. Their layout must already be set: each pane is positioned relative to the previous
  /// one, and the last one fills the remaining space.
  /// </summary>
  /// <param name="orientation">Vertical for panes below each other</param>
  /// <param name="reserved">Rows or columns of the parent view that are not used by the panes</param>
  /// <param name="panes">The panes from top to bottom or from left to right. All need a border.</param>
  public static void Connect(Orientation orientation, int reserved, params View[] panes) =>
    _ = new ResizablePanes(orientation, reserved, panes);

  private bool TrySetDraggedHeight(int index, Dim height)
  {
    if (_isRestoring || !_isVertical || height is not DimAbsolute { Size: var size }) return false;
    if (FillsHiddenSpace(index)) return true; // has no border to drag

    IgnoreClickAfterDrag();
    Restore(() => SetSize(index, size));
    return true;
  }

  private void OnLaidOut(int index)
  {
    if (_isRestoring) return;

    var pane = _panes[index];
    if (pane.HasOriginalLayout)
    {
      pane.Start = GetStart(pane);
      return;
    }

    IgnoreClickAfterDrag();
    Restore(() =>
    {
      // Only dragging the first border of a pane moves it
      var offset = GetStart(pane) - pane.Start;
      if (offset != 0 && index > 0)
        SetSize(index - 1, GetSize(_panes[index - 1]) + offset);
      else if (index < _panes.Length - 1 && !FillsHiddenSpace(index))
        SetSize(index, GetSize(pane));

      pane.RestoreLayout();
      pane.View.SuperView?.SetNeedsLayout();
    });
  }

  private void Restore(Action action)
  {
    _isRestoring = true;
    try
    {
      action();
    }
    finally
    {
      _isRestoring = false;
    }
  }

  /// <summary>
  /// Releasing the mouse button after dragging also counts as a click. Without this, it would press a button
  /// that happens to be below the mouse.
  /// </summary>
  private void IgnoreClickAfterDrag()
  {
    // In the keyboard mode of Terminal.Gui, no mouse button is released
    if (_appWithDrag != null || _panes[0].View.App is not { } app || !IsMouseDragging(app)) return;

    _appWithDrag = app;
    app.Mouse.MouseEvent += OnMouseEventAfterDrag;
  }

  private bool IsMouseDragging(IApplication app) => _panes.Any(p => p.View.Border.View is { } border && app.Mouse.IsGrabbed(border));

  private void OnMouseEventAfterDrag(object? sender, Mouse mouse)
  {
    if (IsMouseDragging(_appWithDrag!)) return;

    if (mouse.Flags.HasFlag(MouseFlags.LeftButtonClicked))
      mouse.Handled = true;
    else if (mouse.Flags.HasFlag(MouseFlags.LeftButtonReleased))
      return; // the click follows

    _appWithDrag!.Mouse.MouseEvent -= OnMouseEventAfterDrag;
    _appWithDrag = null;
  }

  private void SetSize(int index, int size)
  {
    // Limited on every layout, as the window may become smaller later
    var limited = Dim.Func(_ => FillsHiddenSpace(index)
      ? GetMaxSize(index) + GetMinSize()
      : Math.Clamp(size, GetMinSize(), Math.Max(GetMinSize(), GetMaxSize(index))));
    var pane = _panes[index];
    if (_isVertical)
      pane.Height = limited;
    else
      pane.Width = limited;
    pane.RestoreLayout();
  }

  private int GetMinSize() => _isVertical ? MinHeight : MinWidth;

  private int GetMaxSize(int index)
  {
    if (_panes[index].View.SuperView is not { } parent) return int.MaxValue;

    var available = (_isVertical ? parent.Viewport.Height : parent.Viewport.Width) - _reserved - GetMinSize();
    for (var i = 0; i < _panes.Length - 1; i++)
    {
      if (i != index && _panes[i].View.Visible)
        available -= GetSize(_panes[i]);
    }

    return available;
  }

  /// <summary>
  /// Whether there are panes behind this one, but all of them are hidden
  /// </summary>
  private bool FillsHiddenSpace(int index) => index < _panes.Length - 1 && _panes.Skip(index + 1).All(p => !p.View.Visible);

  private int GetStart(Pane pane) => _isVertical ? pane.View.Frame.Y : pane.View.Frame.X;

  private int GetSize(Pane pane) => _isVertical ? pane.View.Frame.Height : pane.View.Frame.Width;

  /// <summary>
  /// A view and the layout it should have
  /// </summary>
  private sealed class Pane(View view)
  {
    private readonly Pos _x = view.X;
    private readonly Pos _y = view.Y;

    public View View { get; } = view;

    public Dim Width { get; set; } = view.Width;

    public Dim Height { get; set; } = view.Height;

    /// <summary>
    /// The position after the last regular layout
    /// </summary>
    public int Start { get; set; }

    public bool HasOriginalLayout =>
      View.X.Equals(_x) && View.Y.Equals(_y)
      && View.Width.Equals(Width) && View.Height.Equals(Height);

    public void RestoreLayout()
    {
      View.X = _x;
      View.Y = _y;
      View.Width = Width;
      View.Height = Height;
    }
  }
}
