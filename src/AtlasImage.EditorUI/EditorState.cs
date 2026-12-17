using System.Text.Json;
using AtlasImage.Annotations;
using AtlasImage.Core;
using AtlasImage.Destinations;
using SkiaSharp;

namespace AtlasImage.EditorUI;

/// <summary>
/// Full stateful controller for one Editor window: Document, Undo/Redo, Tools, Colour 1/2,
/// Selection, Pixel Selection, Layers, Zoom, Recent Colors, and Dirty/Save tracking.
/// </summary>
public sealed class EditorState
{
    private readonly AppSettings _settings;
    private readonly Stack<Document> _undoStack = new();
    private readonly Stack<Document> _redoStack = new();
    private readonly HashSet<Guid> _selectedIds = [];
    private readonly List<Rgba> _recentColors = [];

    public Document Document { get; private set; }
    public EditorTool ActiveTool { get; private set; } = EditorTool.Select;
    public EditorTool PreviousTool { get; private set; } = EditorTool.Pencil;
    public BrushKind ActiveBrush { get; set; } = BrushKind.Brush;
    public ShapeKind ActiveShape { get; set; } = ShapeKind.RoundedRect;

    public Rgba Color1 { get; private set; } = Rgba.Red;
    public Rgba Color2 { get; private set; } = Rgba.White;
    public Style DefaultStyle { get; private set; } = Style.Default;
    public TextStyle DefaultTextStyle { get; private set; } = TextStyle.Default;
    public double BlurIntensity { get; set; } = 0.5;
    public double FillTolerance { get; set; } = 0.12;
    public bool TransparentSelection { get; set; } = false;
    public bool SkipFlattenPrompt { get; set; } = false;

    public BulletOptions BulletOptions { get; set; }
    public PixelRegion? PixelSelection { get; private set; }
    public PointD? LastStrokeEndPoint { get; set; }

    public double Zoom { get; private set; } = 1.0;
    public bool IsDirty { get; private set; }
    public string? SourcePath { get; set; }
    public ImageFormat? SourceFormat { get; set; }
    public string? Subtitle { get; set; }
    public string? LayerBlockedHint { get; private set; }
    public bool HasSidecarPair { get; private set; }

    public IReadOnlySet<Guid> SelectedIds => _selectedIds;
    public IReadOnlyList<Rgba> RecentColors => _recentColors;
    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;
    public bool CanCutOrCrop => PixelSelection is not null;
    public bool CanDeleteLayer => Document.Layers.Count > 1;
    public bool CanMergeDown
    {
        get
        {
            var layers = Document.Layers;
            for (int i = 0; i < layers.Count; i++)
                if (layers[i].Id == Document.ActiveLayerId) return i > 0;
            return false;
        }
    }

    public event Action? StateChanged;

    /// <summary>Raised with the new tool when the tool is about to change, before ActiveTool is reassigned.</summary>
    public event Action<EditorTool>? ToolChanging;

    public EditorState(Document document, AppSettings settings, string? sourcePath = null, string? subtitle = null, bool hasSidecarPair = false)
    {
        HasSidecarPair = hasSidecarPair;
        _settings = settings;
        Document = DocumentOps.Normalized(document);
        SourcePath = sourcePath;
        SourceFormat = sourcePath is not null ? ImageEncoder.FromExtension(Path.GetExtension(sourcePath)) : null;
        Subtitle = subtitle;
        BulletOptions = BulletOptions.Load(settings.BulletsJson);
        LoadEditorDefaults();
        LoadRecentColors();
    }

    public void NotifyChanged() => StateChanged?.Invoke();

    /// <summary>Records that a sidecar now exists next to the saved image.</summary>
    public void MarkSidecarWritten() => HasSidecarPair = true;

    /// <summary>Writes the sidecar when the setting is on or when the opened image already had one (avoids a stale pair).</summary>
    public bool ShouldWriteSidecarOnSave() => _settings.SaveSidecar || HasSidecarPair;

