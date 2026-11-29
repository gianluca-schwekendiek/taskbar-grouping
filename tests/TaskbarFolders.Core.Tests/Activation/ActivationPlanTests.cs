using FluentAssertions;
using TaskbarFolders.Shared.Activation;
using Xunit;

namespace TaskbarFolders.Core.Tests.Activation;

public class ActivationPlanTests
{
    private static readonly string[] _groupArgs = ["--group-id", "abc-123"];

    private static ActivationPlan Create(
        string[] args, string? aumid = null, bool elevated = false, bool setupRunning = false) =>
        ActivationPlan.Create(args, aumid, elevated, setupRunning);

    [Fact]
    public void GroupIdArgument_OpensInHost()
    {
        Create(_groupArgs).Should().Be(new ActivationPlan(ActivationAction.OpenInHost, "abc-123"));
    }

    [Fact]
    public void NoArguments_UsesTheGroupFromTheAumid()
    {
        // Windows can start a pinned tile without its original arguments.
        Create([], aumid: "TaskbarFolders.Group.abc-123")
            .Should().Be(new ActivationPlan(ActivationAction.OpenInHost, "abc-123"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Some.Other.App")]
    [InlineData(@"TaskbarFolders.Group...\..\evil")]
    public void NoUsableGroup_IsRejected(string? aumid)
    {
        Create([], aumid).Action.Should().Be(ActivationAction.RejectMissingGroup);
    }

    [Fact]
    public void GroupIdThatCouldInjectArguments_IsRejected()
    {
        Create(["--group-id", "abc --pin-mode"]).Action.Should().Be(ActivationAction.RejectMissingGroup);
    }

    [Fact]
    public void ElevatedClick_NeverUsesOrCreatesAHost()
    {
        // A normal host would drop the requested rights. An elevated host would start every
        // later app of every group with administrator rights.
        Create(_groupArgs, elevated: true).Action.Should().Be(ActivationAction.OpenOnce);
        Create(["--resident"], elevated: true).Action.Should().Be(ActivationAction.Ignore);
    }

    [Fact]
    public void ResidentWithoutGroup_OnlyStartsTheHost()
    {
        Create(["--resident"]).Action.Should().Be(ActivationAction.EnsureHost);
    }

    [Fact]
    public void PinMode_IsPassedThrough()
    {
        Create(["--pin-mode", "--group-id", "abc-123"])
            .Should().Be(new ActivationPlan(ActivationAction.RunPinMode, "abc-123"));
    }

    [Fact]
    public void WhileSetupRuns_NothingStarts_ButTheHostCanBeStopped()
    {
        Create(_groupArgs, setupRunning: true).Action.Should().Be(ActivationAction.Ignore);
        Create(["--resident"], setupRunning: true).Action.Should().Be(ActivationAction.Ignore);
        Create(["--stop-host"], setupRunning: true).Action.Should().Be(
            ActivationAction.StopHost, "Setup itself relies on it to release the files");
    }
}
