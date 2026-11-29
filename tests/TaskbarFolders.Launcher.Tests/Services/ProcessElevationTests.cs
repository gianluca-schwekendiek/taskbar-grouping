using System;
using FluentAssertions;
using TaskbarFolders.Activator;
using Xunit;

namespace TaskbarFolders.Launcher.Tests.Services;

public class ProcessElevationTests
{
    [Theory]
    [InlineData(true, false, true)] // Run as administrator, or another account's admin rights
    [InlineData(true, true, false)] // UAC off, or signed in as the built-in Administrator
    [InlineData(true, null, true)] // Explorer cannot be checked
    [InlineData(null, false, true)] // this process cannot be checked
    [InlineData(null, true, true)]
    public void HasMoreRights_ComparesTheProcessWithTheShell(bool? process, bool? shell, bool expected)
    {
        ProcessElevation.HasMoreRights(process, () => shell).Should().Be(expected);
    }

    [Fact]
    public void HasMoreRights_SkipsTheShellCheckForANormalProcess()
    {
        // This runs on every click, and almost every click comes from a normal process.
        ProcessElevation.HasMoreRights(false, () => throw new InvalidOperationException("not needed"))
            .Should().BeFalse();
    }
}
