using System;
using System.IO;
using FluentAssertions;
using TaskbarFolders.Core.Shortcuts;
using Xunit;

namespace TaskbarFolders.Core.Tests.Shortcuts;

/// <summary>
/// Runs the real shell32 calls. They only announce a change, so they are safe to run; what
/// they cannot show is whether the taskbar redrew, which has to be looked at on a desktop.
/// </summary>
public sealed class ShellChangeNotifierTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "TaskbarFolders.Notify." + Guid.NewGuid().ToString("N"));

    public ShellChangeNotifierTests() => Directory.CreateDirectory(_directory);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void NotifyImageChanged_DoesNotThrow_ForAnExistingOrAMissingIcon()
    {
        var existing = Path.Combine(_directory, "g.ico");
        File.WriteAllBytes(existing, [0, 0, 1, 0, 0, 0]);
        var sut = new ShellChangeNotifier();

        var act = () =>
        {
            sut.NotifyImageChanged(existing);
            sut.NotifyImageChanged(Path.Combine(_directory, "missing.ico"));
        };

        act.Should().NotThrow();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void NotifyImageChanged_RejectsABlankPath(string? path)
    {
        var act = () => new ShellChangeNotifier().NotifyImageChanged(path!);

        act.Should().Throw<ArgumentException>();
    }
}
