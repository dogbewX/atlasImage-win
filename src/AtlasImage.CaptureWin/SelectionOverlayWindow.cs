using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using AtlasImage.Core;
using AtlasKitWin.Tokens;
using SkiaSharp;

namespace AtlasImage.CaptureWin;

/// <summary>
/// Full-virtual-screen overlay supporting Area selection (with 8 handles, Space move, Shift square,
/// and toggleable 8x magnifier loupe) and Window selection (hover highlight + Tab cycling).
/// </summary>
public sealed class WindowsSelectionOverlay : ISelectionOverlay
{
    private readonly AppSettings _settings;

    public WindowsSelectionOverlay(AppSettings settings)
    {
        _settings = settings;
    }

    public Task<CaptureSelection?> PickAreaAsync(RectD? initial = null, CancellationToken ct = default)
    {
        var tcs = new TaskCompletionSource<CaptureSelection?>();
        Dispatcher.UIThread.Post(() =>
        {
            var win = new SelectionOverlayWindow(_settings, isWindowMode: false, initialRect: initial, windows: null);
            win.Closed += (_, _) => tcs.TrySetResult(win.Result);
            win.Show();
            win.Activate();
            win.Focus();
        });
        if (ct.CanBeCanceled)
            ct.Register(() => Dispatcher.UIThread.Post(() => tcs.TrySetResult(null)));
        return tcs.Task;
    }

    public Task<CaptureSelection?> PickWindowAsync(IReadOnlyList<CapturableWindow> windows, CancellationToken ct = default)
    {
        var tcs = new TaskCompletionSource<CaptureSelection?>();
        Dispatcher.UIThread.Post(() =>
        {
            var win = new SelectionOverlayWindow(_settings, isWindowMode: true, initialRect: null, windows: windows);
            win.Closed += (_, _) => tcs.TrySetResult(win.Result);
            win.Show();
            win.Activate();
            win.Focus();
        });
        if (ct.CanBeCanceled)
            ct.Register(() => Dispatcher.UIThread.Post(() => tcs.TrySetResult(null)));
        return tcs.Task;
    }
}

internal sealed class SelectionOverlayWindow : Window
{
    private readonly AppSettings _settings;
    private readonly bool _isWindowMode;
    private readonly IReadOnlyList<CapturableWindow> _windows;
    private readonly SKBitmap _frozenScreen;
    private readonly RectD _virtualBounds;
    private readonly IReadOnlyList<DisplayInfo> _displays;
    private readonly OverlayCanvas _canvas;

    public CaptureSelection? Result { get; private set; }

    public SelectionOverlayWindow(AppSettings settings, bool isWindowMode, RectD? initialRect, IReadOnlyList<CapturableWindow>? windows)
    {
        _settings = settings;
        _isWindowMode = isWindowMode;
        _windows = windows ?? [];
        _displays = DisplayGeometry.EnumerateDisplays();
        (_frozenScreen, _virtualBounds) = WindowsCapturer.CaptureVirtualDesktop(includeCursor: false);

        SystemDecorations = SystemDecorations.None;
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;
        Background = Brushes.Black;
        Cursor = isWindowMode ? new Cursor(StandardCursorType.Hand) : new Cursor(StandardCursorType.Cross);

        Position = new PixelPoint((int)_virtualBounds.X, (int)_virtualBounds.Y);
        Width = _virtualBounds.Width;
        Height = _virtualBounds.Height;

        _canvas = new OverlayCanvas(this, _settings, _frozenScreen, _virtualBounds, _displays, _isWindowMode, initialRect, _windows);
        Content = _canvas;

        Opened += (_, _) =>
        {
            // Match physical pixels 1:1 on primary/virtual span regardless of window scaling
            var scaling = RenderScaling > 0 ? RenderScaling : 1.0;
            Position = new PixelPoint((int)_virtualBounds.X, (int)_virtualBounds.Y);
            Width = _virtualBounds.Width / scaling;
            Height = _virtualBounds.Height / scaling;
            _canvas.Focus();
        };

        Closed += (_, _) =>
        {
            _canvas.DisposeCursors();
            _frozenScreen.Dispose();
        };
    }

