using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FluentAssertions;
using Moq;
using TaskbarFolders.Core.Icons;
using TaskbarFolders.Launcher.Configuration;
using TaskbarFolders.Launcher.Services;
using TaskbarFolders.Launcher.ViewModels;
using TaskbarFolders.Launcher.Views;
using TaskbarFolders.Shared.Configuration;
using TaskbarFolders.Shared.Models;
using Xunit;

namespace TaskbarFolders.Launcher.Tests.Views;

/// <summary>
/// Covers the popup's animations: which tile template is used, that closing fades out without
/// letting a second click through, and that every tile storyboard reaches its targets.
/// </summary>
/// <remarks>
/// This needs real WPF: a storyboard in a control template resolves its target names and
/// property paths only when it runs, so a typo compiles and then throws on the first hover.
/// Each test body runs on its own STA thread. Windows are shown far off-screen and never
/// activated: an activated popup gets a Deactivated during teardown, and closing a closing
/// window from there kills the test host.
/// </remarks>
public sealed class PopupWindowMotionTests
{
    private const int AppCount = 3;

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void Tiles_UseTheTemplateForTheAnimationSetting(bool animate, bool expectStoryboards)
    {
        var hasStoryboards = OnStaThread(() => WithShownPopup(animate, window =>
            Tiles(window).Select(tile => Storyboards(tile.Template).Any()).Distinct().ToArray()));

        hasStoryboards.Should().Equal(
            [expectStoryboards],
            "with Windows' animation effects off the tiles must not move, and with them on they must");
    }

    [Fact]
    public void DeactivationWhenTheFadeCloses_DoesNotCloseTwice()
    {
        // The animated counterpart of PopupWindowSizingTests.DeactivationDuringClose: here
        // Close() comes from the fade's Completed handler, and the deactivation it causes
        // must not close the window a second time.
        var (reentered, closed) = OnStaThread(() =>
        {
            var window = CreatePopup(animate: true);
            var wasClosed = false;
            var deactivatedWhileClosing = false;
            window.Closed += (_, _) => wasClosed = true;
            window.ShowActivated = false;
            window.Show();
            window.OnActivated(window, EventArgs.Empty);
            window.IsVisibleChanged += (_, _) =>
            {
                deactivatedWhileClosing = true;
                window.OnDeactivated(window, EventArgs.Empty);
            };

            window.Dismiss();
            PumpUntil(() => wasClosed, TimeSpan.FromSeconds(5));
            return (deactivatedWhileClosing, wasClosed);
        });

        reentered.Should().BeTrue("the test must actually reach the re-entrant path");
        closed.Should().BeTrue();
    }

    [Fact]
    public void Dismiss_WithoutAnimation_ClosesAtOnce()
    {
        var closed = OnStaThread(() =>
        {
            var window = CreatePopup(animate: false);
            var wasClosed = false;
            window.Closed += (_, _) => wasClosed = true;
            window.ShowActivated = false;
            window.Show();

            window.Dismiss();
            return wasClosed;
        });

        closed.Should().BeTrue();
    }

    [Fact]
    public void Dismiss_WithAnimation_StopsClicksThenClosesAfterTheFade()
    {
        var (openRightAfter, takesClicksDuringFade, closedEventually) = OnStaThread(() =>
        {
            var window = CreatePopup(animate: true);
            var wasClosed = false;
            window.Closed += (_, _) => wasClosed = true;
            window.ShowActivated = false;
            window.Show();

            try
            {
                window.Dismiss();
                var open = !wasClosed;
                var chrome = (FrameworkElement)window.FindName("ChromeRoot");
                var hitTest = chrome.IsHitTestVisible;

                // A second dismissal while fading, as a Deactivated would cause, is a no-op.
                window.Dismiss();

                PumpUntil(() => wasClosed, TimeSpan.FromSeconds(5));
                return (open, hitTest, wasClosed);
            }
            finally
            {
                if (!wasClosed)
                {
                    window.Close();
                }
            }
        });

        openRightAfter.Should().BeTrue("the popup fades out before it closes");
        takesClicksDuringFade.Should().BeFalse("a click during the fade must not launch another app");
        closedEventually.Should().BeTrue("the fade's completion closes the window");
    }

    [Fact]
    public void Close_DuringTheFade_DoesNotThrowWhenTheFadeEnds()
    {
        var closedOnce = OnStaThread(() =>
        {
            var window = CreatePopup(animate: true);
            var closedCount = 0;
            window.Closed += (_, _) => closedCount++;
            window.ShowActivated = false;
            window.Show();

            window.Dismiss();
            window.Close();

            // Gives the fade time to finish; its Completed handler must see the window is gone.
            var until = Stopwatch.StartNew();
            PumpUntil(() => until.Elapsed > TimeSpan.FromMilliseconds(400), TimeSpan.FromSeconds(2));
            return closedCount;
        });

        closedOnce.Should().Be(1);
    }

    [Fact]
    public void HoverStoryboards_LiftTheIconAndFadeTheHighlight_ThenRestoreThem()
    {
        var (entered, left) = OnStaThread(() => WithShownPopup(animate: true, window =>
        {
            var tile = Tiles(window).First();
            var hover = TriggerFor(tile.Template, UIElement.IsMouseOverProperty);

            return (
                RunToEnd(tile, hover.EnterActions, () => HoverState(tile)),
                RunToEnd(tile, hover.ExitActions, () => HoverState(tile)));
        }));

        entered.Fill.Should().Be(1, "the highlight fades in fully");
        entered.Scale.Should().BeGreaterThan(1, "the icon grows on hover");
        entered.Offset.Should().BeLessThan(0, "the icon lifts towards the top of the tile");
        left.Should().Be((0.0, 1.0, 0.0), "leaving the tile restores it exactly");
    }

