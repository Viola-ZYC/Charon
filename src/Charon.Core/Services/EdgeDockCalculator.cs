using Charon.Core.Models;

namespace Charon.Core.Services;

public readonly record struct ScreenRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Math.Max(0, Right - Left);
    public int Height => Math.Max(0, Bottom - Top);
    public int CenterX => Left + Width / 2;
    public int CenterY => Top + Height / 2;

    public bool ContainsPoint(int x, int y) =>
        x >= Left && x <= Right && y >= Top && y <= Bottom;

    public static ScreenRect FromXyWh(int x, int y, int width, int height) =>
        new(x, y, x + width, y + height);
}

public readonly record struct MonitorInfo(ScreenRect Bounds, ScreenRect WorkingArea, bool IsPrimary);

public readonly record struct DockSnapResult(DockEdge Edge, MonitorInfo Monitor, ScreenRect SnappedRect);

public readonly record struct OrbDockState(
    DockEdge Edge,
    MonitorInfo Monitor,
    ScreenRect ExpandedRect,
    ScreenRect TuckedRect);

public static class EdgeDockCalculator
{
    private const int SeamTolerancePx = 12;

    public static MonitorInfo FindContainingMonitor(ScreenRect windowRect, IReadOnlyList<MonitorInfo> monitors)
    {
        if (monitors.Count == 0)
            throw new ArgumentException("At least one monitor is required.", nameof(monitors));

        int cx = windowRect.CenterX;
        int cy = windowRect.CenterY;

        foreach (var monitor in monitors)
        {
            if (monitor.Bounds.ContainsPoint(cx, cy))
                return monitor;
        }

        // Fallback: monitor with largest intersection or nearest center
        MonitorInfo best = monitors[0];
        double bestDist = double.MaxValue;
        foreach (var monitor in monitors)
        {
            double dx = cx - monitor.Bounds.CenterX;
            double dy = cy - monitor.Bounds.CenterY;
            double dist = dx * dx + dy * dy;
            if (dist < bestDist)
            {
                bestDist = dist;
                best = monitor;
            }
        }

        return best;
    }

    public static bool IsOuterPhysicalEdge(MonitorInfo current, DockEdge edge, IReadOnlyList<MonitorInfo> allMonitors)
    {
        if (edge == DockEdge.None)
            return false;

        foreach (var other in allMonitors)
        {
            if (other.Bounds == current.Bounds)
                continue;

            switch (edge)
            {
                case DockEdge.Left:
                    // Another monitor sits immediately to the left and overlaps vertically -> shared seam
                    if (Math.Abs(other.Bounds.Right - current.Bounds.Left) <= SeamTolerancePx &&
                        RangesOverlap(other.Bounds.Top, other.Bounds.Bottom, current.Bounds.Top, current.Bounds.Bottom))
                    {
                        return false;
                    }
                    break;

                case DockEdge.Right:
                    // Another monitor sits immediately to the right and overlaps vertically -> shared seam
                    if (Math.Abs(other.Bounds.Left - current.Bounds.Right) <= SeamTolerancePx &&
                        RangesOverlap(other.Bounds.Top, other.Bounds.Bottom, current.Bounds.Top, current.Bounds.Bottom))
                    {
                        return false;
                    }
                    break;

                case DockEdge.Top:
                    // Another monitor sits immediately above and overlaps horizontally -> shared seam
                    if (Math.Abs(other.Bounds.Bottom - current.Bounds.Top) <= SeamTolerancePx &&
                        RangesOverlap(other.Bounds.Left, other.Bounds.Right, current.Bounds.Left, current.Bounds.Right))
                    {
                        return false;
                    }
                    break;
            }
        }

        return true;
    }

