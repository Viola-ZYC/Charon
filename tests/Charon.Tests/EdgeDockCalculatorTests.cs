using Charon.Core.Models;
using Charon.Core.Services;
using Xunit;

namespace Charon.Tests;

public class EdgeDockCalculatorTests
{
    private static readonly MonitorInfo Primary1080P = new(
        Bounds: new ScreenRect(0, 0, 1920, 1080),
        WorkingArea: new ScreenRect(0, 0, 1920, 1040),
        IsPrimary: true);

    private static readonly MonitorInfo SecondaryRight1080P = new(
        Bounds: new ScreenRect(1920, 0, 3840, 1080),
        WorkingArea: new ScreenRect(1920, 0, 3840, 1040),
        IsPrimary: false);

    private static readonly MonitorInfo SecondaryAbove = new(
        Bounds: new ScreenRect(0, -1080, 1920, 0),
        WorkingArea: new ScreenRect(0, -1080, 1920, 0),
        IsPrimary: false);

    [Fact]
    public void SingleMonitor_SnapsToOuterRightEdgeWithinThreshold()
    {
        var window = ScreenRect.FromXyWh(1545, 200, 368, 600); // Right = 1913 (7px from 1920)
        var result = EdgeDockCalculator.EvaluateDock(window, [Primary1080P], snapThresholdPx: 15);

        Assert.Equal(DockEdge.Right, result.Edge);
        Assert.Equal(1920, result.SnappedRect.Right);
        Assert.Equal(368, result.SnappedRect.Width);
    }

    [Fact]
    public void SingleMonitor_DoesNotSnapWhenBeyondThreshold()
    {
        var window = ScreenRect.FromXyWh(1400, 200, 368, 600); // Right = 1768
        var result = EdgeDockCalculator.EvaluateDock(window, [Primary1080P], snapThresholdPx: 15);

        Assert.Equal(DockEdge.None, result.Edge);
    }

    [Fact]
    public void DualHorizontalMonitors_NeverSnapsToSharedSeam()
    {
        var monitors = new[] { Primary1080P, SecondaryRight1080P };

        // Window right edge touches primary's right edge (which is the shared seam at X=1920)
        var nearPrimaryRightSeam = ScreenRect.FromXyWh(1548, 200, 368, 600); // Right = 1916
        var res1 = EdgeDockCalculator.EvaluateDock(nearPrimaryRightSeam, monitors, snapThresholdPx: 15);
        Assert.Equal(DockEdge.None, res1.Edge);

        // Window left edge touches secondary's left edge (also shared seam at X=1920)
        var nearSecondaryLeftSeam = ScreenRect.FromXyWh(1925, 200, 368, 600);
        var res2 = EdgeDockCalculator.EvaluateDock(nearSecondaryLeftSeam, monitors, snapThresholdPx: 15);
        Assert.Equal(DockEdge.None, res2.Edge);

        // Outer physical edges (Left of Primary at X=0, Right of Secondary at X=3840) STILL snap!
        var nearOuterLeft = ScreenRect.FromXyWh(8, 200, 368, 600);
        Assert.Equal(DockEdge.Left, EdgeDockCalculator.EvaluateDock(nearOuterLeft, monitors, 15).Edge);

        var nearOuterRight = ScreenRect.FromXyWh(3465, 200, 368, 600); // Right = 3833
        Assert.Equal(DockEdge.Right, EdgeDockCalculator.EvaluateDock(nearOuterRight, monitors, 15).Edge);
    }

    [Fact]
    public void DualVerticalMonitors_AvoidsTopSeamOnLowerMonitor()
    {
        var monitors = new[] { Primary1080P, SecondaryAbove };

        // Top of Primary (Y=0) is a shared seam with SecondaryAbove
        var nearSeamTop = ScreenRect.FromXyWh(400, 5, 368, 600);
        Assert.Equal(DockEdge.None, EdgeDockCalculator.EvaluateDock(nearSeamTop, monitors, 15).Edge);

        // Top of SecondaryAbove (Y=-1080) is an outer physical edge -> should snap
        var nearOuterTop = ScreenRect.FromXyWh(400, -1072, 368, 600);
        Assert.Equal(DockEdge.Top, EdgeDockCalculator.EvaluateDock(nearOuterTop, monitors, 15).Edge);
    }

    [Fact]
    public void ComputeTriggerStripRect_ProducesExactThicknessOnDockedEdge()
    {
        var expanded = ScreenRect.FromXyWh(1552, 220, 368, 600);
        var strip = EdgeDockCalculator.ComputeTriggerStripRect(DockEdge.Right, Primary1080P, expanded, stripThicknessPx: 4);

        Assert.Equal(1916, strip.Left);
        Assert.Equal(1920, strip.Right);
        Assert.Equal(4, strip.Width);
        Assert.Equal(220, strip.Top);
        Assert.Equal(820, strip.Bottom);
    }

