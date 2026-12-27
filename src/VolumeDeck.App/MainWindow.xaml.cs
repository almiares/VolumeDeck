using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using VolumeDeck.Core;
using VolumeDeck.Integrations.FxSound;

namespace VolumeDeck.App;

public partial class MainWindow : Window
{
    private bool restoring;
    private bool placementReady;
    private MixerWindowMode mode;
    private MixerWindowMode windowedMode;
    private FxSoundDialog? fxSound;
    private SettingsSession Settings => ((App)Application.Current).Settings;

    public MainWindow()
    {
        InitializeComponent();
        LocationChanged += (_, _) => RememberPlacement();
        SizeChanged += (_, _) => RememberPlacement();
        PreviewKeyDown += HandleWindowKeys;
        Deactivated += (_, _) => CancelChannelDrag();
    }

    private static readonly DependencyPropertyKey IsCompactPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsCompact), typeof(bool), typeof(MainWindow), new PropertyMetadata(false));

    public static readonly DependencyProperty IsCompactProperty = IsCompactPropertyKey.DependencyProperty;

    public bool IsCompact => (bool)GetValue(IsCompactProperty);

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        SetValue(IsCompactPropertyKey, sizeInfo.NewSize.Height < 555);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DialogUi.ApplyCaption(this);
    }

    internal void RestorePresentation(MixerPreferences preferences)
    {
        restoring = true;
        try
        {
            if (preferences.WindowMode != MixerWindowMode.FullScreen)
                ApplyPresentation(preferences);
            if (preferences.Window is not null)
                WindowPlacementService.Restore(this, preferences.Window);
            if (preferences.WindowMode == MixerWindowMode.FullScreen)
                ApplyPresentation(preferences);
        }
        finally { restoring = false; }
        placementReady = true;
        FitAfterOpening(preferences.Window);
    }

    internal void FitAfterOpening(WindowPlacement? placement = null)
    {
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (!placementReady || !IsVisible || mode == MixerWindowMode.FullScreen || WindowState != WindowState.Normal)
                return;
            restoring = true;
            try
            {
                // The first move can change DPI. Reapply the saved pixel bounds after WPF settles.
                if (placement is not null)
                    WindowPlacementService.Restore(this, placement);
                WindowPlacementService.FitWorkArea(this);
            }
            finally { restoring = false; }
            RememberPlacement();
        }, DispatcherPriority.Loaded);
    }

    internal void ApplyPresentation(MixerPreferences preferences)
    {
        Topmost = preferences.AlwaysOnTop;
        DialogUi.ApplyCaption(this);
        if (mode == preferences.WindowMode)
            return;

        var wasRestoring = restoring;
        restoring = true;
        try
        {
            var previous = mode;
            if (previous != MixerWindowMode.FullScreen)
                windowedMode = previous;
            mode = preferences.WindowMode;
            WindowStyle = mode == MixerWindowMode.Normal ? WindowStyle.SingleBorderWindow : WindowStyle.None;
            ResizeMode = mode == MixerWindowMode.FullScreen ? ResizeMode.NoResize : ResizeMode.CanResizeWithGrip;
            if (mode == MixerWindowMode.FullScreen)
                WindowPlacementService.FullScreen(this);
            else if (previous == MixerWindowMode.FullScreen && preferences.Window is not null)
                WindowPlacementService.Restore(this, preferences.Window);
        }
        finally { restoring = wasRestoring; }
    }

    internal void RememberPlacement()
    {
        if (!placementReady || restoring || mode == MixerWindowMode.FullScreen || !IsVisible)
            return;
        var document = Settings.Document;
        var placement = WindowPlacementService.Capture(this, document.Preferences.Window);
        if (placement != document.Preferences.Window)
            Settings.Update(document with { Preferences = document.Preferences with { Window = placement } }, notify: false);
    }

    private void HandleWindowKeys(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && draggedChannel is not null)
        {
            CancelChannelDrag();
            e.Handled = true;
            return;
        }
        if (e.Key != Key.F11 && (e.Key != Key.Escape || mode != MixerWindowMode.FullScreen))
            return;
        var document = Settings.Document;
        Settings.Update(document with { Preferences = document.Preferences with
        {
            WindowMode = mode == MixerWindowMode.FullScreen ? windowedMode : MixerWindowMode.FullScreen
        } });
        e.Handled = true;
    }

    private void DragWindow(object sender, MouseButtonEventArgs e)
    {
        if (mode == MixerWindowMode.Borderless && e.LeftButton == MouseButtonState.Pressed)
            DragMove();
    }

    private void OpenPreferences(object sender, RoutedEventArgs e) => new PreferencesDialog(this, Settings).ShowDialog();

    private void OpenProfiles(object sender, RoutedEventArgs e) =>
        new ProfilesDialog(this, Settings, ((MixerViewModel)DataContext).Profiles).ShowDialog();

    private void OpenFxSound(object sender, RoutedEventArgs e)
    {
        if (fxSound is null)
        {
            fxSound = new FxSoundDialog(this, new FxSoundCli());
            fxSound.Closed += (_, _) => fxSound = null;
            fxSound.Show();
        }
        if (fxSound?.WindowState == WindowState.Minimized)
            fxSound.WindowState = WindowState.Normal;
        fxSound?.Activate();
    }

    private void WindowLoaded(object sender, RoutedEventArgs e) => UpdateMeterVisibility();
    private void WindowStateChanged(object? sender, EventArgs e)
    {
        UpdateMeterVisibility();
        if (WindowState == WindowState.Normal)
            FitAfterOpening();
        else
            RememberPlacement();
    }
    private void WindowVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => UpdateMeterVisibility();

    private void UpdateMeterVisibility()
    {
        if (!IsVisible || WindowState == WindowState.Minimized)
            CancelChannelDrag();
        if (DataContext is MixerViewModel mixer)
            mixer.SetMetersVisible(IsVisible && WindowState != WindowState.Minimized);
    }

    private void ScrollPositionChanged(object sender, ScrollChangedEventArgs e)
    {
        ScrollLeftButton.IsEnabled = ChannelScroll.HorizontalOffset > 0.5;
        ScrollRightButton.IsEnabled = ChannelScroll.HorizontalOffset < ChannelScroll.ScrollableWidth - 0.5;
    }

    private void ScrollLeft(object sender, RoutedEventArgs e) => ScrollBy(-1);
    private void ScrollRight(object sender, RoutedEventArgs e) => ScrollBy(1);

    private void ScrollBy(int direction) => ChannelScroll.ScrollToHorizontalOffset(
        ChannelScroll.HorizontalOffset + direction * Math.Max(154, ChannelScroll.ViewportWidth - ((MixerViewModel)DataContext).ChannelWidth));

    private void ScrollMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var scroller = (ScrollViewer)sender;
        if (scroller.ScrollableWidth <= 0)
            return;
        scroller.ScrollToHorizontalOffset(scroller.HorizontalOffset - e.Delta * 0.75);
        e.Handled = true;
    }

    private void ChannelKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is FrameworkElement element)
            element.BringIntoView();
    }

    private void HiddenScrollSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (DataContext is MixerViewModel mixer && e.NewSize.Width > 0)
            mixer.SetHiddenChannelWidth(e.NewSize.Width - 12);
    }

}