    public void SetTool(EditorTool tool)
    {
        if (ActiveTool != tool)
        {
            ToolChanging?.Invoke(tool);
            if (ActiveTool != EditorTool.Eyedropper)
                PreviousTool = ActiveTool;
            ActiveTool = tool;
            LayerBlockedHint = null;
            StateChanged?.Invoke();
        }
    }

    /// <summary>The 8-shape gallery cycled by S and listed in the toolbar Shapes dropdown.</summary>
    public static IReadOnlyList<ShapeKind> ShapeGallery { get; } =
    [
        ShapeKind.RoundedRect, ShapeKind.Triangle, ShapeKind.RightTriangle,
        ShapeKind.Diamond, ShapeKind.Pentagon, ShapeKind.Hexagon, ShapeKind.Star, ShapeKind.Callout
    ];

    /// <summary>Brush kinds listed in the toolbar Brush dropdown.</summary>
    public static IReadOnlyList<BrushKind> ToolbarBrushKinds { get; } =
        [BrushKind.Brush, BrushKind.Marker, BrushKind.Calligraphy, BrushKind.Airbrush];

    public void CycleShapeKind()
    {
        int idx = -1;
        for (int i = 0; i < ShapeGallery.Count; i++)
            if (ShapeGallery[i] == ActiveShape) { idx = i; break; }
        ActiveShape = ShapeGallery[(idx + 1) % ShapeGallery.Count];
        SetTool(EditorTool.Shape);
        StateChanged?.Invoke();
    }

    public void SetBrushKind(BrushKind kind)
    {
        ActiveBrush = kind;
        SetTool(EditorTool.Brush);
        StateChanged?.Invoke();
    }

    public void SetShapeKind(ShapeKind kind)
    {
        ActiveShape = kind;
        SetTool(EditorTool.Shape);
        StateChanged?.Invoke();
    }

    public void SetColor1(Rgba color, bool addRecent = true)
    {
        Color1 = color;
        DefaultStyle = DefaultStyle with { Stroke = color };
        DefaultTextStyle = DefaultTextStyle with { Color = color };
        if (addRecent) PushRecentColor(color);
        SaveEditorDefaults();
        ApplyToSelection(item => item with
        {
            Style = item.Style with { Stroke = color },
            TextStyle = item.TextStyle is { } ts ? ts with { Color = color } : null
        });
        StateChanged?.Invoke();
    }

    public void SetColor2(Rgba color, bool addRecent = true)
    {
        Color2 = color;
        if (addRecent && color.A > 0) PushRecentColor(color);
        StateChanged?.Invoke();
    }

    public void SetFillColor(Rgba? fill)
    {
        DefaultStyle = DefaultStyle with { Fill = fill };
        SaveEditorDefaults();
        ApplyToSelection(item => item with { Style = item.Style with { Fill = fill } });
        StateChanged?.Invoke();
    }

    public void SwapColors()
    {
        (Color1, Color2) = (Color2, Color1);
        DefaultStyle = DefaultStyle with { Stroke = Color1 };
        StateChanged?.Invoke();
    }

    public void ResetColors()
    {
        Color1 = Rgba.Black;
        Color2 = Rgba.White;
        DefaultStyle = DefaultStyle with { Stroke = Color1 };
        StateChanged?.Invoke();
    }

    public void SetLineWidth(double width, bool recordUndo = true)
    {
        width = Math.Clamp(width, 0.5, 100);
        DefaultStyle = DefaultStyle with { LineWidth = width };
        if (ActiveTool is EditorTool.Pencil or EditorTool.Brush or EditorTool.Eraser)
        {
            var bk = ActiveTool == EditorTool.Pencil ? BrushKind.Pencil
                : ActiveTool == EditorTool.Eraser ? BrushKind.Eraser : ActiveBrush;
            SessionViewPrefs.BrushSizes[bk] = width;
        }
        SaveEditorDefaults();
        ApplyToSelection(item => item with { Style = item.Style with { LineWidth = width } }, recordUndo);
        StateChanged?.Invoke();
    }

