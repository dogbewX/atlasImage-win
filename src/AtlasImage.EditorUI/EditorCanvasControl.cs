using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Threading;
using AtlasImage.Annotations;
using AtlasImage.Core;
using AtlasKitWin.Tokens;
using SkiaSharp;
using Geometry = AtlasImage.Annotations.Geometry;

namespace AtlasImage.EditorUI;

/// <summary>
/// Interactive GPU-accelerated Skia canvas supporting all 20 Annotation & Paint tools,
/// handles, marching ants pixel selection, adaptive gridlines, inline text editor, and eyedropper HUD.
/// </summary>
public sealed class EditorCanvasControl : Panel
{
    private readonly EditorState _state;
    private readonly SkiaSurfaceView _surface;
    private readonly TextBox _inlineEditor;
    private readonly DispatcherTimer _antsTimer;

    private float _antsPhase;
    private Annotation? _draftItem;
    private RectD? _cropDraft;
    private RectD? _marqueeDraft;
    private List<PointD>? _freeformDraft;
    private List<PointD>? _polygonDraft;
    private List<PointD>? _curveDraft; // step 0: dragging line [s,e], step 1: bend c1, step 2: bend c2
    private int _curveStage;

    private bool _isPointerDown;
    private bool _isRightButton;
    private PointD _dragStart;
    private PointD _lastDocPoint;
    private PointD _hoverDocPoint;
    private bool _hasHover;
    private SKColor? _eyedropperHoverColor;

    // Selection move/resize state
    private bool _movingSelection;
    private bool _liftingPixelDrag;
    private HandleKind _activeHandle = HandleKind.None;
    private int _activeHandleIndex = -1;
    private Annotation? _handleOriginalItem;
    private readonly InlineTextEditSession _inlineSession;
    private bool _closingInlineEdit;

    public event Action<PointD?>? PointerDocumentMoved;
    public event Action<double>? ZoomWheelRequested;

    public EditorCanvasControl(EditorState state)
    {
        _state = state;
        Focusable = true;
        ClipToBounds = false;

        _surface = new SkiaSurfaceView(this);
        Children.Add(_surface);

        _inlineEditor = new TextBox
        {
            IsVisible = false,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinWidth = 100,
            MinHeight = 28,
            Padding = new Thickness(4, 2),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top
        };
        _inlineSession = new InlineTextEditSession(state, () => _inlineEditor.Text);
        // The session (subscribed first) commits on a tool switch; the box is torn down after the input settles.
        state.ToolChanging += _ => { if (_inlineEditor.IsVisible) ScheduleInlineTeardown(); };
        _inlineEditor.KeyDown += OnInlineEditorKeyDown;
        _inlineEditor.LostFocus += (_, _) => CommitInlineEdit();
        Children.Add(_inlineEditor);

        _antsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        _antsTimer.Tick += (_, _) =>
        {
            if (_state.PixelSelection is not null || _marqueeDraft is not null || _freeformDraft is not null)
            {
                _antsPhase = (_antsPhase + 1.5f) % 12f;
                _surface.InvalidateVisual();
            }
        };
        _antsTimer.Start();

        _state.StateChanged += () =>
        {
            UpdateCanvasSize();
            _surface.InvalidateVisual();
        };
        UpdateCanvasSize();
    }

    public bool IsEditingText => _inlineSession.IsActive;

    public void StopTimers() => _antsTimer.Stop();

    public void UpdateCanvasSize()
    {
        var w = Math.Max(1, _state.Document.CanvasSize.Width * _state.Zoom);
        var h = Math.Max(1, _state.Document.CanvasSize.Height * _state.Zoom);
        Width = w;
        Height = h;
        _surface.Width = w;
        _surface.Height = h;
    }

    public void ConfirmActiveDraft()
    {
        if (_inlineSession.IsActive) { CommitInlineEdit(); return; }

        if (_cropDraft is { Width: >= 2, Height: >= 2 } crop)
        {
            _cropDraft = null;
            _state.Commit(DocumentOps.Crop(_state.Document, crop), clearPixelSelection: true);
            _state.SetTool(EditorTool.Select);
            return;
        }

        if (_polygonDraft is { Count: >= 3 } poly)
        {
            FinalizePolygon(poly);
            return;
        }

        if (_curveDraft is { Count: 4 } curve)
        {
            FinalizeCurve(curve);
        }
    }

    public void CancelActiveDraft()
    {
        if (_inlineSession.Discard())
        {
            ScheduleInlineTeardown();
            return;
        }

        if (_cropDraft is not null || _polygonDraft is not null || _curveDraft is not null || _draftItem is not null)
        {
            _cropDraft = null;
            _polygonDraft = null;
            _curveDraft = null;
            _curveStage = 0;
            _draftItem = null;
            _surface.InvalidateVisual();
            return;
        }

        if (_state.PixelSelection is not null)
        {
            _state.SetPixelSelection(null);
            return;
        }

        _state.ClearSelection();
        _state.SetTool(EditorTool.Select);
    }

    public bool HandleBackspaceInDraft()
    {
        if (_polygonDraft is { Count: > 1 } poly)
        {
            poly.RemoveAt(poly.Count - 1);
            _surface.InvalidateVisual();
            return true;
        }
        return false;
    }

