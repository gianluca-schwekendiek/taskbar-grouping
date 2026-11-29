using System;
using System.Collections;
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
    public void Refresh_ReplacesOutdatedValues_AndDropsTheInstallerCompatibilityLayer()
    {
        const string layer = "__COMPAT_LAYER";
        const string outdated = "outdated-value-from-sign-in";
        var original = Environment.GetEnvironmentVariables();
        try
        {
            Environment.SetEnvironmentVariable("PATH", outdated);
            Environment.SetEnvironmentVariable(layer, "RunAsInvoker");

            new EnvironmentRefresher().Refresh();

            Environment.GetEnvironmentVariable("PATH").Should().NotBeNullOrEmpty().And.NotBe(outdated);
            Environment.GetEnvironmentVariable(layer).Should().BeNull();
        }
        finally
        {
            // Refresh changes the whole test process, so put everything back.
            foreach (string name in Environment.GetEnvironmentVariables().Keys)
            {
                if (!original.Contains(name))
                {
                    Environment.SetEnvironmentVariable(name, null);
                }
            }

            foreach (DictionaryEntry variable in original)
            {
                Environment.SetEnvironmentVariable((string)variable.Key, (string?)variable.Value);
            }
        }
    }
}
