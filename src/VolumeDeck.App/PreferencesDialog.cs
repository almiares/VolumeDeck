using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using VolumeDeck.Core;

namespace VolumeDeck.App;

internal sealed class PreferencesDialog : Window
{
    private readonly SettingsSession settings;
    private readonly ComboBox language;
    private readonly ComboBox theme;
    private readonly ComboBox mode;
    private readonly ComboBox close;
    private readonly Slider width;
    private readonly CheckBox onlyAudio;
    private readonly CheckBox topmost;
    private readonly CheckBox trayIcon;
    private readonly CheckBox startup;
    private readonly bool startupRegistered;
    private readonly TextBlock feedback;

    public PreferencesDialog(Window owner, SettingsSession settings)
    {
        this.settings = settings;
        DialogUi.Configure(this, owner, "Preferences", 540, 640);
        var preferences = settings.Document.Preferences;
        try { startupRegistered = WindowsStartup.IsRegistered(); }
        catch (Exception error) when (error is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        { startupRegistered = preferences.StartWithWindows; }

        var root = DialogUi.Layout("Preferences");

        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
        var reset = DialogUi.Button("Reset", (_, _) => Reset());
        DockPanel.SetDock(reset, Dock.Left);
        footer.Children.Add(reset);
        var save = DialogUi.Button("Save", (_, _) => Save(), isDefault: true, primary: true);
        save.Margin = new Thickness(0);
        save.MinWidth = 92;
        DockPanel.SetDock(save, Dock.Right);
        footer.Children.Add(save);
        var cancel = DialogUi.Button("Cancel", isCancel: true);
        DockPanel.SetDock(cancel, Dock.Right);
        footer.Children.Add(cancel);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);

        feedback = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
        feedback.SetResourceReference(TextBlock.ForegroundProperty, "ErrorText");
        AutomationProperties.SetLiveSetting(feedback, AutomationLiveSetting.Polite);
        DockPanel.SetDock(feedback, Dock.Bottom);
        root.Children.Add(feedback);

        var fields = new StackPanel { Margin = new Thickness(0, 0, 3, 0) };
        var appearance = DialogUi.Section(fields, "AppearanceSection");
        var appearanceChoices = Pair(appearance);
        language = Choice(appearanceChoices, "Language", preferences.Language, (LanguageChoice.System, "SystemLanguage"),
            (LanguageChoice.Spanish, "Spanish"), (LanguageChoice.English, "English"));
        theme = Choice(appearanceChoices, "Theme", preferences.Theme, (MixerTheme.Dark, "Dark"), (MixerTheme.Light, "Light"));
        var widthHeading = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
        var widthLabel = DialogUi.Label("ChannelWidth", hint: true);
        widthLabel.Margin = new Thickness(0);
        widthHeading.Children.Add(widthLabel);
        var widthValue = new TextBlock { FontWeight = FontWeights.SemiBold };
        widthValue.SetResourceReference(TextBlock.ForegroundProperty, "Green");
        DockPanel.SetDock(widthValue, Dock.Right);
        widthHeading.Children.Add(widthValue);
        appearance.Children.Add(widthHeading);
        width = new Slider { Minimum = 132, Maximum = 208, Value = preferences.ChannelWidth, TickFrequency = 4,
            IsSnapToTickEnabled = true, MinHeight = 30 };
        width.SetResourceReference(Control.StyleProperty, "PreferenceSlider");
        AutomationProperties.SetName(width, AppResources.Text("ChannelWidth"));
        widthValue.SetBinding(TextBlock.TextProperty, new Binding(nameof(Slider.Value)) { Source = width, StringFormat = "{0:0}" });
        appearance.Children.Add(width);
        onlyAudio = Toggle(appearance, "OnlyAudioChannels", preferences.OnlyAudioChannels);
        var filterHint = DialogUi.Label("OnlyAudioHint", hint: true);
        filterHint.Margin = new Thickness(8, 0, 8, 4);
        filterHint.FontSize = 12;
        appearance.Children.Add(filterHint);

        var window = DialogUi.Section(fields, "WindowSection");
        var windowChoices = Pair(window);
        mode = Choice(windowChoices, "WindowMode", preferences.WindowMode, (MixerWindowMode.Normal, "NormalWindow"),
            (MixerWindowMode.Borderless, "Borderless"), (MixerWindowMode.FullScreen, "FullScreen"));
        close = Choice(windowChoices, "CloseAction", preferences.CloseBehavior, (CloseBehavior.Exit, "Exit"),
            (CloseBehavior.HideToTray, "HideToTray"));
        topmost = Toggle(window, "AlwaysOnTop", preferences.AlwaysOnTop, new Thickness(0, 6, 0, 0));
        trayIcon = Toggle(window, "ShowTrayIcon", preferences.ShowTrayIcon);
        startup = Toggle(DialogUi.Section(fields, "StartupSection"), "StartAutomatically", startupRegistered);
        root.Children.Add(DialogUi.Scroll(fields));
        Content = root;
    }