    public static DockSnapResult EvaluateDock(
        ScreenRect windowRect,
        IReadOnlyList<MonitorInfo> monitors,
        int snapThresholdPx = 15)
    {
        var current = FindContainingMonitor(windowRect, monitors);
        var wa = current.WorkingArea;

        var candidates = new List<(DockEdge Edge, int Distance)>(3);

        if (IsOuterPhysicalEdge(current, DockEdge.Left, monitors))
        {
            int dist = Math.Abs(windowRect.Left - wa.Left);
            if (dist <= snapThresholdPx)
                candidates.Add((DockEdge.Left, dist));
        }

        if (IsOuterPhysicalEdge(current, DockEdge.Right, monitors))
        {
            int dist = Math.Abs(windowRect.Right - wa.Right);
            if (dist <= snapThresholdPx)
                candidates.Add((DockEdge.Right, dist));
        }

        if (IsOuterPhysicalEdge(current, DockEdge.Top, monitors))
        {
            int dist = Math.Abs(windowRect.Top - wa.Top);
            if (dist <= snapThresholdPx)
                candidates.Add((DockEdge.Top, dist));
        }

        if (candidates.Count == 0)
            return new DockSnapResult(DockEdge.None, current, windowRect);

        candidates.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        var chosenEdge = candidates[0].Edge;
        var snapped = SnapToEdge(windowRect, current, chosenEdge);

        return new DockSnapResult(chosenEdge, current, snapped);
    }

    public static ScreenRect SnapToEdge(ScreenRect windowRect, MonitorInfo monitor, DockEdge edge)
    {
        var wa = monitor.WorkingArea;
        int width = Math.Min(windowRect.Width, wa.Width);
        int height = Math.Min(windowRect.Height, wa.Height);

        int clampedTop = Math.Clamp(windowRect.Top, wa.Top, Math.Max(wa.Top, wa.Bottom - height));
        int clampedLeft = Math.Clamp(windowRect.Left, wa.Left, Math.Max(wa.Left, wa.Right - width));

        return edge switch
        {
            DockEdge.Left => ScreenRect.FromXyWh(wa.Left, clampedTop, width, height),
            DockEdge.Right => ScreenRect.FromXyWh(wa.Right - width, clampedTop, width, height),
            DockEdge.Top => ScreenRect.FromXyWh(clampedLeft, wa.Top, width, height),
            _ => ScreenRect.FromXyWh(clampedLeft, clampedTop, width, height)
        };
    }

    public static ScreenRect ComputeTriggerStripRect(
        DockEdge edge,
        MonitorInfo monitor,
        ScreenRect expandedWindowRect,
        int stripThicknessPx = 4)
    {
        int thickness = Math.Max(2, stripThicknessPx);
        var wa = monitor.WorkingArea;

        int top = Math.Clamp(expandedWindowRect.Top, wa.Top, wa.Bottom);
        int bottom = Math.Clamp(expandedWindowRect.Bottom, top + 40, wa.Bottom);
        int left = Math.Clamp(expandedWindowRect.Left, wa.Left, wa.Right);
        int right = Math.Clamp(expandedWindowRect.Right, left + 60, wa.Right);

        return edge switch
        {
            DockEdge.Left => new ScreenRect(wa.Left, top, wa.Left + thickness, bottom),
            DockEdge.Right => new ScreenRect(wa.Right - thickness, top, wa.Right, bottom),
            DockEdge.Top => new ScreenRect(left, wa.Top, right, wa.Top + thickness),
            _ => new ScreenRect(wa.Right - thickness, top, wa.Right, bottom)
        };
    }

    public static ScreenRect EnsureVisibleOrDefault(
        ScreenRect? savedRect,
        int defaultWidthPx,
        int defaultHeightPx,
        IReadOnlyList<MonitorInfo> monitors,
        DockEdge preferredEdge)
    {
        var primary = monitors.FirstOrDefault(m => m.IsPrimary);
        if (primary.Bounds.Width == 0)
            primary = monitors[0];

        if (savedRect is { Width: > 100, Height: > 100 } rect)
        {
            bool anyIntersection = monitors.Any(m =>
                RangesOverlap(rect.Left, rect.Right, m.WorkingArea.Left, m.WorkingArea.Right) &&
                RangesOverlap(rect.Top, rect.Bottom, m.WorkingArea.Top, m.WorkingArea.Bottom));

            if (anyIntersection)
            {
                var mon = FindContainingMonitor(rect, monitors);
                if (preferredEdge != DockEdge.None && IsOuterPhysicalEdge(mon, preferredEdge, monitors))
                    return SnapToEdge(rect, mon, preferredEdge);

                return SnapToEdge(rect, mon, DockEdge.None);
            }
        }

        // Default: neatly positioned on primary monitor right edge, vertically centered
        var wa = primary.WorkingArea;
        int w = Math.Min(defaultWidthPx, wa.Width);
        int h = Math.Min(defaultHeightPx, wa.Height);
        int top = wa.Top + Math.Max(0, (wa.Height - h) / 2);
        var defaultRect = ScreenRect.FromXyWh(wa.Right - w, top, w, h);

        return preferredEdge != DockEdge.None && IsOuterPhysicalEdge(primary, preferredEdge, monitors)
            ? SnapToEdge(defaultRect, primary, preferredEdge)
            : defaultRect;
    }