    public double CurrentBrushSize()
    {
        var bk = ActiveTool == EditorTool.Pencil ? BrushKind.Pencil
            : ActiveTool == EditorTool.Eraser ? BrushKind.Eraser : ActiveBrush;
        return SessionViewPrefs.BrushSizes.TryGetValue(bk, out var s) ? s : 6;
    }

    public void AdjustBrushSize(double delta)
    {
        var next = Math.Clamp(CurrentBrushSize() + delta, 1, 100);
        var bk = ActiveTool == EditorTool.Pencil ? BrushKind.Pencil
            : ActiveTool == EditorTool.Eraser ? BrushKind.Eraser : ActiveBrush;
        SessionViewPrefs.BrushSizes[bk] = next;
        DefaultStyle = DefaultStyle with { LineWidth = next };
        StateChanged?.Invoke();
    }

    public void SetOpacity(double opacity, bool recordUndo = true)
    {
        opacity = Math.Clamp(opacity, 0.05, 1.0);
        DefaultStyle = DefaultStyle with { Opacity = opacity };
        SaveEditorDefaults();
        ApplyToSelection(item => item with { Style = item.Style with { Opacity = opacity } }, recordUndo);
        StateChanged?.Invoke();
    }

    public void SetShadow(bool shadow)
    {
        DefaultStyle = DefaultStyle with { Shadow = shadow };
        SaveEditorDefaults();
        ApplyToSelection(item => item with { Style = item.Style with { Shadow = shadow } });
        StateChanged?.Invoke();
    }

    public void SetShapeOutlineFill(bool outline, bool solidFill)
    {
        if (!outline && !solidFill) outline = true; // never both None
        var fill = solidFill ? Color2 : (Rgba?)null;
        DefaultStyle = DefaultStyle with { Outline = outline, Fill = fill };
        ApplyToSelection(item => item with { Style = item.Style with { Outline = outline, Fill = fill } });
        StateChanged?.Invoke();
    }

    public void SetIntensity(double intensity, bool recordUndo = true)
    {
        BlurIntensity = Math.Clamp(intensity, 0.0, 1.0);
        ApplyToSelection(item => item with { Intensity = BlurIntensity }, recordUndo);
        StateChanged?.Invoke();
    }

    public void UpdateTextStyle(Func<TextStyle, TextStyle> transform)
    {
        DefaultTextStyle = transform(DefaultTextStyle);
        SaveEditorDefaults();
        ApplyToSelection(item => item.Kind == AnnotationKind.Text
            ? item with { TextStyle = transform(item.TextStyle ?? DefaultTextStyle) }
            : item);
        StateChanged?.Invoke();
    }

    public bool CanDrawOnActiveLayer()
    {
        var layer = Document.ActiveLayer;
        if (layer is null) return true;
        if (!layer.IsVisible)
        {
            LayerBlockedHint = $"Active layer \"{layer.Name}\" is hidden — show it in Layers to draw.";
            StateChanged?.Invoke();
            return false;
        }
        if (layer.IsLocked)
        {
            LayerBlockedHint = $"Active layer \"{layer.Name}\" is locked — unlock it in Layers to draw.";
            StateChanged?.Invoke();
            return false;
        }
        LayerBlockedHint = null;
        return true;
    }

    // --- Commit & Undo/Redo ---

    public void Commit(Document next, bool clearPixelSelection = false)
    {
        _undoStack.Push(Document);
        _redoStack.Clear();
        Document = DocumentOps.Normalized(next);
        IsDirty = true;
        if (clearPixelSelection) PixelSelection = null;
        PruneSelection();
        StateChanged?.Invoke();
    }

    public void PushUndoCheckpoint()
    {
        _undoStack.Push(Document);
        _redoStack.Clear();
    }

