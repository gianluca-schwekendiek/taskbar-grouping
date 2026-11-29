using System;
using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using TaskbarFolders.Launcher.Services;
using Xunit;

namespace TaskbarFolders.Launcher.Tests.Services;

public class EnvironmentRefresherTests
{
    private static Dictionary<string, string> Variables(params (string Name, string Value)[] variables) =>
        variables.ToDictionary(v => v.Name, v => v.Value, StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void ParseEntries_KeepsEqualsSignsInValues_AndSkipsDriveEntries()
    {
        var result = EnvironmentRefresher.ParseEntries(["PATH=C:\\a;C:\\b", "OPTS=x=1", @"=C:=C:\dir", "broken"]);

        result.Should().BeEquivalentTo(Variables(("PATH", "C:\\a;C:\\b"), ("OPTS", "x=1")));
        result.Should().ContainKey("path", "Windows variable names ignore case");
    }

    [Fact]
    public void FirstRefresh_OnlySetsVariables()
    {
        // Explorer and Windows add session variables that a rebuilt environment may not
        // contain. The first refresh must not remove them.
        EnvironmentRefresher.GetChanges(null, Variables(("A", "1")))
            .Select(change => (change.Key, change.Value))
            .Should().Equal(("A", "1"));
    }

    [Fact]
    public void LaterRefresh_RemovesVariablesTheUserDeleted()
    {
        EnvironmentRefresher.GetChanges(Variables(("A", "1"), ("GONE", "x")), Variables(("a", "2")))
            .Select(change => (change.Key, change.Value))
            .Should().Equal(("a", "2"), ("GONE", null));
    }

    [Fact]
    public void Refresh_ReadsTheRealEnvironment_AndDropsTheInstallerCompatibilityLayer()
    {
        const string layer = "__COMPAT_LAYER";
        var original = Environment.GetEnvironmentVariable(layer);
        Environment.SetEnvironmentVariable(layer, "RunAsInvoker");
        try
        {
            new EnvironmentRefresher().Refresh();

            Environment.GetEnvironmentVariable(layer).Should().BeNull();
            Environment.GetEnvironmentVariable("SystemRoot").Should().NotBeNullOrEmpty();
            Environment.GetEnvironmentVariable("PATH").Should().NotBeNullOrEmpty();
        }
        finally
        {
            Environment.SetEnvironmentVariable(layer, original);
        }
    }
}
