using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using TaskbarFolders.Launcher.Services;
using TaskbarFolders.Launcher.ViewModels;
using TaskbarFolders.Shared.Configuration;
using TaskbarFolders.Shared.Models;

namespace TaskbarFolders.Launcher.Views;

/// <summary>
/// Popup window displayed when a taskbar group is clicked. Reads the user's popup-position
/// preference from the injected <see cref="AppSettings"/>, places itself anchored on the
/// cursor position at click time, and dismisses on focus loss. It paints fully opaque on its
/// first frame; the open animation only scales, so it never delays when the popup can be used.
/// </summary>
/// <remarks>
/// v0.3+: chrome is fully transparent — no acrylic backdrop, no border, no shadow. The
/// previous TryEnableAcrylic path was removed; only the per-tile hover highlight is visible.
/// <see cref="AppSettings"/> is injected directly rather than re-loaded via
/// <see cref="IAppSettingsStore"/>; App.OnStartup loads once and registers the instance as a
/// singleton.
/// Animations follow Windows' "Animation effects" setting, read once per popup. With it off,
/// the popup opens and closes at once and the tiles do not move.
/// </remarks>
public partial class PopupWindow : Window
{
    /// <summary>Tile width + height in DIPs. Mirrors the Image width in the data template.</summary>
    private const int TilePx = 96;

    /// <summary>Outer padding on the popup Border in DIPs.</summary>
    private const int PaddingPx = 12;

    /// <summary>
    /// Scale the popup opens from and closes to. Close to 1 on purpose: the popup is fully
    /// drawn and clickable on its first frame, and only settles into place afterwards.
    /// </summary>
    private const double CollapsedScale = 0.97;

    private static readonly Duration _openDuration = new(TimeSpan.FromMilliseconds(120));

    /// <summary>Shorter than opening: someone who closes the popup is already done with it.</summary>
    private static readonly Duration _closeDuration = new(TimeSpan.FromMilliseconds(100));

    /// <summary>
    /// Interval of the never-activated fallback timer. Long enough that a user who is
    /// mousing towards the popup is not interrupted, short enough that a popup Windows
    /// refused to activate cannot linger as an orphaned Topmost window.
    /// </summary>
    private static readonly TimeSpan _activationFallbackInterval = TimeSpan.FromSeconds(3);

    private readonly PopupViewModel _viewModel;
    private readonly ITaskbarPositionHelper _positionHelper;
    private readonly AppSettings _settings;
    private readonly bool _animate;
    private DispatcherTimer? _activationFallbackTimer;
    private bool _wasActivated;
    private bool _isClosing;
    private bool _isFadingOut;

    /// <summary>Initializes a new instance of the <see cref="PopupWindow"/> class.</summary>
    public PopupWindow(
        PopupViewModel viewModel,
        ITaskbarPositionHelper positionHelper,
        AppSettings settings)
        : this(viewModel, positionHelper, settings, SystemParameters.ClientAreaAnimation)
    {
    }

    /// <summary>Initializes a new instance with animations explicitly on or off.</summary>
    /// <param name="viewModel">Group to show.</param>
    /// <param name="positionHelper">Computes where the popup goes.</param>
    /// <param name="settings">User settings for this click.</param>
    /// <param name="animate">
    /// Whether to animate opening, closing and the tiles. The public constructor passes
    /// Windows' "Animation effects" setting; tests pass a fixed value.
    /// </param>
    internal PopupWindow(
        PopupViewModel viewModel,
        ITaskbarPositionHelper positionHelper,
        AppSettings settings,
        bool animate)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(positionHelper);
        ArgumentNullException.ThrowIfNull(settings);

        InitializeComponent();
        _viewModel = viewModel;
        _positionHelper = positionHelper;
        _settings = settings;
        _animate = animate;
        DataContext = viewModel;

        if (!animate)
        {
            // Before any tile exists, so no tile is ever built with the animated template.
            Resources["TileTemplate"] = Resources["StaticTileTemplate"];
        }