    public void ReplaceDocumentWithoutUndo(Document next)
    {
        Document = DocumentOps.Normalized(next);
        IsDirty = true;
        PruneSelection();
        StateChanged?.Invoke();
    }

    public void Undo()
    {
        if (_undoStack.Count == 0) return;
        _redoStack.Push(Document);
        Document = _undoStack.Pop();
        IsDirty = true;
        PruneSelection();
        StateChanged?.Invoke();
    }

    public void Redo()
    {
        if (_redoStack.Count == 0) return;
        _undoStack.Push(Document);
        Document = _redoStack.Pop();
        IsDirty = true;
        PruneSelection();
        StateChanged?.Invoke();
    }

    public void MarkSaved(string path, ImageFormat format)
    {
        SourcePath = path;
        SourceFormat = format;
        IsDirty = false;
        _settings.AddRecentFile(path);
        StateChanged?.Invoke();
    }

    // --- Selection & Pixel Selection ---

    public void SetSelection(IEnumerable<Guid> ids)
    {
        _selectedIds.Clear();
        foreach (var id in ids)
        {
            var item = Document.Items.FirstOrDefault(i => i.Id == id);
            if (item is not null && Document.IsEditable(item))
            {
                _selectedIds.Add(id);
                var lid = Document.LayerIdOf(item);
                if (Document.ActiveLayerId != lid)
                    Document = Document with { ActiveLayerId = lid };
            }
        }
        StateChanged?.Invoke();
    }

    public void ClearSelection()
    {
        _selectedIds.Clear();
        StateChanged?.Invoke();
    }

    public void SelectAllObjects()
    {
        SetSelection(Document.Items.Where(Document.IsEditable).Select(i => i.Id));
        SetTool(EditorTool.Select);
    }

    public void SelectAllPixels()
    {
        PixelSelection = new PixelRegion.Rect(new RectD(0, 0, Document.CanvasSize.Width, Document.CanvasSize.Height));
        StateChanged?.Invoke();
    }

    public void SetPixelSelection(PixelRegion? region)
    {
        PixelSelection = region;
        StateChanged?.Invoke();
    }

    public void DeleteSelectedOrPixelSelection()
    {
        if (PixelSelection is { } px)
        {
            var scale = Document.Image.Scale > 0 ? Document.Image.Scale : 1.0;
            var hole = PixelLift.CreateHoleItem(px, Color2, scale, Document.ActiveLayerId);
            Commit(DocumentOps.AddItem(Document, hole), clearPixelSelection: true);
            return;
        }
        if (_selectedIds.Count > 0)
        {
            Commit(DocumentOps.RemoveItems(Document, _selectedIds));
            _selectedIds.Clear();
            StateChanged?.Invoke();
        }
        else if (Document.Items.Count > 0)
        {
            // Delete last drawn item if nothing is selected (Mac spec 09)
            var last = Document.Items[^1];
            if (Document.IsEditable(last))
                Commit(DocumentOps.RemoveItems(Document, new HashSet<Guid> { last.Id }));
        }
    }

    public void DuplicateSelection()
    {
        if (_selectedIds.Count == 0) return;
        var (next, newIds) = DocumentOps.DuplicateItems(Document, _selectedIds);
        Commit(next);
        SetSelection(newIds);
    }

    public void Nudge(double dx, double dy, bool altCopy)
    {
        if (PixelSelection is { } px)
        {
            LiftPixelSelection(keepHole: !altCopy, nudgeDx: dx, nudgeDy: dy);
            return;
        }
        if (_selectedIds.Count > 0)
        {
            Commit(DocumentOps.MoveItems(Document, _selectedIds, dx, dy));
        }
        else if (Document.Items.Count > 0 && Document.IsEditable(Document.Items[^1]))
        {
            Commit(DocumentOps.MoveItems(Document, new HashSet<Guid> { Document.Items[^1].Id }, dx, dy));
        }
    }