    public static ScreenRect ComputeDefaultOrbRect(int orbSizePx, IReadOnlyList<MonitorInfo> monitors, int marginPx = 0)
    {
        var primary = monitors.FirstOrDefault(m => m.IsPrimary);
        if (primary.Bounds.Width == 0)
            primary = monitors[0];

        var wa = primary.WorkingArea;
        int size = Math.Max(32, orbSizePx);
        int top = wa.Top + Math.Max(marginPx, (wa.Height - size) / 2);

        if (IsOuterPhysicalEdge(primary, DockEdge.Right, monitors))
            return ScreenRect.FromXyWh(Math.Max(wa.Left, wa.Right - size - marginPx), top, size, size);

        if (IsOuterPhysicalEdge(primary, DockEdge.Left, monitors))
            return ScreenRect.FromXyWh(wa.Left + marginPx, top, size, size);

        return ScreenRect.FromXyWh(Math.Max(wa.Left, wa.Right - size - marginPx), top, size, size);
    }

    public static OrbDockState EvaluateOrbDock(
        ScreenRect orbRect,
        IReadOnlyList<MonitorInfo> monitors,
        int snapThresholdPx = 28,
        int visiblePeekPx = 22,
        int dockedMarginPx = 0)
    {
        var current = FindContainingMonitor(orbRect, monitors);
        var wa = current.WorkingArea;
        int size = Math.Max(32, orbRect.Width);
        int peek = Math.Clamp(visiblePeekPx, 12, size - 8);

        var clamped = ClampToWorkingArea(ScreenRect.FromXyWh(orbRect.Left, orbRect.Top, size, size), wa);
        var candidates = new List<(DockEdge Edge, int Dist)>(3);

        if (IsOuterPhysicalEdge(current, DockEdge.Left, monitors))
        {
            int dist = Math.Abs(clamped.Left - wa.Left);
            if (dist <= snapThresholdPx)
                candidates.Add((DockEdge.Left, dist));
        }

        if (IsOuterPhysicalEdge(current, DockEdge.Right, monitors))
        {
            int dist = Math.Abs(wa.Right - clamped.Right);
            if (dist <= snapThresholdPx)
                candidates.Add((DockEdge.Right, dist));
        }

        if (IsOuterPhysicalEdge(current, DockEdge.Top, monitors))
        {
            int dist = Math.Abs(clamped.Top - wa.Top);
            if (dist <= snapThresholdPx)
                candidates.Add((DockEdge.Top, dist));
        }

        if (candidates.Count == 0)
        {
            return new OrbDockState(DockEdge.None, current, clamped, clamped);
        }

        candidates.Sort((a, b) => a.Dist.CompareTo(b.Dist));
        var chosenEdge = candidates[0].Edge;
        return ComputeOrbDockForEdge(clamped, current, chosenEdge, peek, dockedMarginPx);
    }