    private void Save()
    {
        var document = settings.Document;
        var preferences = document.Preferences with
        {
            Language = Selected<LanguageChoice>(language), Theme = Selected<MixerTheme>(theme),
            WindowMode = Selected<MixerWindowMode>(mode), CloseBehavior = Selected<CloseBehavior>(close),
            ChannelWidth = width.Value, AlwaysOnTop = topmost.IsChecked == true,
            ShowTrayIcon = trayIcon.IsChecked == true, StartWithWindows = startup.IsChecked == true,
            OnlyAudioChannels = onlyAudio.IsChecked == true
        };
        if (CommitStartup(preferences.StartWithWindows))
        {
            settings.Update(document with { Preferences = preferences });
            DialogResult = true;
        }
    }

    private void Reset()
    {
        if (!DialogUi.Confirm(this, "Reset", AppResources.Text("ResetPrompt")) || !CommitStartup(false))
            return;
        var document = settings.Document;
        settings.Update(document with { Preferences = new MixerPreferences { Window = document.Preferences.Window }, Channels = [] });
        DialogResult = true;
    }

    private bool CommitStartup(bool value)
    {
        if (value == startupRegistered)
            return true;
        try
        {
            WindowsStartup.SetRegistered(value);
            return true;
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceWarning("Windows startup preference failed ({0:X8}).", error.HResult);
            feedback.Text = AppResources.Text("StartupChangeError");
            feedback.Visibility = Visibility.Visible;
            return false;
        }
    }

    private static ComboBox Choice<T>(Panel panel, string key, T selected, params (T Value, string Key)[] values) where T : struct, Enum
    {
        var field = new StackPanel { Margin = new Thickness(panel.Children.Count == 0 ? 0 : 6, 0, panel.Children.Count == 0 ? 6 : 0, 0) };
        panel.Children.Add(field);
        var choices = values.Select(value => new Option<T>(value.Value, AppResources.Text(value.Key))).ToArray();
        var combo = new ComboBox { ItemsSource = choices, SelectedItem = choices.Single(option => option.Value.Equals(selected)),
            DisplayMemberPath = "Label" };
        combo.SetResourceReference(Control.StyleProperty, "OutputPicker");
        AutomationProperties.SetName(combo, AppResources.Text(key));
        field.Children.Add(DialogUi.Label(key, hint: true));
        field.Children.Add(combo);
        return combo;
    }

    private static UniformGrid Pair(Panel parent)
    {
        var pair = new UniformGrid { Columns = 2 };
        parent.Children.Add(pair);
        return pair;
    }

    private static CheckBox Toggle(Panel parent, string key, bool value, Thickness margin = default)
    {
        var toggle = DialogUi.Check(key, value);
        toggle.Margin = margin;
        parent.Children.Add(toggle);
        return toggle;
    }
    private static T Selected<T>(ComboBox combo) where T : struct, Enum => ((Option<T>)combo.SelectedItem).Value;

    private sealed record Option<T>(T Value, string Label);
}