    internal void Complete(CaptureSelection? selection)
    {
        Result = selection;
        Close();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        _canvas.HandleKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        _canvas.HandleKeyUp(e);
    }
}

internal sealed class OverlayCanvas : Control
{
    private readonly SelectionOverlayWindow _owner;
    private readonly AppSettings _settings;
    private readonly SKBitmap _frozen;
    private readonly RectD _virtualBounds;
    private readonly IReadOnlyList<DisplayInfo> _displays;
    private readonly bool _isWindowMode;
    private readonly IReadOnlyList<CapturableWindow> _windows;

    private RectD? _selection; // in physical global screen pixels
    private bool _isDragging;
    private bool _spaceHeld;
    private bool _shiftHeld;
    private PointD _dragStart;
    private PointD _lastDragPoint;
    private RectD _dragInitialRect;
    private ResizeHandle _activeHandle = ResizeHandle.None;
    private PointD _cursorGlobal;

    private IReadOnlyList<CapturableWindow> _hoveredWindows = [];
    private int _hoveredWindowIndex;

    private readonly Dictionary<StandardCursorType, Cursor> _cursorCache = new();
    private StandardCursorType? _currentCursorType;

    public OverlayCanvas(
        SelectionOverlayWindow owner,
        AppSettings settings,
        SKBitmap frozen,
        RectD virtualBounds,
        IReadOnlyList<DisplayInfo> displays,
        bool isWindowMode,
        RectD? initialRect,
        IReadOnlyList<CapturableWindow> windows)
    {
        _owner = owner;
        _settings = settings;
        _frozen = frozen;
        _virtualBounds = virtualBounds;
        _displays = displays;
        _isWindowMode = isWindowMode;
        _windows = windows;
        _selection = initialRect;
        _cursorGlobal = DisplayGeometry.GetCursorPosition();
        Focusable = true;

        if (_isWindowMode)
            UpdateHoveredWindows();
        else
            UpdateHoverCursor();
    }

    private void SetCursorType(StandardCursorType type)
    {
        if (_currentCursorType == type) return;
        if (!_cursorCache.TryGetValue(type, out var cursor))
        {
            cursor = new Cursor(type);
            _cursorCache[type] = cursor;
        }
        _currentCursorType = type;
        Cursor = cursor;
    }

    private void UpdateHoverCursor()
    {
        var hit = _selection is { } sel ? SelectionGeometry.HitTest(sel, _cursorGlobal) : ResizeHandle.None;
        SetCursorType(SelectionGeometry.CursorForHit(hit));
    }

    internal void DisposeCursors()
    {
        Cursor = null;
        _currentCursorType = null;
        foreach (var cursor in _cursorCache.Values)
            cursor.Dispose();
        _cursorCache.Clear();
    }