    public static OrbDockState ComputeOrbDockForEdge(
        ScreenRect orbRect,
        MonitorInfo monitor,
        DockEdge edge,
        int visiblePeekPx = 22,
        int dockedMarginPx = 0)
    {
        var wa = monitor.WorkingArea;
        int size = Math.Max(32, orbRect.Width);
        int peek = Math.Clamp(visiblePeekPx, 12, size - 8);
        var clamped = ClampToWorkingArea(ScreenRect.FromXyWh(orbRect.Left, orbRect.Top, size, size), wa);

        return edge switch
        {
            DockEdge.Left => new OrbDockState(
                DockEdge.Left,
                monitor,
                ExpandedRect: ScreenRect.FromXyWh(wa.Left + dockedMarginPx, clamped.Top, size, size),
                TuckedRect: ScreenRect.FromXyWh(wa.Left, clamped.Top, size, size)),

            DockEdge.Right => new OrbDockState(
                DockEdge.Right,
                monitor,
                ExpandedRect: ScreenRect.FromXyWh(wa.Right - size - dockedMarginPx, clamped.Top, size, size),
                TuckedRect: ScreenRect.FromXyWh(wa.Right - size, clamped.Top, size, size)),

            DockEdge.Top => new OrbDockState(
                DockEdge.Top,
                monitor,
                ExpandedRect: ScreenRect.FromXyWh(clamped.Left, wa.Top + dockedMarginPx, size, size),
                TuckedRect: ScreenRect.FromXyWh(clamped.Left, wa.Top, size, size)),

            _ => new OrbDockState(DockEdge.None, monitor, clamped, clamped)
        };
    }

    public static ScreenRect EnsureOrbVisibleOrDefault(
        ScreenRect? savedOrbRect,
        int orbSizePx,
        IReadOnlyList<MonitorInfo> monitors)
    {
        if (savedOrbRect is { Width: > 16, Height: > 16 } rect)
        {
            bool visibleOnAny = monitors.Any(m =>
                RangesOverlap(rect.Left, rect.Right, m.WorkingArea.Left, m.WorkingArea.Right) &&
                RangesOverlap(rect.Top, rect.Bottom, m.WorkingArea.Top, m.WorkingArea.Bottom));

            if (visibleOnAny)
            {
                var mon = FindContainingMonitor(rect, monitors);
                return ClampToWorkingArea(
                    ScreenRect.FromXyWh(rect.Left, rect.Top, orbSizePx, orbSizePx),
                    mon.WorkingArea);
            }
        }

        return ComputeDefaultOrbRect(orbSizePx, monitors);
    }

    public static ScreenRect ClampToWorkingArea(ScreenRect rect, ScreenRect workingArea)
    {
        int w = Math.Min(rect.Width, workingArea.Width);
        int h = Math.Min(rect.Height, workingArea.Height);
        int left = Math.Clamp(rect.Left, workingArea.Left, Math.Max(workingArea.Left, workingArea.Right - w));
        int top = Math.Clamp(rect.Top, workingArea.Top, Math.Max(workingArea.Top, workingArea.Bottom - h));
        return ScreenRect.FromXyWh(left, top, w, h);
    }

    public static ScreenRect ComputePanelRectNearOrb(
        ScreenRect orbRect,
        int panelWidthPx,
        int panelHeightPx,
        IReadOnlyList<MonitorInfo> monitors,
        int edgeGapPx = 12)
    {
        var monitor = FindContainingMonitor(orbRect, monitors);
        var wa = monitor.WorkingArea;
        int w = Math.Min(panelWidthPx, wa.Width);
        int h = Math.Min(panelHeightPx, wa.Height);

        bool orbOnRightHalf = orbRect.CenterX >= wa.CenterX;
        int left = orbOnRightHalf
            ? orbRect.Right - w
            : orbRect.Left;

        // If orb is tucked near an edge, keep panel neatly inset or aligned cleanly inside working area
        left = Math.Clamp(left, wa.Left + edgeGapPx, Math.Max(wa.Left, wa.Right - w - edgeGapPx));
        if (wa.Width < w + edgeGapPx * 2)
            left = wa.Left;

        int top = orbRect.CenterY - h / 2;
        top = Math.Clamp(top, wa.Top + edgeGapPx, Math.Max(wa.Top, wa.Bottom - h - edgeGapPx));
        if (wa.Height < h + edgeGapPx * 2)
            top = wa.Top;

        return ScreenRect.FromXyWh(left, top, w, h);
    }

    private static bool RangesOverlap(int aStart, int aEnd, int bStart, int bEnd) =>
        Math.Min(aEnd, bEnd) > Math.Max(aStart, bStart);
}
