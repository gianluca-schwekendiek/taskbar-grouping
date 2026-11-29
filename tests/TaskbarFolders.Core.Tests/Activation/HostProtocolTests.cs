using System;
using System.IO;
using System.Text;
using FluentAssertions;
using TaskbarFolders.Shared.Activation;
using Xunit;

namespace TaskbarFolders.Core.Tests.Activation;

public class HostProtocolTests
{
    [Fact]
    public void EncodeThenDecode_RoundTrips()
    {
        var payload = HostProtocol.Encode("abc-123");

        HostProtocol.TryDecode(HostProtocol.OpenGroupMessage, payload, out var groupId).Should().BeTrue();
        groupId.Should().Be("abc-123");
    }

    [Fact]
    public void Encode_RejectsAnInvalidId()
    {
        var act = () => HostProtocol.Encode(@"..\evil");

        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(@"..\evil")]
    [InlineData("a b")]
    [InlineData("")]
    public void Decode_RejectsInvalidIds(string value)
    {
        // Any process on the desktop can send this message.
        HostProtocol.TryDecode(HostProtocol.OpenGroupMessage, Encoding.UTF8.GetBytes(value), out _)
            .Should().BeFalse();
    }

    [Fact]
    public void Decode_RejectsAnotherVersionAndOversizedPayloads()
    {
        HostProtocol.TryDecode(HostProtocol.OpenGroupMessage + 1, HostProtocol.Encode("abc"), out _)
            .Should().BeFalse();
        HostProtocol.TryDecode(
            HostProtocol.OpenGroupMessage, new byte[HostProtocol.MaxPayloadBytes + 1], out _)
            .Should().BeFalse();
    }

    [Fact]
    public void Endpoint_IsStableAndIgnoresCase()
    {
        // Both executables work it out on their own and must get the same result.
        HostEndpoint.For(@"C:\Apps\Host\x.exe").Should().Be(HostEndpoint.For(@"c:\apps\other\..\host\X.EXE"));
        HostEndpoint.For(@"C:\Apps\Host\x.exe").WindowTitle
            .Should().MatchRegex("^TaskbarFolders\\.LauncherHost\\.[0-9A-F]{16}$");
    }

    [Fact]
    public void Endpoint_DiffersBetweenInstalledAndPortableCopies()
    {
        HostEndpoint.For(@"C:\Program Files\TaskbarFolders\Launcher\Host\x.exe")
            .Should().NotBe(HostEndpoint.For(@"D:\Portable\Launcher\Host\x.exe"));
    }

    [Fact]
    public void HostPath_IsBesideTheActivator()
    {
        HostEndpoint.GetHostPath(@"C:\App\Launcher\")
            .Should().Be(Path.Combine(@"C:\App\Launcher", "Host", "TaskbarFolders.Launcher.exe"));
    }
}
