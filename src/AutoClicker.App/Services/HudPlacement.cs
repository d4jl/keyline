namespace AutoClicker.App.Services;

/// <summary>A screen rectangle in device-independent pixels (DIPs).</summary>
public readonly record struct HudScreenRect(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;

    public double Bottom => Top + Height;

    public bool ContainsPoint(double x, double y) =>
        Width > 0 && Height > 0 && x >= Left && x < Right && y >= Top && y < Bottom;
}

/// <summary>
/// Pure placement math for the mini HUD. Window.Left/Top/Width/Height, the saved AppSettings.MiniHudLeft/Top
/// values and SystemParameters.VirtualScreen*/WorkArea are all device-independent pixels, so restoring,
/// dragging, snapping and compact/expanded resizing share one coordinate space.
/// </summary>
public static class HudPlacement
{
    /// <summary>Gap from the primary work area's top-right corner on first show (DIPs).</summary>
    public const double DefaultMargin = 16;

    /// <summary>Distance from a virtual-screen edge at which the HUD snaps to that edge (DIPs).</summary>
    public const double SnapThreshold = 48;

    /// <summary>
    /// Resolves where the HUD should appear: the remembered position when it still lies on the current virtual
    /// screen (clamped so the whole window is visible), otherwise the top-right of the primary work area.
    /// </summary>
    public static (double Left, double Top) ResolveInitialPosition(
        double? savedLeft,
        double? savedTop,
        double width,
        double height,
        HudScreenRect virtualScreen,
        HudScreenRect primaryWorkArea,
        double margin = DefaultMargin)
    {
        if (IsRestorable(savedLeft, savedTop, virtualScreen))
        {
            return Clamp(savedLeft!.Value, savedTop!.Value, width, height, virtualScreen);
        }

        return TopRightOf(primaryWorkArea, width, height, margin);
    }

    /// <summary>True when a saved top-left point is finite and still falls inside the current virtual screen.</summary>
    public static bool IsRestorable(double? savedLeft, double? savedTop, HudScreenRect virtualScreen)
    {
        if (savedLeft is not double left || savedTop is not double top)
        {
            return false;
        }

        if (!double.IsFinite(left) || !double.IsFinite(top))
        {
            return false;
        }

        if (virtualScreen.Width <= 0 || virtualScreen.Height <= 0)
        {
            return false;
        }

        return virtualScreen.ContainsPoint(left, top);
    }

    /// <summary>Top-right corner of a work area with a margin, kept inside the work area when it is smaller than the HUD.</summary>
    public static (double Left, double Top) TopRightOf(HudScreenRect workArea, double width, double height, double margin = DefaultMargin)
    {
        if (workArea.Width <= 0 || workArea.Height <= 0)
        {
            return (margin, margin);
        }

        var left = Math.Max(workArea.Left, workArea.Right - width - margin);
        var top = Math.Max(workArea.Top, workArea.Top + margin);
        return (left, top);
    }

    /// <summary>Clamps the window rectangle so the whole HUD stays inside <paramref name="bounds"/>.</summary>
    public static (double Left, double Top) Clamp(double left, double top, double width, double height, HudScreenRect bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return (left, top);
        }

        if (!double.IsFinite(left))
        {
            left = bounds.Left;
        }

        if (!double.IsFinite(top))
        {
            top = bounds.Top;
        }

        var maxLeft = bounds.Right - width;
        var maxTop = bounds.Bottom - height;

        // When the window is wider/taller than the bounds, pin its top-left to the bounds' top-left.
        left = maxLeft <= bounds.Left ? bounds.Left : Math.Clamp(left, bounds.Left, maxLeft);
        top = maxTop <= bounds.Top ? bounds.Top : Math.Clamp(top, bounds.Top, maxTop);
        return (left, top);
    }

    /// <summary>
    /// Final position after a drag: clamps the HUD on-screen, then snaps any edge within
    /// <paramref name="threshold"/> of the matching virtual-screen edge (left, right, top, bottom).
    /// </summary>
    public static (double Left, double Top) SnapAndClamp(
        double left,
        double top,
        double width,
        double height,
        HudScreenRect bounds,
        double threshold = SnapThreshold)
    {
        (left, top) = Clamp(left, top, width, height, bounds);
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return (left, top);
        }

        threshold = Math.Max(0, threshold);

        if (left - bounds.Left <= threshold)
        {
            left = bounds.Left;
        }
        else if (bounds.Right - (left + width) <= threshold)
        {
            left = bounds.Right - width;
        }

        if (top - bounds.Top <= threshold)
        {
            top = bounds.Top;
        }
        else if (bounds.Bottom - (top + height) <= threshold)
        {
            top = bounds.Bottom - height;
        }

        return Clamp(left, top, width, height, bounds);
    }

    /// <summary>
    /// New top-left after the HUD's size changes (compact/expanded toggle). Edges near the virtual screen
    /// (within <paramref name="anchorThreshold"/> of the old size) stay fixed — e.g. a right-snapped HUD keeps
    /// its right edge. Otherwise the HUD resizes around its center. The result is always clamped on-screen.
    /// </summary>
    public static (double Left, double Top) RepositionForResize(
        double left,
        double top,
        double oldWidth,
        double oldHeight,
        double newWidth,
        double newHeight,
        HudScreenRect bounds,
        double anchorThreshold = SnapThreshold)
    {
        var oldRight = left + oldWidth;
        var oldBottom = top + oldHeight;
        double newLeft;
        double newTop;

        if (bounds.Width > 0)
        {
            var nearLeft = Math.Abs(left - bounds.Left) <= anchorThreshold;
            var nearRight = Math.Abs(bounds.Right - oldRight) <= anchorThreshold;
            if (nearRight && !nearLeft)
            {
                newLeft = oldRight - newWidth;
            }
            else if (nearLeft)
            {
                newLeft = left;
            }
            else
            {
                newLeft = left + ((oldWidth - newWidth) / 2.0);
            }
        }
        else
        {
            newLeft = left + ((oldWidth - newWidth) / 2.0);
        }

        if (bounds.Height > 0)
        {
            var nearTop = Math.Abs(top - bounds.Top) <= anchorThreshold;
            var nearBottom = Math.Abs(bounds.Bottom - oldBottom) <= anchorThreshold;
            if (nearBottom && !nearTop)
            {
                newTop = oldBottom - newHeight;
            }
            else if (nearTop)
            {
                newTop = top;
            }
            else
            {
                newTop = top + ((oldHeight - newHeight) / 2.0);
            }
        }
        else
        {
            newTop = top + ((oldHeight - newHeight) / 2.0);
        }

        return Clamp(newLeft, newTop, newWidth, newHeight, bounds);
    }
}
