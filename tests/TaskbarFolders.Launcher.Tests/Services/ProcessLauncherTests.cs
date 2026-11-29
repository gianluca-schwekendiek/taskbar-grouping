using System.Threading.Tasks;
using FluentAssertions;
using TaskbarFolders.Launcher.Services;
using Xunit;

namespace TaskbarFolders.Launcher.Tests.Services;

public class ProcessLauncherTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Launch_ReturnsFalse_ForBlankPath(string? path)
    {
        var sut = new ProcessLauncher();

        var ok = await sut.LaunchAsync(path!, arguments: null);

        ok.Should().BeFalse();
    }

    [Fact]
    public async Task Launch_ReturnsFalse_ForNonexistentExecutable()
    {
        var sut = new ProcessLauncher();

        var ok = await sut.LaunchAsync("C:/this/does/not/exist-xyz.exe", arguments: null);

        ok.Should().BeFalse("Process.Start with UseShellExecute throws Win32Exception for missing files; ProcessLauncher catches it");
    }
}
