using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Moq;
using TaskbarFolders.Manager.Services;
using TaskbarFolders.Manager.ViewModels;
using TaskbarFolders.Shared.Configuration;
using TaskbarFolders.Shared.Models;
using Xunit;

namespace TaskbarFolders.Manager.Tests.ViewModels;

public class SettingsViewModelTests
{
    private readonly Mock<ILauncherHostService> _launcherHost = new();

    private SettingsViewModel CreateSut(
        AppSettings stored,
        bool autoStartEnabled,
        out Mock<IAppSettingsStore> storeMock,
        out Mock<IAutoStartService> autoMock,
        out Mock<IThemeService> themeMock)
    {
        storeMock = new Mock<IAppSettingsStore>();
        storeMock.Setup(s => s.LoadAsync(It.IsAny<CancellationToken>()))
                 .ReturnsAsync(stored);
        storeMock.Setup(s => s.SaveAsync(It.IsAny<AppSettings>(), It.IsAny<CancellationToken>()))
                 .Returns(Task.CompletedTask);

        autoMock = new Mock<IAutoStartService>();
        autoMock.SetupGet(a => a.IsEnabled).Returns(autoStartEnabled);

        themeMock = new Mock<IThemeService>();

        return new SettingsViewModel(
            storeMock.Object, autoMock.Object, themeMock.Object, _launcherHost.Object);
    }

    [Fact]
    public async Task LoadAsync_ProjectsStoreFields_AndReadsAutoStartFromRegistry()
    {
        var stored = new AppSettings
        {
            Theme = ThemePreference.Dark,
            AutoStart = false, // store says off
            PopupPosition = PopupPositionPreference.Above,
        };
        var sut = CreateSut(stored, autoStartEnabled: true, out _, out _, out _);

        await sut.LoadAsync();

        sut.Theme.Should().Be(ThemePreference.Dark);
        sut.PopupPosition.Should().Be(PopupPositionPreference.Above);
        sut.AutoStart.Should().BeTrue("the registry is the source of truth — wins over the stored AppSettings.AutoStart");
        sut.HasUnsavedChanges.Should().BeFalse();
    }

    [Fact]
    public async Task LoadAsync_DoesNotMarkDirty()
    {
        var sut = CreateSut(new AppSettings { Theme = ThemePreference.Dark }, autoStartEnabled: true, out _, out _, out _);

        await sut.LoadAsync();

        sut.HasUnsavedChanges.Should().BeFalse();
    }

    [Fact]
    public async Task MutatingAnyProperty_AfterLoad_SetsHasUnsavedChanges()
    {
        var sut = CreateSut(new AppSettings(), autoStartEnabled: false, out _, out _, out _);
        await sut.LoadAsync();

        sut.Theme = ThemePreference.Dark;

        sut.HasUnsavedChanges.Should().BeTrue();
    }

    [Fact]
    public async Task SaveAsync_PersistsSettings_AndReconcilesAutoStart_AndAppliesTheme()
    {
        var sut = CreateSut(new AppSettings(), autoStartEnabled: false, out var store, out var autoStart, out var theme);
        await sut.LoadAsync();
        sut.AutoStart = true;
        sut.Theme = ThemePreference.Light;

        await sut.SaveCommand.ExecuteAsync(null);

        store.Verify(s => s.SaveAsync(
            It.Is<AppSettings>(x => x.Theme == ThemePreference.Light && x.AutoStart),
            It.IsAny<CancellationToken>()), Times.Once);
        autoStart.Verify(a => a.Enable(), Times.Once);
        autoStart.Verify(a => a.Disable(), Times.Never);
        theme.Verify(t => t.SetPreference(ThemePreference.Light), Times.Once);
        sut.HasUnsavedChanges.Should().BeFalse();
    }

    [Fact]
    public async Task SaveAsync_DisablesAutoStart_WhenToggledOff()
    {
        var sut = CreateSut(
            new AppSettings { AutoStart = true },
            autoStartEnabled: true,
            out var store,
            out var autoStart,
            out _);
        await sut.LoadAsync();
        sut.AutoStart = false;

        await sut.SaveCommand.ExecuteAsync(null);

        store.Verify(s => s.SaveAsync(It.Is<AppSettings>(x => !x.AutoStart), It.IsAny<CancellationToken>()), Times.Once);
        autoStart.Verify(a => a.Disable(), Times.Once);
        autoStart.Verify(a => a.Enable(), Times.Never);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SaveAsync_StoresAndAppliesKeepLauncherRunning(bool keepRunning)
    {
        // Save builds a new AppSettings, so a value it forgets silently resets to its default.
        var sut = CreateSut(
            new AppSettings { KeepLauncherRunning = keepRunning },
            autoStartEnabled: false, out var store, out _, out _);
        await sut.LoadAsync();

        await sut.SaveCommand.ExecuteAsync(null);

        store.Verify(s => s.SaveAsync(
            It.Is<AppSettings>(x => x.KeepLauncherRunning == keepRunning), It.IsAny<CancellationToken>()), Times.Once);
        _launcherHost.Verify(h => h.ApplyAsync(keepRunning, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SaveAsync_ClearsHasUnsavedChanges()
    {
        var sut = CreateSut(new AppSettings(), autoStartEnabled: false, out _, out _, out _);
        await sut.LoadAsync();
        sut.PopupPosition = PopupPositionPreference.Above;
        sut.HasUnsavedChanges.Should().BeTrue();

        await sut.SaveCommand.ExecuteAsync(null);

        sut.HasUnsavedChanges.Should().BeFalse();
    }
}
