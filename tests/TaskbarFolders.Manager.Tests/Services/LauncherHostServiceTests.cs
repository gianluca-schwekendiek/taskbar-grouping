using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using TaskbarFolders.Manager.Services;
using Xunit;

namespace TaskbarFolders.Manager.Tests.Services;

public class LauncherHostServiceTests
{
    private const string Activator = @"C:\App\Launcher\TaskbarFolders.Launcher.exe";
    private const string Host = @"C:\App\Launcher\Host\TaskbarFolders.Launcher.exe";

    private readonly Mock<ILauncherPathResolver> _resolver = new();
    private readonly Mock<IRunKey> _runKey = new();
    private readonly Mock<IProcessRunner> _runner = new();
    private ProcessStartInfo? _started;

    public LauncherHostServiceTests()
    {
        _resolver.Setup(r => r.TryResolve()).Returns(Activator);
        _resolver.Setup(r => r.TryResolveHost()).Returns(Host);
        _runner
            .Setup(r => r.RunAndWaitAsync(It.IsAny<ProcessStartInfo>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .Callback<ProcessStartInfo, TimeSpan, CancellationToken>((info, _, _) => _started = info)
            .ReturnsAsync(0);
    }

    private LauncherHostService CreateSut() => new(_resolver.Object, _runKey.Object, _runner.Object);

    [Fact]
    public async Task Enable_RegistersTheQuotedActivatorAndStartsTheHost()
    {
        await CreateSut().ApplyAsync(keepRunning: true);

        _runKey.Verify(k => k.Set("TaskbarFoldersLauncher", $"\"{Activator}\" --resident"), Times.Once);
        _started!.FileName.Should().Be(Activator);
        _started.ArgumentList.Should().Equal("--resident");
    }

    [Fact]
    public async Task Disable_RemovesTheEntryAndStopsTheHost()
    {
        await CreateSut().ApplyAsync(keepRunning: false);

        _runKey.Verify(k => k.Delete("TaskbarFoldersLauncher"), Times.Once);
        _started!.ArgumentList.Should().Equal("--stop-host");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DevelopmentTree_IsLeftAlone(bool keepRunning)
    {
        _resolver.Setup(r => r.TryResolveHost()).Returns((string?)null);

        await CreateSut().ApplyAsync(keepRunning);

        _runKey.VerifyNoOtherCalls();
        _started.Should().BeNull("a background process from bin/ would lock the next build");
    }

    [Fact]
    public async Task Failure_IsNotThrown()
    {
        _runner
            .Setup(r => r.RunAndWaitAsync(It.IsAny<ProcessStartInfo>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException());

        var act = () => CreateSut().ApplyAsync(keepRunning: true);

        await act.Should().NotThrowAsync("tiles still work without the background process");
    }
}