    [Fact]
    public void EnsureVisibleOrDefault_RecoversDisconnectedMonitorBounds()
    {
        // Saved on a secondary monitor that is no longer attached
        var offscreen = ScreenRect.FromXyWh(2500, 200, 368, 600);
        var recovered = EdgeDockCalculator.EnsureVisibleOrDefault(offscreen, 368, 640, [Primary1080P], DockEdge.Right);

        Assert.Equal(1920, recovered.Right);
        Assert.True(recovered.Left >= 0 && recovered.Top >= 0);
    }

    [Fact]
    public void ComputeDefaultOrbRect_PlacesOrbNeatlyOnPrimaryRightMiddle()
    {
        var orb = EdgeDockCalculator.ComputeDefaultOrbRect(52, [Primary1080P], marginPx: 22);

        Assert.Equal(52, orb.Width);
        Assert.Equal(52, orb.Height);
        Assert.Equal(1920 - 52 - 22, orb.Left);
        Assert.InRange(orb.Top, 400, 600);
    }

    [Fact]
    public void EnsureOrbVisibleOrDefault_RecoversWhenSavedMonitorDisconnected()
    {
        var offscreenOrb = ScreenRect.FromXyWh(2600, 300, 52, 52);
        var recovered = EdgeDockCalculator.EnsureOrbVisibleOrDefault(offscreenOrb, 52, [Primary1080P]);

        Assert.True(recovered.Left >= 0 && recovered.Right <= 1920);
        Assert.True(recovered.Top >= 0 && recovered.Bottom <= 1040);
    }

    [Fact]
    public void ComputePanelRectNearOrb_AlignsAndClampsInsideWorkingArea()
    {
        // Orb tucked in bottom-right corner -> panel stays strictly inside WorkingArea
        var bottomRightOrb = ScreenRect.FromXyWh(1860, 980, 52, 52);
        var panel = EdgeDockCalculator.ComputePanelRectNearOrb(bottomRightOrb, 368, 640, [Primary1080P], edgeGapPx: 12);

        Assert.True(panel.Right <= 1920 - 12);
        Assert.True(panel.Bottom <= 1040 - 12);
        Assert.Equal(368, panel.Width);
        Assert.Equal(640, panel.Height);

        // Orb on left side -> panel opens aligned to the left side
        var leftOrb = ScreenRect.FromXyWh(24, 300, 52, 52);
        var leftPanel = EdgeDockCalculator.ComputePanelRectNearOrb(leftOrb, 368, 640, [Primary1080P], edgeGapPx: 12);
        Assert.Equal(24, leftPanel.Left);
    }

    [Fact]
    public void EvaluateOrbDock_DocksFlushToOuterEdge_AndAvoidsDualMonitorSeam()
    {
        var monitors = new[] { Primary1080P, SecondaryRight1080P };

        // Near outer left edge of Primary -> snaps Left flush to X=0
        var nearOuterLeft = ScreenRect.FromXyWh(10, 400, 56, 56);
        var leftState = EdgeDockCalculator.EvaluateOrbDock(nearOuterLeft, monitors, snapThresholdPx: 28, visiblePeekPx: 22, dockedMarginPx: 0);
        Assert.Equal(DockEdge.Left, leftState.Edge);
        Assert.Equal(0, leftState.ExpandedRect.Left);
        Assert.Equal(0, leftState.TuckedRect.Left);

        // Near shared seam (Primary Right at X=1920) -> does NOT dock
        var nearSeam = ScreenRect.FromXyWh(1860, 400, 56, 56);
        var seamState = EdgeDockCalculator.EvaluateOrbDock(nearSeam, monitors, snapThresholdPx: 28, visiblePeekPx: 22, dockedMarginPx: 0);
        Assert.Equal(DockEdge.None, seamState.Edge);
        Assert.Equal(seamState.ExpandedRect, seamState.TuckedRect);

        // Near outer right edge of Secondary (X=3840) -> snaps Right flush to X=3840
        var nearOuterRight = ScreenRect.FromXyWh(3775, 400, 56, 56);
        var rightState = EdgeDockCalculator.EvaluateOrbDock(nearOuterRight, monitors, snapThresholdPx: 28, visiblePeekPx: 22, dockedMarginPx: 0);
        Assert.Equal(DockEdge.Right, rightState.Edge);
        Assert.Equal(3840, rightState.ExpandedRect.Right);
        Assert.Equal(3840, rightState.TuckedRect.Right);
    }
}
