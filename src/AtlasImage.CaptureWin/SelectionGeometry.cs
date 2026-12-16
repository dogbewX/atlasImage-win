using AtlasImage.Core;
using Avalonia.Input;

namespace AtlasImage.CaptureWin;

public enum ResizeHandle
{
    None,
    TopLeft, Top, TopRight,
    Left, Right,
    BottomLeft, Bottom, BottomRight,
    Inside
}

/// <summary>
/// Pure selection overlay geometry (rubber band, square constrain, Space move, 8 resize handles, loupe placement).
/// </summary>
public static class SelectionGeometry
{
    public const double MinSelectionSize = 2.0;
    public const double HandleHitRadius = 8.0;

    public static RectD MakeDragRect(PointD anchor, PointD current, bool constrainSquare)
    {
        var dx = current.X - anchor.X;
        var dy = current.Y - anchor.Y;
        if (constrainSquare)
        {
            var side = Math.Max(Math.Abs(dx), Math.Abs(dy));
            dx = dx < 0 ? -side : side;
            dy = dy < 0 ? -side : side;
        }
        return RectD.Spanning(anchor, new PointD(anchor.X + dx, anchor.Y + dy));
    }

    public static RectD Clamp(RectD rect, RectD bounds)
    {
        var r = rect.Standardized();
        var x = Math.Clamp(r.X, bounds.Left, Math.Max(bounds.Left, bounds.Right - r.Width));
        var y = Math.Clamp(r.Y, bounds.Top, Math.Max(bounds.Top, bounds.Bottom - r.Height));
        var w = Math.Min(r.Width, bounds.Right - x);
        var h = Math.Min(r.Height, bounds.Bottom - y);
        return new RectD(x, y, Math.Max(0, w), Math.Max(0, h));
    }

    public static (ResizeHandle Handle, PointD Position)[] GetHandlePoints(RectD rect)
    {
        var r = rect.Standardized();
        var mx = r.X + r.Width / 2;
        var my = r.Y + r.Height / 2;
        return
        [
            (ResizeHandle.TopLeft, new PointD(r.Left, r.Top)),
            (ResizeHandle.Top, new PointD(mx, r.Top)),
            (ResizeHandle.TopRight, new PointD(r.Right, r.Top)),
            (ResizeHandle.Left, new PointD(r.Left, my)),
            (ResizeHandle.Right, new PointD(r.Right, my)),
            (ResizeHandle.BottomLeft, new PointD(r.Left, r.Bottom)),
            (ResizeHandle.Bottom, new PointD(mx, r.Bottom)),
            (ResizeHandle.BottomRight, new PointD(r.Right, r.Bottom)),
        ];
    }

    public static ResizeHandle HitTest(RectD rect, PointD point)
    {
        var r = rect.Standardized();
        if (r.Width < MinSelectionSize || r.Height < MinSelectionSize)
            return ResizeHandle.None;

        foreach (var (handle, pos) in GetHandlePoints(r))
        {
            if (Math.Abs(point.X - pos.X) <= HandleHitRadius && Math.Abs(point.Y - pos.Y) <= HandleHitRadius)
                return handle;
        }
        return r.Contains(point) ? ResizeHandle.Inside : ResizeHandle.None;
    }

    /// <summary>Moves the rect by delta without resizing, then clamps it inside bounds (which may have negative origin).</summary>
    public static RectD MoveClamped(RectD original, PointD delta, RectD bounds) =>
        Clamp(ApplyHandleDrag(original, ResizeHandle.Inside, delta, false), bounds);

    public static StandardCursorType CursorForHit(ResizeHandle hit) => hit switch
    {
        ResizeHandle.TopLeft => StandardCursorType.TopLeftCorner,
        ResizeHandle.BottomRight => StandardCursorType.BottomRightCorner,
        ResizeHandle.TopRight => StandardCursorType.TopRightCorner,
        ResizeHandle.BottomLeft => StandardCursorType.BottomLeftCorner,
        ResizeHandle.Top or ResizeHandle.Bottom => StandardCursorType.SizeNorthSouth,
        ResizeHandle.Left or ResizeHandle.Right => StandardCursorType.SizeWestEast,
        ResizeHandle.Inside => StandardCursorType.SizeAll,
        _ => StandardCursorType.Cross,
    };

    public static RectD ApplyHandleDrag(RectD original, ResizeHandle handle, PointD delta, bool constrainSquare)
    {
        var r = original.Standardized();
        double l = r.Left, t = r.Top, ri = r.Right, b = r.Bottom;

        switch (handle)
        {
            case ResizeHandle.Inside:
                return new RectD(l + delta.X, t + delta.Y, r.Width, r.Height);
            case ResizeHandle.TopLeft: l += delta.X; t += delta.Y; break;
            case ResizeHandle.Top: t += delta.Y; break;
            case ResizeHandle.TopRight: ri += delta.X; t += delta.Y; break;
            case ResizeHandle.Left: l += delta.X; break;
            case ResizeHandle.Right: ri += delta.X; break;
            case ResizeHandle.BottomLeft: l += delta.X; b += delta.Y; break;
            case ResizeHandle.Bottom: b += delta.Y; break;
            case ResizeHandle.BottomRight: ri += delta.X; b += delta.Y; break;
            default: return r;
        }

        var result = RectD.Spanning(new PointD(l, t), new PointD(ri, b));
        if (constrainSquare && handle is ResizeHandle.TopLeft or ResizeHandle.TopRight or ResizeHandle.BottomLeft or ResizeHandle.BottomRight)
        {
            var side = Math.Max(result.Width, result.Height);
            var anchorX = handle is ResizeHandle.TopLeft or ResizeHandle.BottomLeft ? r.Right : r.Left;
            var anchorY = handle is ResizeHandle.TopLeft or ResizeHandle.TopRight ? r.Bottom : r.Top;
            var dirX = handle is ResizeHandle.TopLeft or ResizeHandle.BottomLeft ? -1 : 1;
            var dirY = handle is ResizeHandle.TopLeft or ResizeHandle.TopRight ? -1 : 1;
            result = RectD.Spanning(new PointD(anchorX, anchorY), new PointD(anchorX + dirX * side, anchorY + dirY * side));
        }

        return result;
    }

    /// <summary>
    /// Computes circular magnifier loupe origin near the pointer, flipping to stay inside screenBounds.
    /// </summary>
    public static PointD PlaceLoupe(PointD cursor, double loupeDiameter, double readoutHeight, RectD screenBounds)
    {
        const double offset = 24;
        var totalH = loupeDiameter + readoutHeight + 8;
        var x = cursor.X + offset;
        var y = cursor.Y + offset;

        if (x + loupeDiameter > screenBounds.Right - 8)
            x = cursor.X - offset - loupeDiameter;
        if (y + totalH > screenBounds.Bottom - 8)
            y = cursor.Y - offset - totalH;

        x = Math.Clamp(x, screenBounds.Left + 8, Math.Max(screenBounds.Left + 8, screenBounds.Right - loupeDiameter - 8));
        y = Math.Clamp(y, screenBounds.Top + 8, Math.Max(screenBounds.Top + 8, screenBounds.Bottom - totalH - 8));
        return new PointD(x, y);
    }

    public static IReadOnlyList<CapturableWindow> WindowsAt(PointD point, IReadOnlyList<CapturableWindow> zOrderedWindows)
    {
        var hits = new List<CapturableWindow>();
        foreach (var w in zOrderedWindows)
        {
            if (w.Frame.Contains(point))
                hits.Add(w);
        }
        return hits;
    }
}
