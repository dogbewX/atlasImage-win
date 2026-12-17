using AtlasImage.Annotations;

namespace AtlasImage.EditorUI;

public enum EditorTool
{
    Select,
    Rect,
    Ellipse,
    Line,
    Arrow,
    Text,
    Bullet,
    Highlight,
    Blur,
    Pixelate,
    Crop,
    Pencil,
    Brush,
    Eraser,
    Fill,
    Eyedropper,
    PixelSelectRect,
    PixelSelectFreeform,
    Shape,
    Polygon,
    Curve
}

public static class EditorToolMeta
{
    public static string GetTitle(EditorTool tool) => tool switch
    {
        EditorTool.Select => "Select (V)",
        EditorTool.Rect => "Rectangle (R)",
        EditorTool.Ellipse => "Ellipse (E)",
        EditorTool.Line => "Line (L)",
        EditorTool.Arrow => "Arrow (A)",
        EditorTool.Text => "Text (T)",
        EditorTool.Bullet => "Bullet (N)",
        EditorTool.Highlight => "Highlight (H)",
        EditorTool.Blur => "Blur (B)",
        EditorTool.Pixelate => "Pixelate (P)",
        EditorTool.Crop => "Crop (C)",
        EditorTool.Pencil => "Pencil (D)",
        EditorTool.Brush => "Brush (K)",
        EditorTool.Eraser => "Eraser (X)",
        EditorTool.Fill => "Fill (G)",
        EditorTool.Eyedropper => "Colour Picker (I)",
        EditorTool.PixelSelectRect => "Select Pixels (M)",
        EditorTool.PixelSelectFreeform => "Free-form Select (F)",
        EditorTool.Shape => "Shapes (S)",
        EditorTool.Polygon => "Polygon (Y)",
        EditorTool.Curve => "Curve (U)",
        _ => tool.ToString()
    };

    public static string GetBrushTitle(BrushKind kind) => kind switch
    {
        BrushKind.Pencil => "Pencil",
        BrushKind.Brush => "Brush",
        BrushKind.Marker => "Marker",
        BrushKind.Calligraphy => "Calligraphy",
        BrushKind.Airbrush => "Airbrush",
        BrushKind.Eraser => "Eraser",
        _ => kind.ToString()
    };

    public static string GetShapeTitle(ShapeKind kind) => kind switch
    {
        ShapeKind.RoundedRect => "Rounded Rectangle",
        ShapeKind.Triangle => "Triangle",
        ShapeKind.RightTriangle => "Right Triangle",
        ShapeKind.Diamond => "Diamond",
        ShapeKind.Pentagon => "Pentagon",
        ShapeKind.Hexagon => "Hexagon",
        ShapeKind.Star => "Star",
        ShapeKind.Callout => "Callout",
        ShapeKind.Polygon => "Polygon",
        ShapeKind.Curve => "Curve",
        _ => kind.ToString()
    };

    public static string GetHint(EditorTool tool) => tool switch
    {
        EditorTool.Select => "Click to select · Shift+click multi-select · Alt+drag duplicates · Double-click text/bullet to edit",
        EditorTool.Rect or EditorTool.Ellipse => "Drag to draw · Hold Shift for square/circle · Right-drag uses Colour 2",
        EditorTool.Line or EditorTool.Arrow => "Drag to draw · Hold Shift to snap to 45° · Right-drag uses Colour 2",
        EditorTool.Text => "Click or drag to place text · Ctrl+Enter commits · Esc cancels",
        EditorTool.Bullet => "Click to place numbered/symbol bullet · Double-click to edit",
        EditorTool.Highlight => "Drag to highlight with multiply blend",
        EditorTool.Blur or EditorTool.Pixelate => "Drag to redact region · Adjust intensity in Inspector",
        EditorTool.Crop => "Drag crop box · Enter confirms · Esc cancels",
        EditorTool.Pencil or EditorTool.Brush => "Drag to draw · [ / ] size · Shift+drag straight line · Right-drag Colour 2",
        EditorTool.Eraser => "Drag to erase to Colour 2 · Hold Alt to erase to transparency · [ / ] size",
        EditorTool.Fill => "Click to flood-fill Colour 1 · Right-click Colour 2 · Alt+click fills globally",
        EditorTool.Eyedropper => "Click sets Colour 1 · Right-click sets Colour 2 · Returns to previous tool",
        EditorTool.PixelSelectRect => "Drag marquee (Shift=square) · Drag inside or arrow keys to lift (Alt=copy)",
        EditorTool.PixelSelectFreeform => "Drag outline · Release closes · Drag inside or arrows to lift (Alt=copy)",
        EditorTool.Shape => "Drag to draw shape · Press S to cycle gallery · Shift=regular · Right-drag swaps colours",
        EditorTool.Polygon => "Drag first edge, click to add corners (Shift=45°) · Double-click or Enter closes · Backspace undoes corner",
        EditorTool.Curve => "Drag line, then click/drag twice to bend · Enter finishes early · Esc discards",
        _ => string.Empty
    };
}

/// <summary>
/// Per-session editor view preferences shared across new editor windows until quit.
/// </summary>
public static class SessionViewPrefs
{
    public static bool ShowRulers { get; set; } = false;
    public static bool ShowGridlines { get; set; } = false;
    public static bool ShowStatusBar { get; set; } = true;
    public static bool ShowInspector { get; set; } = true;
    public static int LastNewWidth { get; set; } = 1280;
    public static int LastNewHeight { get; set; } = 720;
    public static bool LastNewRetina { get; set; } = false;
    public static readonly Dictionary<BrushKind, double> BrushSizes = new()
    {
        [BrushKind.Pencil] = 2,
        [BrushKind.Brush] = 8,
        [BrushKind.Marker] = 16,
        [BrushKind.Calligraphy] = 12,
        [BrushKind.Airbrush] = 24,
        [BrushKind.Eraser] = 16
    };
}