    private PointD ToDoc(Point pt) => new(pt.X / _state.Zoom, pt.Y / _state.Zoom);

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            e.Handled = true;
            ZoomWheelRequested?.Invoke(e.Delta.Y > 0 ? 1.15 : 1.0 / 1.15);
            return;
        }
        base.OnPointerWheelChanged(e);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hasHover = false;
        _eyedropperHoverColor = null;
        PointerDocumentMoved?.Invoke(null);
        _surface.InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_inlineSession.IsActive)
        {
            var posInBox = e.GetPosition(_inlineEditor);
            if (posInBox.X >= 0 && posInBox.Y >= 0 && posInBox.X <= _inlineEditor.Bounds.Width && posInBox.Y <= _inlineEditor.Bounds.Height)
                return;
            CommitInlineEdit();
        }

        Focus();
        var props = e.GetCurrentPoint(this).Properties;
        if (!props.IsLeftButtonPressed && !props.IsRightButtonPressed) return;

        _isRightButton = props.IsRightButtonPressed;
        var docPt = ToDoc(e.GetPosition(this));
        _dragStart = docPt;
        _lastDocPoint = docPt;
        _isPointerDown = true;

        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);

        // Double-click handling
        if (e.ClickCount >= 2 && !_isRightButton)
        {
            if (_state.ActiveTool == EditorTool.Polygon && _polygonDraft is { Count: >= 3 } poly)
            {
                FinalizePolygon(poly);
                _isPointerDown = false;
                return;
            }
            var hit = Geometry.TopHit(_state.Document, docPt, 6.0 / _state.Zoom);
            if (hit is { Kind: AnnotationKind.Text or AnnotationKind.Bullet })
            {
                BeginInlineEdit(hit);
                _isPointerDown = false;
                return;
            }
        }

        // Clear pixel selection when clicking outside it (except Fill tool, which clips to it)
        if (_state.PixelSelection is { } existingPx && _state.ActiveTool != EditorTool.Fill)
        {
            if (existingPx.Bounds.Contains(docPt) && _state.ActiveTool is EditorTool.Select or EditorTool.PixelSelectRect or EditorTool.PixelSelectFreeform)
            {
                _liftingPixelDrag = true;
                e.Pointer.Capture(this);
                return;
            }
            else if (_state.ActiveTool is not EditorTool.PixelSelectRect and not EditorTool.PixelSelectFreeform)
            {
                _state.SetPixelSelection(null);
            }
        }

        switch (_state.ActiveTool)
        {
            case EditorTool.Select:
                HandleSelectPress(docPt, shift, alt, e);
                break;

            case EditorTool.Text:
                if (!_state.CanDrawOnActiveLayer()) { _isPointerDown = false; return; }
                BeginNewText(docPt);
                _isPointerDown = false;
                break;

            case EditorTool.Bullet:
                if (!_state.CanDrawOnActiveLayer()) { _isPointerDown = false; return; }
                PlaceBullet(docPt);
                _isPointerDown = false;
                break;

            case EditorTool.Fill:
                if (!_state.CanDrawOnActiveLayer()) { _isPointerDown = false; return; }
                ExecuteFloodFill(docPt, _isRightButton ? _state.Color2 : _state.Color1, contiguous: !alt);
                _isPointerDown = false;
                break;

            case EditorTool.Eyedropper:
                PickColorAt(docPt, isSecondary: _isRightButton);
                _isPointerDown = false;
                break;

            case EditorTool.Polygon:
                if (!_state.CanDrawOnActiveLayer()) { _isPointerDown = false; return; }
                HandlePolygonPress(docPt, shift);
                e.Pointer.Capture(this);
                break;

            case EditorTool.Curve:
                if (!_state.CanDrawOnActiveLayer()) { _isPointerDown = false; return; }
                HandleCurvePress(docPt);
                e.Pointer.Capture(this);
                break;

            case EditorTool.Crop:
                _cropDraft = new RectD(docPt.X, docPt.Y, 0, 0);
                e.Pointer.Capture(this);
                break;

            case EditorTool.PixelSelectRect:
                _state.SetPixelSelection(null);
                _marqueeDraft = new RectD(docPt.X, docPt.Y, 0, 0);
                e.Pointer.Capture(this);
                break;

            case EditorTool.PixelSelectFreeform:
                _state.SetPixelSelection(null);
                _freeformDraft = [docPt];
                e.Pointer.Capture(this);
                break;

            case EditorTool.Pencil:
            case EditorTool.Brush:
            case EditorTool.Eraser:
                if (!_state.CanDrawOnActiveLayer()) { _isPointerDown = false; return; }
                BeginStroke(docPt, shift, alt);
                e.Pointer.Capture(this);
                break;

            default:
                if (!_state.CanDrawOnActiveLayer()) { _isPointerDown = false; return; }
                BeginShapeOrAnnotationDrag(docPt);
                e.Pointer.Capture(this);
                break;
        }

        _surface.InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var docPt = ToDoc(e.GetPosition(this));
        _hoverDocPoint = docPt;
        _hasHover = true;
        PointerDocumentMoved?.Invoke(docPt);

        if (_state.ActiveTool == EditorTool.Eyedropper)
        {
            _eyedropperHoverColor = SampleColor(docPt);
            _surface.InvalidateVisual();
        }

        if (!_isPointerDown) return;

        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var alt = e.KeyModifiers.HasFlag(KeyModifiers.Alt);

        if (_liftingPixelDrag)
        {
            if (double.Hypot(docPt.X - _dragStart.X, docPt.Y - _dragStart.Y) >= 2.0)
            {
                _liftingPixelDrag = false;
                if (_state.LiftPixelSelection(keepHole: !alt))
                {
                    _movingSelection = true;
                    _state.PushUndoCheckpoint();
                }
            }
            return;
        }

        if (_activeHandle != HandleKind.None && _handleOriginalItem is { } orig)
        {
            var updated = ApplyHandleResize(orig, _activeHandle, _activeHandleIndex, docPt, shift);
            _state.ReplaceDocumentWithoutUndo(DocumentOps.UpdateItem(_state.Document, updated));
            _surface.InvalidateVisual();
            return;
        }

        if (_movingSelection)
        {
            var dx = docPt.X - _lastDocPoint.X;
            var dy = docPt.Y - _lastDocPoint.Y;
            _state.ReplaceDocumentWithoutUndo(DocumentOps.MoveItems(_state.Document, _state.SelectedIds, dx, dy));
            _lastDocPoint = docPt;
            _surface.InvalidateVisual();
            return;
        }

        if (_cropDraft is not null)
        {
            _cropDraft = MakeRect(_dragStart, docPt, shift);
            _surface.InvalidateVisual();
            return;
        }

        if (_marqueeDraft is not null)
        {
            _marqueeDraft = MakeRect(_dragStart, docPt, shift);
            _surface.InvalidateVisual();
            return;
        }

        if (_freeformDraft is not null)
        {
            if (double.Hypot(docPt.X - _freeformDraft[^1].X, docPt.Y - _freeformDraft[^1].Y) >= 2.0)
                _freeformDraft.Add(docPt);
            _surface.InvalidateVisual();
            return;
        }

        if (_polygonDraft is { Count: >= 2 } poly)
        {
            poly[^1] = shift ? Geometry.ConstrainAngle45(poly[^2], docPt) : docPt;
            _surface.InvalidateVisual();
            return;
        }

        if (_curveDraft is { Count: 4 } curve)
        {
            if (_curveStage == 0)
            {
                var end = shift ? Geometry.ConstrainAngle45(curve[0], docPt) : docPt;
                curve[3] = end;
                curve[1] = new PointD(curve[0].X + (end.X - curve[0].X) / 3.0, curve[0].Y + (end.Y - curve[0].Y) / 3.0);
                curve[2] = new PointD(curve[0].X + 2.0 * (end.X - curve[0].X) / 3.0, curve[0].Y + 2.0 * (end.Y - curve[0].Y) / 3.0);
            }
            else if (_curveStage == 1)
            {
                curve[1] = docPt;
                curve[2] = docPt;
            }
            else if (_curveStage == 2)
            {
                curve[2] = docPt;
            }
            _surface.InvalidateVisual();
            return;
        }

        if (_draftItem is not null)
        {
            if (_draftItem.Kind == AnnotationKind.Stroke)
            {
                var pts = _draftItem.Points?.ToList() ?? [];
                if (shift && pts.Count >= 1)
                {
                    if (pts.Count == 1) pts.Add(docPt);
                    else pts[^1] = docPt;
                }
                else if (pts.Count == 0 || double.Hypot(docPt.X - pts[^1].X, docPt.Y - pts[^1].Y) >= 1.5)
                {
                    pts.Add(docPt);
                }
                _draftItem = (_draftItem with { Points = pts }).WithSyncedFrame();
            }
            else if (_draftItem.IsLinear)
            {
                var end = shift ? Geometry.ConstrainAngle45(_dragStart, docPt) : docPt;
                _draftItem = (_draftItem with { Start = _dragStart, End = end }).WithSyncedFrame();
            }
            else
            {
                var r = MakeRect(_dragStart, docPt, shift);
                _draftItem = _draftItem with
                {
                    Frame = r,
                    Points = _draftItem.Kind == AnnotationKind.Shape && _draftItem.Shape == ShapeKind.Callout
                        ? [ShapePaths.DefaultCalloutTip(r)]
                        : _draftItem.Points
                };
            }
            _surface.InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_isPointerDown) return;
        _isPointerDown = false;
        e.Pointer.Capture(null);

        if (_liftingPixelDrag)
        {
            _liftingPixelDrag = false;
            return;
        }

        if (_activeHandle != HandleKind.None)
        {
            _activeHandle = HandleKind.None;
            _handleOriginalItem = null;
            _surface.InvalidateVisual();
            return;
        }

        if (_movingSelection)
        {
            _movingSelection = false;
            _surface.InvalidateVisual();
            return;
        }

        if (_marqueeDraft is { } m)
        {
            _marqueeDraft = null;
            if (_state.ActiveTool == EditorTool.Select)
            {
                var hits = _state.Document.Items
                    .Where(i => _state.Document.IsEditable(i) && RectContains(m, Geometry.BoundsOf(i)))
                    .Select(i => i.Id);
                _state.SetSelection(hits);
            }
            else if (m.Width >= 2 && m.Height >= 2)
            {
                _state.SetPixelSelection(new PixelRegion.Rect(m.Standardized()));
            }
            _surface.InvalidateVisual();
            return;
        }

        if (_freeformDraft is { } ff)
        {
            _freeformDraft = null;
            if (ff.Count >= 3)
                _state.SetPixelSelection(new PixelRegion.Freeform(ff));
            _surface.InvalidateVisual();
            return;
        }

        if (_curveDraft is { Count: 4 } curve)
        {
            if (_curveStage == 0)
            {
                if (double.Hypot(curve[3].X - curve[0].X, curve[3].Y - curve[0].Y) < 2)
                {
                    _curveDraft = null;
                    _curveStage = 0;
                }
                else _curveStage = 1;
            }
            else if (_curveStage == 1)
            {
                _curveStage = 2;
            }
            else if (_curveStage == 2)
            {
                FinalizeCurve(curve);
            }
            _surface.InvalidateVisual();
            return;
        }

        if (_draftItem is { } item)
        {
            _draftItem = null;
            bool valid = item.Kind == AnnotationKind.Stroke
                || (item.IsLinear && item.Start is { } s && item.End is { } en && double.Hypot(en.X - s.X, en.Y - s.Y) >= 2)
                || (item.Frame.Width >= 2 && item.Frame.Height >= 2);
            if (valid)
            {
                if (item.Kind == AnnotationKind.Stroke && item.Points is { Count: > 0 } pts)
                    _state.LastStrokeEndPoint = pts[^1];
                _state.Commit(DocumentOps.AddItem(_state.Document, item));
                _state.SetSelection([item.Id]);
            }
            _surface.InvalidateVisual();
        }
    }

    private void HandleSelectPress(PointD docPt, bool shift, bool alt, PointerPressedEventArgs e)
    {
        // Check handles of single selected item first
        if (_state.SelectedIds.Count == 1)
        {
            var sel = _state.Document.Items.FirstOrDefault(i => _state.SelectedIds.Contains(i.Id));
            if (sel is not null)
            {
                var tol = 8.0 / _state.Zoom;
                foreach (var (hk, idx, pos) in Geometry.GetHandles(sel))
                {
                    if (Math.Abs(docPt.X - pos.X) <= tol && Math.Abs(docPt.Y - pos.Y) <= tol)
                    {
                        _activeHandle = hk;
                        _activeHandleIndex = idx;
                        _handleOriginalItem = sel;
                        _state.PushUndoCheckpoint();
                        e.Pointer.Capture(this);
                        return;
                    }
                }
            }
        }

        var hit = Geometry.TopHit(_state.Document, docPt, 6.0 / _state.Zoom);
        if (hit is not null)
        {
            if (shift)
            {
                var next = _state.SelectedIds.ToHashSet();
                if (!next.Add(hit.Id)) next.Remove(hit.Id);
                _state.SetSelection(next);
            }
            else if (!_state.SelectedIds.Contains(hit.Id))
            {
                _state.SetSelection([hit.Id]);
            }

            if (alt && _state.SelectedIds.Count > 0)
            {
                var (dupDoc, newIds) = DocumentOps.DuplicateItems(_state.Document, _state.SelectedIds, 0, 0);
                _state.Commit(dupDoc);
                _state.SetSelection(newIds);
            }
            else
            {
                _state.PushUndoCheckpoint();
            }
            _movingSelection = true;
            e.Pointer.Capture(this);
        }
        else
        {
            if (!shift) _state.ClearSelection();
            _marqueeDraft = new RectD(docPt.X, docPt.Y, 0, 0);
            e.Pointer.Capture(this);
        }
    }

    private void BeginStroke(PointD docPt, bool shift, bool alt)
    {
        var bk = _state.ActiveTool == EditorTool.Pencil ? BrushKind.Pencil
            : _state.ActiveTool == EditorTool.Eraser ? BrushKind.Eraser : _state.ActiveBrush;

        var color = bk == BrushKind.Eraser
            ? (alt ? Rgba.Clear : _state.Color2)
            : (_isRightButton ? _state.Color2 : _state.Color1);

        var pts = new List<PointD>();
        if (shift && _state.LastStrokeEndPoint is { } prev)
            pts.Add(prev);
        pts.Add(docPt);

        _draftItem = new Annotation
        {
            Kind = AnnotationKind.Stroke,
            Brush = bk,
            Points = pts,
            Style = new Style(color, null, _state.CurrentBrushSize(), _state.DefaultStyle.Opacity, false),
            Intensity = _state.BlurIntensity,
            Seed = (ulong)Random.Shared.NextInt64(1, long.MaxValue),
            LayerId = _state.Document.ActiveLayerId
        }.WithSyncedFrame();
    }

    private void BeginShapeOrAnnotationDrag(PointD docPt)
    {
        var stroke = _isRightButton ? _state.Color2 : _state.Color1;
        var fill = _isRightButton && _state.ActiveTool == EditorTool.Shape
            ? (_state.DefaultStyle.Fill is not null ? _state.Color1 : (Rgba?)null)
            : _state.DefaultStyle.Fill;

        var kind = _state.ActiveTool switch
        {
            EditorTool.Rect => AnnotationKind.Rect,
            EditorTool.Ellipse => AnnotationKind.Ellipse,
            EditorTool.Line => AnnotationKind.Line,
            EditorTool.Arrow => AnnotationKind.Arrow,
            EditorTool.Highlight => AnnotationKind.Highlight,
            EditorTool.Blur => AnnotationKind.Blur,
            EditorTool.Pixelate => AnnotationKind.Pixelate,
            EditorTool.Shape => AnnotationKind.Shape,
            _ => AnnotationKind.Rect
        };

        var style = kind == AnnotationKind.Highlight
            ? new Style(Rgba.Yellow, null, 0, 1.0, false)
            : _state.DefaultStyle with { Stroke = stroke, Fill = fill };

        _draftItem = new Annotation
        {
            Kind = kind,
            Frame = new RectD(docPt.X, docPt.Y, 0, 0),
            Start = kind is AnnotationKind.Line or AnnotationKind.Arrow ? docPt : null,
            End = kind is AnnotationKind.Line or AnnotationKind.Arrow ? docPt : null,
            Shape = kind == AnnotationKind.Shape ? _state.ActiveShape : null,
            Style = style,
            Intensity = _state.BlurIntensity,
            LayerId = _state.Document.ActiveLayerId
        };
    }

    private void HandlePolygonPress(PointD docPt, bool shift)
    {
        if (_polygonDraft is null)
        {
            _polygonDraft = [docPt, docPt];
        }
        else
        {
            var first = _polygonDraft[0];
            if (_polygonDraft.Count >= 3 && double.Hypot(docPt.X - first.X, docPt.Y - first.Y) <= 8.0 / _state.Zoom)
            {
                FinalizePolygon(_polygonDraft);
                return;
            }
            var pt = shift ? Geometry.ConstrainAngle45(_polygonDraft[^2], docPt) : docPt;
            _polygonDraft[^1] = pt;
            _polygonDraft.Add(pt);
        }
    }

    private void FinalizePolygon(List<PointD> pts)
    {
        var clean = pts.Count > 1 && pts[^1] == pts[^2] ? pts[..^1] : pts;
        _polygonDraft = null;
        if (clean.Count < 3) return;
        var item = new Annotation
        {
            Kind = AnnotationKind.Shape,
            Shape = ShapeKind.Polygon,
            Points = clean.ToList(),
            Style = _state.DefaultStyle,
            LayerId = _state.Document.ActiveLayerId
        }.WithSyncedFrame();
        _state.Commit(DocumentOps.AddItem(_state.Document, item));
        _state.SetSelection([item.Id]);
    }

    private void HandleCurvePress(PointD docPt)
    {
        if (_curveDraft is null)
        {
            _curveDraft = [docPt, docPt, docPt, docPt];
            _curveStage = 0;
        }
        else if (_curveStage == 1)
        {
            _curveDraft[1] = docPt;
            _curveDraft[2] = docPt;
        }
        else if (_curveStage == 2)
        {
            _curveDraft[2] = docPt;
        }
    }

    private void FinalizeCurve(List<PointD> pts)
    {
        _curveDraft = null;
        _curveStage = 0;
        var item = new Annotation
        {
            Kind = AnnotationKind.Shape,
            Shape = ShapeKind.Curve,
            Points = pts.ToList(),
            Style = _state.DefaultStyle with { Fill = null, Outline = true },
            LayerId = _state.Document.ActiveLayerId
        }.WithSyncedFrame();
        _state.Commit(DocumentOps.AddItem(_state.Document, item));
        _state.SetSelection([item.Id]);
    }

    private void PlaceBullet(PointD docPt)
    {
        var n = _state.Document.NextBullet;
        var label = _state.BulletOptions.Style.LabelFor(n, _state.BulletOptions.CurrentSymbol);
        const double size = 28;
        var item = new Annotation
        {
            Kind = AnnotationKind.Bullet,
            Frame = new RectD(docPt.X - size / 2, docPt.Y - size / 2, size, size),
            Style = _state.DefaultStyle,
            Number = _state.BulletOptions.Style.Counts() ? n : null,
            Text = label,
            LayerId = _state.Document.ActiveLayerId
        };
        var nextDoc = DocumentOps.AddItem(_state.Document, item);
        if (_state.BulletOptions.Style.Counts())
            nextDoc = nextDoc with { NextBullet = n + 1 };
        _state.Commit(nextDoc);
        _state.SetSelection([item.Id]);
    }

    private void ExecuteFloodFill(PointD docPt, Rgba color, bool contiguous)
    {
        var scale = _state.Document.Image.Scale > 0 ? _state.Document.Image.Scale : 1.0;
        using var composite = Renderer.Render(_state.Document, scale);
        if (composite is null) return;

        int sx = (int)Math.Floor(docPt.X * scale);
        int sy = (int)Math.Floor(docPt.Y * scale);
        using var clip = _state.PixelSelection?.ToSKPath(scale);
        var res = FloodFill.Fill(composite, sx, sy, _state.FillTolerance, contiguous, clip);
        if (res is null) return;

        using (res.Mask)
        {
            var frame = new RectD(res.PixelRect.X / scale, res.PixelRect.Y / scale, res.PixelRect.Width / scale, res.PixelRect.Height / scale);
            var item = new Annotation
            {
                Kind = AnnotationKind.Fill,
                Frame = frame,
                Style = new Style(color, null, 0),
                Mask = new ImageRef(res.Mask, scale),
                LayerId = _state.Document.ActiveLayerId
            };
            _state.Commit(DocumentOps.AddItem(_state.Document, item));
            _state.SetSelection([item.Id]);
        }
    }

    private SKColor? SampleColor(PointD docPt)
    {
        var scale = _state.Document.Image.Scale > 0 ? _state.Document.Image.Scale : 1.0;
        using var composite = Renderer.Render(_state.Document, scale);
        if (composite is null) return null;
        int x = Math.Clamp((int)Math.Floor(docPt.X * scale), 0, composite.Width - 1);
        int y = Math.Clamp((int)Math.Floor(docPt.Y * scale), 0, composite.Height - 1);
        return composite.GetPixel(x, y);
    }

    private void PickColorAt(PointD docPt, bool isSecondary)
    {
        if (SampleColor(docPt) is not { } sk) return;
        var rgba = Rgba.FromSKColor(sk);
        if (isSecondary) _state.SetColor2(rgba, addRecent: true);
        else _state.SetColor1(rgba, addRecent: true);
        _state.SetTool(_state.PreviousTool == EditorTool.Eyedropper ? EditorTool.Pencil : _state.PreviousTool);
    }

    // --- Inline Text / Bullet Editor ---

    private void BeginNewText(PointD docPt)
    {
        var item = new Annotation
        {
            Kind = AnnotationKind.Text,
            Frame = new RectD(docPt.X, docPt.Y, 180, Math.Max(30, _state.DefaultTextStyle.FontSize * 1.6)),
            Text = string.Empty,
            TextStyle = _state.DefaultTextStyle,
            Style = _state.DefaultStyle,
            LayerId = _state.Document.ActiveLayerId
        };
        _state.Commit(DocumentOps.AddItem(_state.Document, item));
        _state.SetSelection([item.Id]);
        BeginInlineEdit(item);
    }

    private void BeginInlineEdit(Annotation item)
    {
        _inlineSession.Begin(item.Id, item.Kind == AnnotationKind.Bullet);
        _inlineEditor.Text = item.Text ?? item.Number?.ToString() ?? string.Empty;
        _inlineEditor.FontSize = Math.Max(11, (item.TextStyle?.FontSize ?? 16) * _state.Zoom);
        _inlineEditor.Margin = new Thickness(item.Frame.Left * _state.Zoom, item.Frame.Top * _state.Zoom, 0, 0);
        _inlineEditor.Width = Math.Max(120, item.Frame.Width * _state.Zoom);
        _inlineEditor.IsVisible = true;
        _inlineEditor.Focus();
        _inlineEditor.SelectAll();
    }

    private void OnInlineEditorKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (_inlineSession.Discard())
                ScheduleInlineTeardown();
        }
        else if (e.Key == Key.Enter && (_inlineSession.IsBullet || e.KeyModifiers.HasFlag(KeyModifiers.Control)))
        {
            e.Handled = true;
            CommitInlineEdit();
        }
    }

    private void CommitInlineEdit()
    {
        // The document mutation happens now; hiding the box and moving focus are deferred so they never
        // run inside the TextBox's own focus / key handling (Mac Issue #1).
        if (_inlineSession.Commit(_inlineEditor.Text))
            ScheduleInlineTeardown();
    }

    private void ScheduleInlineTeardown()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (VisualRoot is null || _closingInlineEdit) return;
            if (_inlineSession.IsActive) return; // A new inline edit started before this ran.
            _inlineEditor.IsVisible = false;
            var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
            if (focused is null || ReferenceEquals(focused, _inlineEditor) || ReferenceEquals(focused, this))
                Focus();
        }, DispatcherPriority.Input);
    }

    /// <summary>
    /// Called when the editor window is closing: drops any open inline edit without touching the
    /// document or focus, and suppresses pending deferred teardowns.
    /// </summary>
    public void DiscardActiveInlineEditOnClose()
    {
        _closingInlineEdit = true;
        _inlineSession.Discard();
    }

    private static RectD MakeRect(PointD a, PointD b, bool square)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        if (square)
        {
            var side = Math.Max(Math.Abs(dx), Math.Abs(dy));
            dx = dx < 0 ? -side : side;
            dy = dy < 0 ? -side : side;
        }
        return RectD.Spanning(a, new PointD(a.X + dx, a.Y + dy));
    }

    private static bool RectContains(RectD outer, RectD inner)
    {
        var o = outer.Standardized();
        var i = inner.Standardized();
        return i.Left >= o.Left && i.Top >= o.Top && i.Right <= o.Right && i.Bottom <= o.Bottom;
    }

    private static Annotation ApplyHandleResize(Annotation orig, HandleKind handle, int index, PointD cur, bool keepAspect)
    {
        if (handle == HandleKind.Start)
            return (orig with { Start = keepAspect && orig.End is { } e ? Geometry.ConstrainAngle45(e, cur) : cur }).WithSyncedFrame();
        if (handle == HandleKind.End)
            return (orig with { End = keepAspect && orig.Start is { } s ? Geometry.ConstrainAngle45(s, cur) : cur }).WithSyncedFrame();
        if (handle == HandleKind.Vertex && orig.Points is { Count: > 0 } pts && index >= 0 && index < pts.Count)
        {
            var nextPts = pts.ToList();
            nextPts[index] = cur;
            return (orig with { Points = nextPts }).WithSyncedFrame();
        }

        var f = orig.Frame.Standardized();
        double l = f.Left, t = f.Top, r = f.Right, b = f.Bottom;
        switch (handle)
        {
            case HandleKind.TopLeft: l = cur.X; t = cur.Y; break;
            case HandleKind.Top: t = cur.Y; break;
            case HandleKind.TopRight: r = cur.X; t = cur.Y; break;
            case HandleKind.Left: l = cur.X; break;
            case HandleKind.Right: r = cur.X; break;
            case HandleKind.BottomLeft: l = cur.X; b = cur.Y; break;
            case HandleKind.Bottom: b = cur.Y; break;
            case HandleKind.BottomRight: r = cur.X; b = cur.Y; break;
        }

        var next = RectD.Spanning(new PointD(l, t), new PointD(r, b));
        if (keepAspect && f.Width > 0 && f.Height > 0)
        {
            var ratio = f.Width / f.Height;
            var nw = next.Width;
            var nh = nw / ratio;
            next = new RectD(next.X, next.Y, nw, nh);
        }
        return (orig with { Frame = next }).WithSyncedFrame();
    }

    // --- Skia Custom Draw Surface ---

    private sealed class SkiaSurfaceView(EditorCanvasControl owner) : Control
    {
        public override void Render(DrawingContext context)
        {
            context.Custom(new CanvasDrawOp(new Rect(0, 0, Bounds.Width, Bounds.Height), owner));
        }

        private sealed class CanvasDrawOp(Rect bounds, EditorCanvasControl owner) : ICustomDrawOperation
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
                var state = owner._state;
                var zoom = (float)state.Zoom;

                canvas.Save();
                // Draw checkerboard behind transparent canvas areas
                DrawCheckerboard(canvas, (float)(state.Document.CanvasSize.Width * zoom), (float)(state.Document.CanvasSize.Height * zoom));

                canvas.Scale(zoom, zoom);
                Renderer.Draw(state.Document, canvas, state.Document.Image.Scale * zoom);

                // In-progress tool draft
                if (owner._draftItem is { } draft)
                    Renderer.DrawItem(draft, state.Document, canvas, state.Document.Image.Scale * zoom);

                if (owner._polygonDraft is { Count: >= 2 } poly)
                {
                    using var p = new SKPaint { Color = state.Color1.ToSKColor(), Style = SKPaintStyle.Stroke, StrokeWidth = (float)state.DefaultStyle.LineWidth, IsAntialias = true };
                    using var path = new SKPath();
                    path.MoveTo((float)poly[0].X, (float)poly[0].Y);
                    for (int i = 1; i < poly.Count; i++) path.LineTo((float)poly[i].X, (float)poly[i].Y);
                    canvas.DrawPath(path, p);
                }

                if (owner._curveDraft is { Count: 4 } curve)
                {
                    using var p = new SKPaint { Color = state.Color1.ToSKColor(), Style = SKPaintStyle.Stroke, StrokeWidth = (float)state.DefaultStyle.LineWidth, IsAntialias = true };
                    using var path = new SKPath();
                    path.MoveTo((float)curve[0].X, (float)curve[0].Y);
                    path.CubicTo((float)curve[1].X, (float)curve[1].Y, (float)curve[2].X, (float)curve[2].Y, (float)curve[3].X, (float)curve[3].Y);
                    canvas.DrawPath(path, p);
                }

                // Adaptive Gridlines (Spec 20)
                if (SessionViewPrefs.ShowGridlines)
                    DrawGridlines(canvas, state.Document.CanvasSize, zoom);

                // Selection outlines & handles
                var accent = AtlasDesignTokens.Accent.Dark;
                var accentSk = new SKColor(accent.R, accent.G, accent.B, 255);
                foreach (var item in state.Document.Items.Where(i => state.SelectedIds.Contains(i.Id)))
                {
                    var b = Geometry.BoundsOf(item);
                    using var sp = new SKPaint { Color = accentSk, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f / zoom, IsAntialias = true };
                    canvas.DrawRect(new SKRect((float)b.Left, (float)b.Top, (float)b.Right, (float)b.Bottom), sp);

                    if (state.SelectedIds.Count == 1)
                    {
                        float hs = 4.5f / zoom;
                        using var hf = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Fill };
                        foreach (var (_, _, pos) in Geometry.GetHandles(item))
                        {
                            var hr = new SKRect((float)pos.X - hs, (float)pos.Y - hs, (float)pos.X + hs, (float)pos.Y + hs);
                            canvas.DrawRect(hr, hf);
                            canvas.DrawRect(hr, sp);
                        }
                    }
                }

                // Crop overlay
                if (owner._cropDraft is { } crop)
                {
                    var full = new SKRect(0, 0, (float)state.Document.CanvasSize.Width, (float)state.Document.CanvasSize.Height);
                    var cr = new SKRect((float)crop.Left, (float)crop.Top, (float)crop.Right, (float)crop.Bottom);
                    using var veil = new SKPaint { Color = new SKColor(0, 0, 0, 120), Style = SKPaintStyle.Fill };
                    using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
                    path.AddRect(full);
                    path.AddRect(cr);
                    canvas.DrawPath(path, veil);
                    using var cp = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Stroke, StrokeWidth = 1.5f / zoom };
                    canvas.DrawRect(cr, cp);
                }

                // Marching ants (Pixel selection or rubber-band marquee)
                if (state.PixelSelection is { } pxSel)
                {
                    using var path = pxSel.ToSKPath(1.0);
                    DrawMarchingAnts(canvas, path, zoom, owner._antsPhase);
                }
                if (owner._marqueeDraft is { } mq)
                {
                    using var path = new SKPath();
                    path.AddRect(new SKRect((float)mq.Left, (float)mq.Top, (float)mq.Right, (float)mq.Bottom));
                    DrawMarchingAnts(canvas, path, zoom, owner._antsPhase);
                }
                if (owner._freeformDraft is { Count: >= 2 } ff)
                {
                    using var path = new SKPath();
                    path.MoveTo((float)ff[0].X, (float)ff[0].Y);
                    for (int i = 1; i < ff.Count; i++) path.LineTo((float)ff[i].X, (float)ff[i].Y);
                    DrawMarchingAnts(canvas, path, zoom, owner._antsPhase);
                }

                // Eyedropper live swatch + hex tooltip
                if (state.ActiveTool == EditorTool.Eyedropper && owner._hasHover && owner._eyedropperHoverColor is { } ec)
                {
                    var x = (float)owner._hoverDocPoint.X + 14f / zoom;
                    var y = (float)owner._hoverDocPoint.Y + 14f / zoom;
                    var w = 88f / zoom;
                    var h = 24f / zoom;
                    using var bg = new SKPaint { Color = new SKColor(13, 17, 23, 230), Style = SKPaintStyle.Fill };
                    canvas.DrawRoundRect(new SKRect(x, y, x + w, y + h), 4f / zoom, 4f / zoom, bg);
                    using var sw = new SKPaint { Color = ec, Style = SKPaintStyle.Fill };
                    canvas.DrawRect(new SKRect(x + 4f / zoom, y + 4f / zoom, x + 20f / zoom, y + 20f / zoom), sw);
                    using var tp = new SKPaint { Color = SKColors.White, TextSize = 11f / zoom, IsAntialias = true };
                    canvas.DrawText($"#{ec.Red:X2}{ec.Green:X2}{ec.Blue:X2}", x + 24f / zoom, y + 16f / zoom, tp);
                }

                canvas.Restore();
            }

            private static void DrawCheckerboard(SKCanvas canvas, float w, float h)
            {
                using var light = new SKPaint { Color = new SKColor(235, 235, 235) };
                using var dark = new SKPaint { Color = new SKColor(200, 200, 200) };
                canvas.DrawRect(0, 0, w, h, light);
                const float cell = 8f;
                for (float y = 0; y < h; y += cell)
                for (float x = ((int)(y / cell) % 2) * cell; x < w; x += cell * 2)
                    canvas.DrawRect(x, y, Math.Min(cell, w - x), Math.Min(cell, h - y), dark);
            }

            private static void DrawGridlines(SKCanvas canvas, SizeD size, float zoom)
            {
                float step = (10f * zoom < 6f) ? 50f : 10f;
                using var p = new SKPaint { Color = new SKColor(128, 128, 128, 85), StrokeWidth = 1f / zoom, Style = SKPaintStyle.Stroke };
                for (float x = step; x < size.Width; x += step)
                    canvas.DrawLine(x, 0, x, (float)size.Height, p);
                for (float y = step; y < size.Height; y += step)
                    canvas.DrawLine(0, y, (float)size.Width, y, p);

                if (zoom >= 6f)
                {
                    using var px = new SKPaint { Color = new SKColor(128, 128, 128, 55), StrokeWidth = 0.75f / zoom, Style = SKPaintStyle.Stroke };
                    for (float x = 1; x < size.Width; x += 1) canvas.DrawLine(x, 0, x, (float)size.Height, px);
                    for (float y = 1; y < size.Height; y += 1) canvas.DrawLine(0, y, (float)size.Width, y, px);
                }
            }

            private static void DrawMarchingAnts(SKCanvas canvas, SKPath path, float zoom, float phase)
            {
                using var white = new SKPaint { Color = SKColors.White, Style = SKPaintStyle.Stroke, StrokeWidth = 1.25f / zoom };
                canvas.DrawPath(path, white);
                using var effect = SKPathEffect.CreateDash([4f / zoom, 4f / zoom], phase / zoom);
                using var black = new SKPaint { Color = SKColors.Black, Style = SKPaintStyle.Stroke, StrokeWidth = 1.25f / zoom, PathEffect = effect };
                canvas.DrawPath(path, black);
            }
        }
    }
}
