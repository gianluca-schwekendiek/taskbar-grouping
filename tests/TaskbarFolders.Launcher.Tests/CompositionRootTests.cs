using System;
using System.IO;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TaskbarFolders.Core.Icons;
using TaskbarFolders.Core.Shortcuts;
using TaskbarFolders.Launcher;
using TaskbarFolders.Launcher.Services;
using TaskbarFolders.Shared.Configuration;
using Xunit;

namespace TaskbarFolders.Launcher.Tests;

/// <summary>
/// Smoke-validates the Launcher's DI graph. Same role as the Manager equivalent — catches
/// misregistrations at build time rather than at first run on a user's machine.
/// </summary>
public sealed class CompositionRootTests : IDisposable
{
    private readonly string _tempBase;
    private readonly AppDataPathProvider _paths;

    public CompositionRootTests()
    {
        _tempBase = Path.Combine(Path.GetTempPath(), "TaskbarFolders.LauncherComp." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempBase);

        _paths = new AppDataPathProvider(_tempBase);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempBase))
        {
            Directory.Delete(_tempBase, recursive: true);
        }
        GC.SuppressFinalize(this);
    }

    private ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTaskbarFoldersLauncher(_paths);
        var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateOnBuild = true,
            ValidateScopes = true,
        });

        return provider;
    }

    [Theory]
    [InlineData(typeof(IGroupConfigStore))]
    [InlineData(typeof(IAppSettingsStore))]
    [InlineData(typeof(IIconExtractor))]
    [InlineData(typeof(IIconCache))]
    [InlineData(typeof(IProcessLauncher))]
    [InlineData(typeof(PopupPresenter))]
    [InlineData(typeof(EnvironmentRefresher))]
    [InlineData(typeof(TaskbarPinRunner))]
    [InlineData(typeof(PinVerifier))]
    [InlineData(typeof(IShortcutReader))]
    [InlineData(typeof(IAppDataPathProvider))]
    public void EveryRegisteredService_Resolves(Type serviceType)
    {
        using var provider = BuildProvider();

        var instance = provider.GetRequiredService(serviceType);

        instance.Should().NotBeNull();
    }

    [Fact]
    public void AppDataPathProvider_ResolvesToInstancePassedToExtension()
    {
        using var provider = BuildProvider();

        var resolved = provider.GetRequiredService<IAppDataPathProvider>();

        resolved.Should().BeSameAs(_paths);
        resolved.AppDataRoot.Should().StartWith(_tempBase);
    }

    [Fact]
    public void ValidateOnBuild_PassesForLauncherGraph()
    {
        var act = BuildProvider;
        act.Should().NotThrow();
    }
}