    private PointD ToGlobalPixel(Point localPoint)
    {
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        return new PointD(_virtualBounds.X + localPoint.X * scale, _virtualBounds.Y + localPoint.Y * scale);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _cursorGlobal = ToGlobalPixel(e.GetPosition(this));
        _shiftHeld = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (_isWindowMode)
        {
            UpdateHoveredWindows();
            InvalidateVisual();
            return;
        }

        if (_isDragging)
        {
            if (_activeHandle == ResizeHandle.Inside)
            {
                var delta = new PointD(_cursorGlobal.X - _dragStart.X, _cursorGlobal.Y - _dragStart.Y);
                _selection = SelectionGeometry.MoveClamped(_dragInitialRect, delta, _virtualBounds);
            }
            else if (_activeHandle != ResizeHandle.None)
            {
                var delta = new PointD(_cursorGlobal.X - _dragStart.X, _cursorGlobal.Y - _dragStart.Y);
                _selection = SelectionGeometry.Clamp(
                    SelectionGeometry.ApplyHandleDrag(_dragInitialRect, _activeHandle, delta, _shiftHeld),
                    _virtualBounds);
            }
            else if (_spaceHeld && _selection is { } cur)
            {
                var dx = _cursorGlobal.X - _lastDragPoint.X;
                var dy = _cursorGlobal.Y - _lastDragPoint.Y;
                _dragStart = new PointD(_dragStart.X + dx, _dragStart.Y + dy);
                _selection = SelectionGeometry.Clamp(new RectD(cur.X + dx, cur.Y + dy, cur.Width, cur.Height), _virtualBounds);
            }
            else
            {
                _selection = SelectionGeometry.Clamp(
                    SelectionGeometry.MakeDragRect(_dragStart, _cursorGlobal, _shiftHeld),
                    _virtualBounds);
            }
            _lastDragPoint = _cursorGlobal;
        }
        else
        {
            UpdateHoverCursor();
        }

        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _cursorGlobal = ToGlobalPixel(e.GetPosition(this));
        _shiftHeld = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (_isWindowMode)
        {
            if (_hoveredWindows.Count > 0)
            {
                var chosen = _hoveredWindows[_hoveredWindowIndex % _hoveredWindows.Count];
                _owner.Complete(new CaptureSelection.Window(chosen));
            }
            return;
        }

        _isDragging = true;
        _dragStart = _cursorGlobal;
        _lastDragPoint = _cursorGlobal;
        e.Pointer.Capture(this);

        if (_selection is { } existing)
        {
            var hit = SelectionGeometry.HitTest(existing, _cursorGlobal);
            if (hit != ResizeHandle.None)
            {
                _activeHandle = hit;
                _dragInitialRect = existing;
                SetCursorType(SelectionGeometry.CursorForHit(hit));
                InvalidateVisual();
                return;
            }
        }

        _activeHandle = ResizeHandle.None;
        _selection = new RectD(_cursorGlobal.X, _cursorGlobal.Y, 0, 0);
        SetCursorType(StandardCursorType.Cross);
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_isDragging || _isWindowMode) return;
        _isDragging = false;
        e.Pointer.Capture(null);

        if (_activeHandle != ResizeHandle.None)
        {
            // Interior move or handle resize: keep the overlay open; Return confirms, Escape cancels.
            _activeHandle = ResizeHandle.None;
            UpdateHoverCursor();
            InvalidateVisual();
            return;
        }