        _viewModel.LaunchSucceeded += OnLaunchSucceeded;
        // LastError toggles the docked strip after open; height must grow/shrink with it
        // or the strip clips the fixed 96 px tiles (issue #24).
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        Activated += OnActivated;
        Closed += OnClosed;
        SourceInitialized += OnSourceInitialized;
    }

    /// <summary>Gets a value indicating whether this popup animates.</summary>
    internal bool IsAnimated => _animate;

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        ApplySizeAndPlacement();

        // Before the first frame, so that frame already shows the start of the animation.
        // Starts at 97 % and fully opaque: nothing waits for it to finish.
        if (_animate)
        {
            AnimateChromeScale(CollapsedScale, 1.0, _openDuration, EasingMode.EaseOut);
        }

        // Never-activated fallback: dismiss-on-focus-loss relies on Deactivated, which can
        // only fire after the window has been activated once. When Windows denies the
        // activation (foreground-lock, background spawn) the popup would otherwise linger
        // as an orphaned Topmost window forever. Re-arms while the pointer is over the
        // popup so a user interacting with a never-activated popup is not interrupted;
        // OnActivated disarms it on the normal path.
        _activationFallbackTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = _activationFallbackInterval,
        };
        _activationFallbackTimer.Tick += (_, _) =>
        {
            if (_wasActivated || IsMouseOver)
            {
                return;
            }

            _activationFallbackTimer?.Stop();
            Dismiss();
        };
        _activationFallbackTimer.Start();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PopupViewModel.LastError))
        {
            return;
        }

        ApplySizeAndPlacement();
    }

    /// <summary>
    /// Sets Width from the column count and Height from what the chrome actually wants,
    /// then recomputes taskbar-aware placement.
    /// </summary>
    private void ApplySizeAndPlacement()
    {
        // Explicit Width + Height skip the SizeToContent measure pass that pre-v0.4 added
        // ~5-10 ms before placement could be computed. Empty / unavailable groups fall
        // back to MinHeight, keeping the banner-only layout centred.
        var cols = Math.Max(_viewModel.Columns, 1);
        Width = Math.Clamp(cols * TilePx + 2 * PaddingPx, MinWidth, MaxWidth);

        // Height comes from measuring ChromeRoot rather than adding up tile rows, because
        // the error strip docks Bottom in a fill-last DockPanel: at a grid-only height it
        // takes its space out of the fixed 96 px tiles and clips the last row (issue #24).
        // ChromeRoot's DesiredSize already carries the grid, its padding and whatever the
        // LastError binding has currently made of the strip, so nothing here needs to know
        // the strip exists.
        //
        // Measuring the strip on its own instead would mean writing Visibility to force it
        // visible for the measure pass — and a local value on a OneWay-bound property
        // discards the binding for good. ClearValue then removes only the local value, not
        // the expression, and Visibility falls back to its default, which is Visible. The
        // strip would survive as an empty red bar and clip the tiles again on the next
        // click, when LaunchApp clears LastError.
        //
        // UpdateTarget rather than an assignment: this runs from LastError's PropertyChanged,
        // and the strip's own binding is not guaranteed to have been notified first, so the
        // measure below could otherwise see the previous visibility. Pushing the source value
        // through the existing expression is deterministic and leaves the binding in place.
        ErrorStrip.GetBindingExpression(VisibilityProperty)?.UpdateTarget();

        // Measure short-circuits when the element is measure-valid and the constraint is
        // unchanged, which is exactly the case on a repeat pass — invalidate so DesiredSize
        // reflects the strip's current state rather than the previous one.
        UpdateLayout();
        ChromeRoot.InvalidateMeasure();
        ChromeRoot.Measure(new Size(Width, double.PositiveInfinity));
        Height = Math.Clamp(ChromeRoot.DesiredSize.Height, MinHeight, MaxHeight);

        // Second pass so hit-test / DesiredSize match the new explicit size before placement.
        UpdateLayout();

        var placement = _positionHelper.ComputePlacement(new Size(Width, Height), _settings.PopupPosition);
        Left = placement.Left;
        Top = placement.Top;
        ChromeRoot.RenderTransformOrigin = placement.Origin;
    }

    /// <summary>
    /// Scales <c>ChromeRoot</c>, never the window: <see cref="Window"/> throws for any
    /// non-identity <see cref="UIElement.RenderTransform"/>.
    /// </summary>
    private void AnimateChromeScale(double? from, double to, Duration duration, EasingMode easing)
    {
        var animation = new DoubleAnimation(to, duration)
        {
            From = from,
            EasingFunction = new CubicEase { EasingMode = easing },
        };
        animation.Freeze();

        ChromeScale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        ChromeScale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    /// <inheritdoc/>
    protected override void OnClosing(CancelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        base.OnClosing(e);
        _isClosing = !e.Cancel;
    }

    /// <summary>
    /// Closes the popup unless it is already closing. Destroying an active window raises
    /// <see cref="Window.Deactivated"/> from inside <see cref="Window.Close"/>, and a second
    /// <c>Close()</c> there throws. Every successful launch used to end with exit code 4
    /// because of it, so all dismissal paths must go through here.
    /// </summary>
    /// <remarks>
    /// When animated, the popup first fades out and only then closes. It stops taking clicks
    /// as soon as the fade starts, so a second click cannot launch another app, and further
    /// calls during the fade do nothing.
    /// </remarks>
    internal void Dismiss()
    {
        if (_isClosing || _isFadingOut)
        {
            return;
        }

        if (!_animate || !IsVisible)
        {
            Close();
            return;
        }

        _isFadingOut = true;
        ChromeRoot.IsHitTestVisible = false;

        var fade = new DoubleAnimation(0.0, _closeDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
        };

        // The window may have been closed another way while fading; Close() would then throw.
        fade.Completed += (_, _) =>
        {
            if (!_isClosing)
            {
                Close();
            }
        };

        AnimateChromeScale(null, CollapsedScale, _closeDuration, EasingMode.EaseIn);
        ChromeRoot.BeginAnimation(OpacityProperty, fade);
    }

    internal void OnActivated(object? sender, EventArgs e)
    {
        _wasActivated = true;
        _activationFallbackTimer?.Stop();
        _activationFallbackTimer = null;
    }

    internal void OnDeactivated(object? sender, EventArgs e)
    {
        // Only dismiss after the window has genuinely held activation once. A spurious
        // deactivation before first activation would otherwise close the popup before
        // the user ever saw it.
        if (_wasActivated)
        {
            Dismiss();
        }
    }

    private void OnLaunchSucceeded(object? sender, EventArgs e) => Dismiss();

    private void OnClosed(object? sender, EventArgs e)
    {
        // Cancel any in-flight icon-load tasks so post-close task completions cannot
        // mutate the now-detached view model.
        _viewModel.CancelIconLoad();
        _activationFallbackTimer?.Stop();
        _activationFallbackTimer = null;
        _viewModel.LaunchSucceeded -= OnLaunchSucceeded;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        Activated -= OnActivated;
        Closed -= OnClosed;
        SourceInitialized -= OnSourceInitialized;
    }
}
