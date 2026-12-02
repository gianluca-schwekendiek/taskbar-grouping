using System.Windows;
using FluentAssertions;
using TaskbarFolders.Launcher.Services;
using TaskbarFolders.Shared.Models;
using Xunit;

namespace TaskbarFolders.Launcher.Tests.Services;

/// <summary>
/// Covers <see cref="PopupPlacement.Origin"/>, the point the popup grows out of when it opens.
/// It must sit on the edge facing the taskbar and level with the click, or the open animation
/// appears to come from somewhere other than the tile that was clicked.
/// </summary>
public class TaskbarPositionHelperOriginTests
{
    private static readonly Size _popup = new(400, 300);

    [Fact]
    public void BottomTaskbar_OriginIsOnTheBottomEdgeUnderTheClick()
    {
        var placement = TaskbarPositionHelper.CalculatePlacement(
            _popup,
            new Rect(0, 1040, 1920, 40),
            TaskbarEdge.Bottom,
            new Rect(0, 0, 1920, 1040),
            PopupPositionPreference.Auto,
            new Point(960, 1060));

        placement.Origin.Should().Be(new Point(0.5, 1));
    }

    [Fact]
    public void TopTaskbar_OriginIsOnTheTopEdge()
    {
        var placement = TaskbarPositionHelper.CalculatePlacement(
            _popup,
            new Rect(0, 0, 1920, 40),
            TaskbarEdge.Top,
            new Rect(0, 40, 1920, 1040),
            PopupPositionPreference.Auto,
            new Point(960, 20));

        placement.Origin.Y.Should().Be(0);
    }

    [Fact]
    public void LeftTaskbar_OriginIsOnTheLeftEdgeLevelWithTheClick()
    {
        var placement = TaskbarPositionHelper.CalculatePlacement(
            _popup,
            new Rect(0, 0, 48, 1080),
            TaskbarEdge.Left,
            new Rect(48, 0, 1872, 1080),
            PopupPositionPreference.Auto,
            new Point(24, 540));

        placement.Origin.Should().Be(new Point(0, 0.5));
    }

    [Fact]
    public void RightTaskbar_OriginIsOnTheRightEdge()
    {
        var placement = TaskbarPositionHelper.CalculatePlacement(
            _popup,
            new Rect(1872, 0, 48, 1080),
            TaskbarEdge.Right,
            new Rect(0, 0, 1872, 1080),
            PopupPositionPreference.Auto,
            new Point(1896, 540));

        placement.Origin.X.Should().Be(1);
    }

    [Fact]
    public void ClampedPopup_OriginFollowsTheClickNotThePopupCentre()
    {
        // A tile at the far left: the popup is clamped to the screen edge, so the click is
        // no longer under its centre. The popup should still grow out of the clicked tile.
        var placement = TaskbarPositionHelper.CalculatePlacement(
            _popup,
            new Rect(0, 1040, 1920, 40),
            TaskbarEdge.Bottom,
            new Rect(0, 0, 1920, 1040),
            PopupPositionPreference.Auto,
            new Point(40, 1060));

        placement.Origin.X.Should().BeApproximately(0.1, 1e-9);
    }

    [Fact]
    public void ScaledDisplay_OriginIsUnchanged()
    {
        // Same click and taskbar at 150 %: inputs are device pixels and are converted once,
        // so the relative origin must match the 100 % case.
        var placement = TaskbarPositionHelper.CalculatePlacement(
            _popup,
            new Rect(0, 1560, 2880, 60),
            TaskbarEdge.Bottom,
            new Rect(0, 0, 2880, 1560),
            PopupPositionPreference.Auto,
            new Point(1440, 1590),
            dpiScale: 1.5);

        placement.Origin.Should().Be(new Point(0.5, 1));
    }
}
