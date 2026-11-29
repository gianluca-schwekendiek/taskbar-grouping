using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
/// Covers the colour the app-name labels under the popup's tiles actually render in.
/// </summary>
/// <remarks>
/// This needs the real XAML tree, because the failure is WPF dependency-property precedence:
/// the foreground set on ChromeRoot reaches the labels by inheritance only, and the tiles in
/// between are Buttons, whose built-in theme style sets Foreground itself and so cuts the
/// inheritance off. Checking the dictionaries or the XAML text cannot see that — every key
/// was defined and referenced while the labels rendered in the system control text colour.
///
/// WPF objects require an STA thread, so each test body is marshalled onto a short-lived one.
/// The window is shown because an ItemsControl only realises its tiles in a real layout pass.
/// </remarks>
public sealed class PopupWindowLabelTests
{
    private const int AppCount = 3;

    [Theory]
    [InlineData("Light")]
    [InlineData("Dark")]
    public void TileLabels_UseTheThemeForeground(string theme)
    {
        var (expected, actual) = OnStaThread(() =>
        {
            var window = CreatePopup();
            try
            {
                // The app merges the theme into Application.Resources. A test host has no
                // Application, so the same compiled dictionary goes onto the window instead.
                var dictionary = new ResourceDictionary
                {
                    Source = new Uri($"/TaskbarFolders.Launcher;component/Themes/{theme}.xaml", UriKind.Relative),
                };
                window.Resources.MergedDictionaries.Add(dictionary);

                // ShowActivated=false is load-bearing: an activated popup gets a Deactivated
                // during teardown, OnDeactivated then closes a closing window, and the
                // exception escapes a WndProc and kills the test host.
                window.ShowActivated = false;
                window.Show();

                return (
                    ColorOf((Brush)dictionary["ForegroundDefault"]),
                    TileLabels(window).Select(label => ColorOf(label.Foreground)).ToArray());
            }
            finally
            {
                window.Close();
            }
        });

        actual.Should().HaveCount(AppCount, "every tile has exactly one label");
        actual.Should().AllBeEquivalentTo(
            expected,
            "the halo behind each label is picked for the theme foreground; any other colour "
            + "can match the halo and make the label unreadable, as black on black did in Dark");
    }

    private static Color ColorOf(Brush brush) => ((SolidColorBrush)brush).Color;

    private static IEnumerable<TextBlock> TileLabels(DependencyObject root) =>
        Descendants(root).OfType<Button>().SelectMany(tile => Descendants(tile).OfType<TextBlock>());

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

    private static PopupWindow CreatePopup()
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

        return new PopupWindow(
            viewModel,
            positionHelper.Object,
            new AppSettings { EnableAnimations = false });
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