        if (_selection is { } sel && sel.Width >= SelectionGeometry.MinSelectionSize && sel.Height >= SelectionGeometry.MinSelectionSize)
        {
            ConfirmArea(sel);
        }
        else
        {
            _selection = null;
            UpdateHoverCursor();
            InvalidateVisual();
        }
    }

    internal void HandleKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            _owner.Complete(null);
            return;
        }

        if (_isWindowMode)
        {
            if (e.Key == Key.Tab && _hoveredWindows.Count > 1)
            {
                _hoveredWindowIndex = (_hoveredWindowIndex + 1) % _hoveredWindows.Count;
                e.Handled = true;
                InvalidateVisual();
            }
            else if (e.Key == Key.Enter && _hoveredWindows.Count > 0)
            {
                e.Handled = true;
                _owner.Complete(new CaptureSelection.Window(_hoveredWindows[_hoveredWindowIndex % _hoveredWindows.Count]));
            }
            return;
        }

        if (e.Key == Key.Space) _spaceHeld = true;
        if (e.Key is Key.LeftShift or Key.RightShift) _shiftHeld = true;

        if (e.Key == Key.M)
        {
            _settings.LoupeEnabled = !_settings.LoupeEnabled;
            e.Handled = true;
            InvalidateVisual();
        }
        else if (e.Key == Key.Enter && _selection is { } sel && sel.Width >= SelectionGeometry.MinSelectionSize && sel.Height >= SelectionGeometry.MinSelectionSize)
        {
            e.Handled = true;
            ConfirmArea(sel);
        }
    }

    internal void HandleKeyUp(KeyEventArgs e)
    {
        if (e.Key == Key.Space) _spaceHeld = false;
        if (e.Key is Key.LeftShift or Key.RightShift) _shiftHeld = false;
    }

    private void ConfirmArea(RectD rect)
    {
        var center = new PointD(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
        var primary = _displays.FirstOrDefault(d => d.IsPrimary) ?? _displays[0];
        var disp = _displays.FirstOrDefault(d => d.PixelBounds.Contains(center)) ?? primary;
        _owner.Complete(new CaptureSelection.Area(rect.Standardized(), disp.DisplayId));
    }

    private void UpdateHoveredWindows()
    {
        var next = SelectionGeometry.WindowsAt(_cursorGlobal, _windows);
        var prevTarget = _hoveredWindows.Count > 0 ? _hoveredWindows[_hoveredWindowIndex % _hoveredWindows.Count].Handle : 0;
        _hoveredWindows = next;
        _hoveredWindowIndex = 0;
        for (int i = 0; i < _hoveredWindows.Count; i++)
        {
            if (_hoveredWindows[i].Handle == prevTarget) { _hoveredWindowIndex = i; break; }
        }
    }

    public override void Render(DrawingContext context)
    {
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        var currentWindow = _isWindowMode && _hoveredWindows.Count > 0
            ? _hoveredWindows[_hoveredWindowIndex % _hoveredWindows.Count]
            : null;

        context.Custom(new OverlayDrawOp(
            new Rect(0, 0, Bounds.Width, Bounds.Height),
            scale,
            _frozen,
            _virtualBounds,
            _isWindowMode,
            _selection,
            currentWindow,
            _hoveredWindows.Count,
            _cursorGlobal,
            _settings.LoupeEnabled));
    }

    private sealed class OverlayDrawOp(
        Rect bounds,
        double renderScale,
        SKBitmap frozen,
        RectD virtualBounds,
        bool isWindowMode,
        RectD? selection,
        CapturableWindow? hoveredWindow,
        int overlappingCount,
        PointD cursorGlobal,
        bool showLoupe) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public void Dispose() { }
        public bool Equals(ICustomDrawOperation? other) => false;
        public bool HitTest(Point p) => true;

        public void Render(ImmediateDrawingContext context)
        {
            var leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (leaseFeature is null) return;
            using var lease = leaseFeature.Lease();
            var canvas = lease.SkCanvas;

            canvas.Save();
            var invScale = (float)(1.0 / (renderScale > 0 ? renderScale : 1.0));
            canvas.Scale(invScale, invScale);

            // Draw frozen virtual desktop 1:1 in physical pixels
            canvas.DrawBitmap(frozen, 0, 0);

            var fullRect = new SKRect(0, 0, frozen.Width, frozen.Height);
            var activeRect = isWindowMode
                ? hoveredWindow?.Frame.Standardized()
                : selection?.Standardized();

            // Dark veil outside selection
            using var veilPaint = new SKPaint { Color = new SKColor(0, 0, 0, 110), Style = SKPaintStyle.Fill };
            if (activeRect is { Width: > 0, Height: > 0 } r)
            {
                var local = ToLocalSK(r);
                using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
                path.AddRect(fullRect);
                path.AddRect(local);
                canvas.DrawPath(path, veilPaint);

                var accent = AtlasDesignTokens.Accent.Dark;
                var accentColor = new SKColor(accent.R, accent.G, accent.B, 255);
                using var borderPaint = new SKPaint
                {
                    Color = accentColor,
                    Style = SKPaintStyle.Stroke,
                    StrokeWidth = isWindowMode ? 3f : 2f,
                    IsAntialias = true
                };
                canvas.DrawRect(local, borderPaint);

                if (isWindowMode && hoveredWindow is not null)
                {
                    var label = string.IsNullOrWhiteSpace(hoveredWindow.Title)
                        ? (hoveredWindow.AppName ?? "Window")
                        : hoveredWindow.Title;
                    if (overlappingCount > 1) label += "  (Tab to cycle)";
                    DrawBadge(canvas, label, local.Left + 10, local.Top + 10);
                }
                else
                {
                    // Draw 8 resize handles + dimension badge
                    using var handleFill = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill, IsAntialias = true };
                    using var handleStroke = new SKPaint { Color = accentColor, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f, IsAntialias = true };
                    foreach (var (_, pos) in SelectionGeometry.GetHandlePoints(r))
                    {
                        var hx = (float)(pos.X - virtualBounds.X);
                        var hy = (float)(pos.Y - virtualBounds.Y);
                        var hRect = new SKRect(hx - 4, hy - 4, hx + 4, hy + 4);
                        canvas.DrawRect(hRect, handleFill);
                        canvas.DrawRect(hRect, handleStroke);
                    }
                    DrawBadge(canvas, $"{(int)Math.Round(r.Width)} × {(int)Math.Round(r.Height)}", local.Left + 6, Math.Max(8, local.Top - 28));
                }
            }
            else
            {
                canvas.DrawRect(fullRect, veilPaint);
            }

            if (!isWindowMode && showLoupe)
                DrawLoupe(canvas);

            canvas.Restore();
        }

        private SKRect ToLocalSK(RectD global) => new(
            (float)(global.Left - virtualBounds.X),
            (float)(global.Top - virtualBounds.Y),
            (float)(global.Right - virtualBounds.X),
            (float)(global.Bottom - virtualBounds.Y));

        private void DrawLoupe(SKCanvas canvas)
        {
            const float diameter = 136f;
            const float radius = diameter / 2f;
            const int zoom = 8;
            const float sampleRadius = radius / zoom;

            var pos = SelectionGeometry.PlaceLoupe(cursorGlobal, diameter, 26, virtualBounds);
            var lx = (float)(pos.X - virtualBounds.X);
            var ly = (float)(pos.Y - virtualBounds.Y);
            var cx = lx + radius;
            var cy = ly + radius;

            var srcX = (float)(cursorGlobal.X - virtualBounds.X);
            var srcY = (float)(cursorGlobal.Y - virtualBounds.Y);
            var srcRect = new SKRect(srcX - sampleRadius, srcY - sampleRadius, srcX + sampleRadius, srcY + sampleRadius);
            var dstRect = new SKRect(lx, ly, lx + diameter, ly + diameter);

            canvas.Save();
            using (var clip = new SKPath())
            {
                clip.AddCircle(cx, cy, radius);
                canvas.ClipPath(clip, antialias: true);
                canvas.Clear(new SKColor(13, 17, 23, 255));
                using var nearestPaint = new SKPaint { FilterQuality = SKFilterQuality.None };
                canvas.DrawBitmap(frozen, srcRect, dstRect, nearestPaint);

                // Crosshair at exact center pixel
                using var crossPaint = new SKPaint { Color = new SKColor(10, 132, 255, 220), StrokeWidth = 1.5f, Style = SKPaintStyle.Stroke };
                canvas.DrawLine(cx - 12, cy, cx + 12, cy, crossPaint);
                canvas.DrawLine(cx, cy - 12, cx, cy + 12, crossPaint);
                canvas.DrawRect(new SKRect(cx - zoom / 2f, cy - zoom / 2f, cx + zoom / 2f, cy + zoom / 2f), crossPaint);
            }
            canvas.Restore();

            using var rim = new SKPaint { Color = SKColors.White, StrokeWidth = 2f, Style = SKPaintStyle.Stroke, IsAntialias = true };
            canvas.DrawCircle(cx, cy, radius, rim);

            var readout = selection is { Width: > 0, Height: > 0 } s
                ? $"{(int)cursorGlobal.X}, {(int)cursorGlobal.Y}  ·  {(int)Math.Round(s.Width)} × {(int)Math.Round(s.Height)}"
                : $"{(int)cursorGlobal.X}, {(int)cursorGlobal.Y}";
            DrawBadge(canvas, readout, lx, ly + diameter + 6);
        }

        private static void DrawBadge(SKCanvas canvas, string text, float x, float y)
        {
            using var fontPaint = new SKPaint
            {
                Color = new SKColor(230, 237, 243, 255),
                TextSize = 12f,
                IsAntialias = true,
                Typeface = SKTypeface.FromFamilyName("Cascadia Mono", SKFontStyle.Bold) ?? SKTypeface.Default
            };
            var textW = fontPaint.MeasureText(text);
            var pill = new SKRect(x, y, x + textW + 14, y + 22);
            using var bg = new SKPaint { Color = new SKColor(13, 17, 23, 225), Style = SKPaintStyle.Fill, IsAntialias = true };
            using var stroke = new SKPaint { Color = new SKColor(61, 68, 77, 255), Style = SKPaintStyle.Stroke, StrokeWidth = 1f, IsAntialias = true };
            canvas.DrawRoundRect(pill, 6, 6, bg);
            canvas.DrawRoundRect(pill, 6, 6, stroke);
            canvas.DrawText(text, x + 7, y + 15, fontPaint);
        }
    }
}
