using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using VolumeDeck.Audio.Windows;
using VolumeDeck.Core;
using VolumeDeck.Infrastructure;

namespace VolumeDeck.App;

public partial class App : Application
{
    private Task<WindowsAudioMixer>? startup;
    private MixerViewModel? mixer;
    private MainWindow? window;
    private TrayIcon? tray;
    private OpenWindowsCatalog? openWindows;
    private Mutex? instance;
    private EventWaitHandle? showRequest;
    private RegisteredWaitHandle? showListener;
    private bool ownsInstance;
    private bool exiting;
    private bool realClose;
    private (LanguageChoice Language, MixerTheme Theme, MixerWindowMode Mode, bool Topmost, bool Tray, CloseBehavior Close)? desktopPreferences;

    internal SettingsSession Settings { get; private set; } = null!;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VolumeDeck", "settings.json");
        var instanceName = @"Local\VolumeDeck";
#if DEBUG
        if (Environment.GetEnvironmentVariable("VOLUMEDECK_TEST_SETTINGS") is { Length: > 0 } testFile)
        {
            file = Path.GetFullPath(testFile);
            instanceName += ".Test";
        }
#endif
        showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, instanceName + ".Show");
        instance = new Mutex(initiallyOwned: true, instanceName + ".Instance", out ownsInstance);
        if (!ownsInstance)
        {
            showRequest.Set();
            Shutdown();
            return;
        }

        var store = new JsonSettingsStore(file);
        var saved = await store.LoadAsync();
        Settings = new SettingsSession(store, saved, Dispatcher);
        AppResources.Apply(saved.Document.Preferences);
        Settings.Changed += ApplyDesktopPreferences;

        window = new MainWindow();
        mixer = new MixerViewModel(Dispatcher, Settings);
        Settings.SaveFailed += () => mixer.ReportError("SettingsSaveError");
        window.DataContext = mixer;
        openWindows = new OpenWindowsCatalog(() => window.IsVisible && window.WindowState != WindowState.Minimized);
        openWindows.Changed += mixer.UpdateOpenApplications;
        window.Activated += (_, _) => openWindows.Refresh();
        window.Closing += WindowClosing;
        MainWindow = window;
        tray = new TrayIcon(ShowMixer, HideMixer, ExitMixer);
        showListener = ThreadPool.RegisterWaitForSingleObject(showRequest, (_, _) =>
            Dispatcher.BeginInvoke(ShowMixer), null, Timeout.Infinite, executeOnlyOnce: false);
        window.Show();
        openWindows.Refresh();
        window.RestorePresentation(saved.Document.Preferences);
        ApplyDesktopPreferences();
        if (saved.Status != SettingsLoadStatus.Loaded)
            mixer.ReportError(saved.Status switch
            {
                SettingsLoadStatus.Recovered => "SettingsRecovered",
                SettingsLoadStatus.UnsupportedVersion => "SettingsNewer",
                _ => "SettingsUnreadable"
            });
        try
        {
            startup = WindowsAudioMixer.StartAsync();
            var engine = await startup;
            if (!exiting)
                await mixer.ConnectAsync(engine, engine, engine);
        }
        catch (Exception error)
        {
            Trace.TraceWarning("Core Audio startup failed ({0:X8}).", error.HResult);
            if (!exiting)
                mixer.ReportError("StartupError");
        }
    }

    private void ApplyDesktopPreferences()
    {
        var preferences = Settings.Document.Preferences;
        var next = (preferences.Language, preferences.Theme, preferences.WindowMode, preferences.AlwaysOnTop,
            preferences.ShowTrayIcon, preferences.CloseBehavior);
        if (desktopPreferences == next)
            return;
        desktopPreferences = next;
        AppResources.Apply(preferences);
        window?.ApplyPresentation(preferences);
        UpdateTrayVisibility();
    }

    private void UpdateTrayVisibility()
    {
        var preferences = Settings.Document.Preferences;
        tray?.Update(preferences.ShowTrayIcon || preferences.CloseBehavior == CloseBehavior.HideToTray || window?.IsVisible == false);
    }

    private void HideMixer()
    {
        window?.RememberPlacement();
        window?.Hide();
        UpdateTrayVisibility();
    }

    private void WindowClosing(object? sender, CancelEventArgs e)
    {
        window?.RememberPlacement();
        if (!realClose && Settings.Document.Preferences.CloseBehavior == CloseBehavior.HideToTray)
        {
            e.Cancel = true;
            HideMixer();
        }
    }

    private void ShowMixer()
    {
        if (window is null || exiting)
            return;
        if (!window.IsVisible)
            window.Show();
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = Settings.Document.Preferences.Window?.Maximized == true ? WindowState.Maximized : WindowState.Normal;
        window.FitAfterOpening();
        UpdateTrayVisibility();
        window.Activate();
    }

    private void ExitMixer()
    {
        realClose = true;
        window?.Close();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        exiting = true;
        showListener?.Unregister(null);
        tray?.Dispose();
        openWindows?.Dispose();
        mixer?.Dispose();
        try
        {
            Settings?.Flush().GetAwaiter().GetResult();
            if (startup is not null)
                startup.GetAwaiter().GetResult().DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        catch (Exception error)
        {
            Trace.TraceWarning("Application shutdown failed ({0:X8}).", error.HResult);
        }
        if (ownsInstance)
            instance?.ReleaseMutex();
        instance?.Dispose();
        showRequest?.Dispose();
        base.OnExit(e);
    }
}