    public bool LiftPixelSelection(bool keepHole, double nudgeDx = 0, double nudgeDy = 0)
    {
        if (PixelSelection is not { } px || !CanDrawOnActiveLayer()) return false;
        var res = PixelLift.Lift(Document, px, keepHole, Color2, TransparentSelection ? Color2 : null);
        if (res is null) return false;
        var (updated, imgId) = res.Value;
        if (nudgeDx != 0 || nudgeDy != 0)
            updated = DocumentOps.MoveItems(updated, new HashSet<Guid> { imgId }, nudgeDx, nudgeDy);
        Commit(updated, clearPixelSelection: true);
        SetSelection([imgId]);
        SetTool(EditorTool.Select);
        return true;
    }

    public void CopyToClipboard()
    {
        var scale = Document.Image.Scale > 0 ? Document.Image.Scale : 1.0;
        using var composite = Renderer.Render(Document, scale);
        if (composite is null) return;

        if (PixelSelection is { } px)
        {
            using var part = PixelLift.CopyPixels(composite, scale, px);
            if (part is not null) Win32Clipboard.SetImage(part, scale);
        }
        else
        {
            Win32Clipboard.SetImage(composite, scale);
        }
    }

    public void CutPixelSelection()
    {
        if (PixelSelection is null) return;
        CopyToClipboard();
        DeleteSelectedOrPixelSelection();
    }

    public bool PasteIntoActiveLayer(SKBitmap pasted, bool enlargeCanvasIfLarger)
    {
        if (!CanDrawOnActiveLayer()) return false;
        var scale = Document.Image.Scale > 0 ? Document.Image.Scale : 1.0;
        var wPt = pasted.Width / scale;
        var hPt = pasted.Height / scale;
        var doc = Document;

        if (enlargeCanvasIfLarger && (wPt > doc.CanvasSize.Width || hPt > doc.CanvasSize.Height))
        {
            int newW = Math.Max(doc.Image.PixelWidth, pasted.Width);
            int newH = Math.Max(doc.Image.PixelHeight, pasted.Height);
            using var bigger = new SKBitmap(new SKImageInfo(newW, newH, SKColorType.Bgra8888, SKAlphaType.Premul));
            using (var c = new SKCanvas(bigger))
            {
                c.Clear(Color2.ToSKColor());
                c.DrawBitmap(doc.Image.Bitmap, 0, 0);
            }
            var newRef = new ImageRef(bigger, scale);
            doc = doc with { Image = newRef, CanvasSize = newRef.PointSize };
        }

        var x = Math.Max(0, (doc.CanvasSize.Width - wPt) / 2.0);
        var y = Math.Max(0, (doc.CanvasSize.Height - hPt) / 2.0);
        var item = new Annotation
        {
            Kind = AnnotationKind.Image,
            Frame = new RectD(x, y, wPt, hPt),
            Style = new Style(Rgba.Black, null, 0),
            Mask = new ImageRef(pasted, scale),
            LayerId = doc.ActiveLayerId
        };
        Commit(DocumentOps.AddItem(doc, item), clearPixelSelection: true);
        SetSelection([item.Id]);
        SetTool(EditorTool.Select);
        return true;
    }

    public void CropToSelection()
    {
        if (PixelSelection is not { } px) return;
        Commit(PixelLift.CropToRegion(Document, px, Color2), clearPixelSelection: true);
    }

    public bool SelectedOnlyImages =>
        _selectedIds.Count > 0 &&
        Document.Items.Where(i => _selectedIds.Contains(i.Id)).All(i => i.Kind == AnnotationKind.Image);

    public void SetZoom(double zoom)
    {
        Zoom = Math.Clamp(zoom, 0.1, 16.0);
        StateChanged?.Invoke();
    }

    public void ZoomIn() => SetZoom(Zoom * 1.25);

    /// <summary>Status-bar zoom preset menu values.</summary>
    public static IReadOnlyList<double> ZoomPresets { get; } = [0.25, 0.5, 0.75, 1.0, 1.5, 2.0, 4.0, 8.0];

