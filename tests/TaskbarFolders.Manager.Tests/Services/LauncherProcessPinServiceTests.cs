using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using TaskbarFolders.Core.Shortcuts;
using TaskbarFolders.Manager.Services;
using Xunit;

namespace TaskbarFolders.Manager.Tests.Services;

public class LauncherProcessPinServiceTests
{
    private static (LauncherProcessPinService sut, Mock<ILauncherPathResolver> resolver, Mock<IProcessRunner> runner)
        CreateSut(string? launcherPath = @"C:\fake\Launcher.exe")
    {
        var (sut, resolver, runner, _) = CreateSutWithNotifier(launcherPath);
        return (sut, resolver, runner);
    }

    private static (LauncherProcessPinService sut, Mock<ILauncherPathResolver> resolver, Mock<IProcessRunner> runner, Mock<IShellChangeNotifier> notifier)
        CreateSutWithNotifier(string? launcherPath = @"C:\fake\Launcher.exe")
    {
        var resolver = new Mock<ILauncherPathResolver>();
        resolver.Setup(r => r.TryResolve()).Returns(launcherPath);

        var runner = new Mock<IProcessRunner>();
        var notifier = new Mock<IShellChangeNotifier>();

        var sut = new LauncherProcessPinService(resolver.Object, runner.Object, notifier.Object);
        return (sut, resolver, runner, notifier);
    }

    /// <summary>
    /// A freshly pinned tile shows the pinning executable's missing icon, a blank page, until
    /// the Shell is told that the launcher executables changed. Only after a real pin.
    /// </summary>
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(2, 0)]
    [InlineData(3, 0)]
    [InlineData(5, 0)]
    public async Task PinAsync_RefreshesTheLauncherImages_OnlyAfterASuccessfulPin(int exitCode, int expected)
    {
        var (sut, resolver, runner, notifier) = CreateSutWithNotifier(@"C:\app\Launcher\TaskbarFolders.Launcher.exe");
        resolver.Setup(r => r.TryResolveHost()).Returns(@"C:\app\Launcher\Host\TaskbarFolders.Launcher.exe");
        runner.Setup(r => r.RunAndWaitAsync(It.IsAny<ProcessStartInfo>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
              .ReturnsAsync(exitCode);

        await sut.PinAsync("g");

        notifier.Verify(n => n.NotifyImageChanged(@"C:\app\Launcher\Host\TaskbarFolders.Launcher.exe"), Times.Exactly(expected));
        notifier.Verify(n => n.NotifyImageChanged(@"C:\app\Launcher\TaskbarFolders.Launcher.exe"), Times.Exactly(expected));
    }

    [Fact]
    public async Task PinAsync_ReturnsError_WhenLauncherCannotBeResolved()
    {
        var (sut, _, runner) = CreateSut(launcherPath: null);

        var result = await sut.PinAsync("g");

        result.Should().Be(PinResult.Error);
        runner.Verify(r => r.RunAndWaitAsync(It.IsAny<ProcessStartInfo>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task PinAsync_StartsTheWpfLauncherDirectly_WhenThereIsAnActivator()
    {
        var (sut, resolver, runner) = CreateSut();
        resolver.Setup(r => r.TryResolveHost()).Returns(@"C:\fake\Host\Launcher.exe");

        await sut.PinAsync("g");

        runner.Verify(r => r.RunAndWaitAsync(
            It.Is<ProcessStartInfo>(info => info.FileName == @"C:\fake\Host\Launcher.exe"),
            It.IsAny<TimeSpan>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(0, PinResult.Success)]
    [InlineData(1, PinResult.UserDenied)]
    [InlineData(2, PinResult.Unsupported)]
    [InlineData(3, PinResult.Error)]
    [InlineData(5, PinResult.NotVerified)]
    [InlineData(42, PinResult.Error)]
    public async Task PinAsync_MapsLauncherExitCodeToPinResult(int exitCode, PinResult expected)
    {
        var (sut, _, runner) = CreateSut();
        runner.Setup(r => r.RunAndWaitAsync(It.IsAny<ProcessStartInfo>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
              .ReturnsAsync(exitCode);

        var result = await sut.PinAsync("g");

        result.Should().Be(expected);
    }

    [Fact]
    public async Task PinAsync_SpawnsLauncherWith_PinModeAndGroupIdArgs()
    {
        var (sut, _, runner) = CreateSut();
        ProcessStartInfo? captured = null;
        runner.Setup(r => r.RunAndWaitAsync(It.IsAny<ProcessStartInfo>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
              .Callback<ProcessStartInfo, TimeSpan, CancellationToken>((psi, _, _) => captured = psi)
              .ReturnsAsync(0);

        await sut.PinAsync("group-xyz");

        captured.Should().NotBeNull();
        captured!.FileName.Should().Be(@"C:\fake\Launcher.exe");
        captured.ArgumentList.Should().Contain("--pin-mode");
        captured.ArgumentList.Should().Contain("--group-id");
        captured.ArgumentList.Should().Contain("group-xyz");
        captured.UseShellExecute.Should().BeFalse("UseShellExecute must be false so ExitCode is observable");
    }

    [Fact]
    public async Task PinAsync_ReturnsError_WhenRunnerTimesOut()
    {
        var (sut, _, runner) = CreateSut();
        runner.Setup(r => r.RunAndWaitAsync(It.IsAny<ProcessStartInfo>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
              .ThrowsAsync(new TimeoutException("simulated timeout"));

        var result = await sut.PinAsync("g");

        result.Should().Be(PinResult.Error);
    }

    [Fact]
    public async Task PinAsync_ReturnsError_OnUnexpectedException()
    {
        var (sut, _, runner) = CreateSut();
        runner.Setup(r => r.RunAndWaitAsync(It.IsAny<ProcessStartInfo>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
              .ThrowsAsync(new InvalidOperationException("simulated process start failure"));

        var result = await sut.PinAsync("g");

        result.Should().Be(PinResult.Error);
    }

    [Fact]
    public async Task PinAsync_RejectsBlankGroupId()
    {
        var (sut, _, _) = CreateSut();

        var act = async () => await sut.PinAsync("");

        await act.Should().ThrowAsync<ArgumentException>();
    }
}