    [Fact]
    public void PressStoryboards_ShrinkTheTile_ThenRestoreIt()
    {
        var (pressed, released) = OnStaThread(() => WithShownPopup(animate: true, window =>
        {
            var tile = Tiles(window).First();
            var press = TriggerFor(tile.Template, ButtonBase.IsPressedProperty);

            return (
                RunToEnd(tile, press.EnterActions, () => PressScale(tile)),
                RunToEnd(tile, press.ExitActions, () => PressScale(tile)));
        }));

        pressed.Should().BeLessThan(1, "the tile dips while pressed");
        released.Should().Be(1, "the overshoot settles back at full size");
    }

    private static IEnumerable<Storyboard> Storyboards(ControlTemplate template) =>
        template.Triggers
            .OfType<Trigger>()
            .SelectMany(trigger => trigger.EnterActions.Concat(trigger.ExitActions))
            .OfType<BeginStoryboard>()
            .Select(begin => begin.Storyboard);

    private static Trigger TriggerFor(ControlTemplate template, DependencyProperty property) =>
        template.Triggers.OfType<Trigger>().Single(trigger => trigger.Property == property);

    /// <summary>
    /// Runs a trigger's storyboards to their end and reads the result. Begin throws if a
    /// target name or property path does not resolve; the values only update on the next
    /// render tick, hence the pump.
    /// </summary>
    private static T RunToEnd<T>(Button tile, TriggerActionCollection actions, Func<T> read)
    {
        foreach (var storyboard in actions.OfType<BeginStoryboard>().Select(begin => begin.Storyboard))
        {
            storyboard.Begin(tile, tile.Template, isControllable: true);
            storyboard.SkipToFill(tile);
        }

        var watch = Stopwatch.StartNew();
        PumpUntil(() => watch.Elapsed > TimeSpan.FromMilliseconds(100), TimeSpan.FromSeconds(2));
        return read();
    }

    private static (double Fill, double Scale, double Offset) HoverState(Button tile)
    {
        var content = (UIElement)tile.Template.FindName("Content", tile);
        var group = (TransformGroup)content.RenderTransform;
        return (
            ((UIElement)tile.Template.FindName("HoverFill", tile)).Opacity,
            ((ScaleTransform)group.Children[0]).ScaleX,
            ((TranslateTransform)group.Children[1]).Y);
    }

    private static double PressScale(Button tile) =>
        ((ScaleTransform)((UIElement)tile.Template.FindName("Root", tile)).RenderTransform).ScaleX;

    private static T WithShownPopup<T>(bool animate, Func<PopupWindow, T> body)
    {
        var window = CreatePopup(animate);
        try
        {
            window.ShowActivated = false;
            window.Show();
            window.UpdateLayout();
            return body(window);
        }
        finally
        {
            window.Close();
        }
    }

    private static IEnumerable<Button> Tiles(DependencyObject root) => Descendants(root).OfType<Button>();

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;

            foreach (var descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }

    /// <summary>Runs the dispatcher, which drives the animation clock, until done or timed out.</summary>
    private static void PumpUntil(Func<bool> done, TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        while (!done() && watch.Elapsed < timeout)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Background, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
            timer.Start();
            Dispatcher.PushFrame(frame);
            timer.Stop();
        }
    }

    private static PopupWindow CreatePopup(bool animate)
    {
        var config = new GroupConfig { Id = "g1", GroupName = "Tools", Columns = AppCount };
        for (var i = 0; i < AppCount; i++)
        {
            config.Apps.Add(new AppEntry { Name = $"App {i + 1}", Path = $@"C:\does\not\exist\app{i + 1}.exe" });
        }

        var store = new Mock<IGroupConfigStore>();
        store.Setup(s => s.LoadAsync("g1", It.IsAny<CancellationToken>())).ReturnsAsync(config);

        var extractor = new Mock<IIconExtractor>();
        extractor.Setup(e => e.ExtractIcon(It.IsAny<string>(), It.IsAny<int>())).Returns((BitmapSource?)null);

        var viewModel = new PopupViewModel(
            store.Object,
            extractor.Object,
            Mock.Of<IIconCache>(),
            Mock.Of<IProcessLauncher>(),
            new LauncherOptions("g1"));
        viewModel.LoadAsync().GetAwaiter().GetResult();

        // Far off any real desktop, so the test does not flash a window at whoever runs it.
        var positionHelper = new Mock<ITaskbarPositionHelper>();
        positionHelper
            .Setup(h => h.ComputePlacement(It.IsAny<Size>(), It.IsAny<PopupPositionPreference>()))
            .Returns(new PopupPlacement(-32000, -32000));

        return new PopupWindow(viewModel, positionHelper.Object, new AppSettings(), animate);
    }

    private static T OnStaThread<T>(Func<T> body)
    {
        T result = default!;
        Exception? failure = null;

        var thread = new Thread(() =>
        {
            try
            {
                result = body();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            throw new InvalidOperationException("STA test body failed.", failure);
        }

        return result;
    }
}