    public static string FormatZoomPercent(double zoom) => $"{Math.Round(zoom * 100)}%";

    /// <summary>Zoom that fits the canvas inside the viewport, never above 100 %; 1.0 for degenerate sizes.</summary>
    public static double ComputeFitZoom(SizeD canvasSize, SizeD viewportSize)
    {
        double w = canvasSize.Width, h = canvasSize.Height, vw = viewportSize.Width, vh = viewportSize.Height;
        if (!IsPositiveFinite(w) || !IsPositiveFinite(h) || !IsPositiveFinite(vw) || !IsPositiveFinite(vh))
            return 1.0;
        return Math.Min(1.0, Math.Min(vw / w, vh / h));
    }

    private static bool IsPositiveFinite(double v) => double.IsFinite(v) && v > 0;
    public void ZoomOut() => SetZoom(Zoom / 1.25);

    private void ApplyToSelection(Func<Annotation, Annotation> mutator, bool recordUndo = true)
    {
        if (_selectedIds.Count == 0) return;
        var nextItems = Document.Items.Select(i => _selectedIds.Contains(i.Id) ? mutator(i) : i).ToList();
        var next = Document with { Items = nextItems };
        if (recordUndo) Commit(next);
        else ReplaceDocumentWithoutUndo(next);
    }

    private void PruneSelection()
    {
        _selectedIds.RemoveWhere(id =>
        {
            var item = Document.Items.FirstOrDefault(i => i.Id == id);
            return item is null || !Document.IsEditable(item);
        });
    }

    private void PushRecentColor(Rgba color)
    {
        _recentColors.RemoveAll(c => c.ToHex() == color.ToHex());
        _recentColors.Insert(0, color);
        if (_recentColors.Count > 8) _recentColors.RemoveRange(8, _recentColors.Count - 8);
        _settings.RecentColorsJson = JsonSerializer.Serialize(_recentColors.Select(c => c.ToHex()).ToList());
    }

    private void LoadRecentColors()
    {
        if (string.IsNullOrWhiteSpace(_settings.RecentColorsJson)) return;
        try
        {
            var list = JsonSerializer.Deserialize<List<string>>(_settings.RecentColorsJson);
            if (list is null) return;
            foreach (var hex in list.Take(8)) _recentColors.Add(Rgba.FromHex(hex));
        }
        catch { }
    }

    private void LoadEditorDefaults()
    {
        if (string.IsNullOrWhiteSpace(_settings.EditorDefaultsJson)) return;
        try
        {
            using var doc = JsonDocument.Parse(_settings.EditorDefaultsJson);
            var r = doc.RootElement;
            if (r.TryGetProperty("stroke", out var st) && st.GetString() is { } hex)
            {
                Color1 = Rgba.FromHex(hex);
                DefaultStyle = DefaultStyle with { Stroke = Color1 };
            }
            if (r.TryGetProperty("lineWidth", out var lw)) DefaultStyle = DefaultStyle with { LineWidth = lw.GetDouble() };
            if (r.TryGetProperty("shadow", out var sh)) DefaultStyle = DefaultStyle with { Shadow = sh.GetBoolean() };
            if (r.TryGetProperty("fontSize", out var fs)) DefaultTextStyle = DefaultTextStyle with { FontSize = fs.GetDouble() };
            if (r.TryGetProperty("fontFamily", out var ff) && ff.GetString() is { } fam) DefaultTextStyle = DefaultTextStyle with { FontFamily = fam };
        }
        catch { }
    }

    private void SaveEditorDefaults()
    {
        var obj = new
        {
            stroke = DefaultStyle.Stroke.ToHex(),
            lineWidth = DefaultStyle.LineWidth,
            shadow = DefaultStyle.Shadow,
            fontSize = DefaultTextStyle.FontSize,
            fontFamily = DefaultTextStyle.FontFamily
        };
        _settings.EditorDefaultsJson = JsonSerializer.Serialize(obj);
    }
}
