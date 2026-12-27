using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using VolumeDeck.Core;

namespace VolumeDeck.App;

internal sealed class ProfilesDialog : Window
{
    private readonly SettingsSession settings;
    private readonly VolumeProfiles? service;
    private readonly ComboBox profileList = new();
    private readonly StackPanel editor = new();
    private readonly TextBlock feedback = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
    private readonly List<(ProfileChannel Channel, TextBox Volume, CheckBox Muted)> levels = [];
    private VolumeProfile? draft;
    private TextBox? nameBox;
    private CheckBox? masterIncluded;
    private TextBox? masterVolume;
    private CheckBox? masterMuted;
    private readonly Button capture;
    private readonly Button save;
    private readonly Button delete;
    private readonly Button apply;
    private bool busy;
    private bool updating;

    public ProfilesDialog(Window owner, SettingsSession settings, VolumeProfiles? service)
    {
        this.settings = settings;
        this.service = service;
        DialogUi.Configure(this, owner, "Profiles", 555, 530);
        var root = DialogUi.Layout("Profiles");
        var header = new StackPanel();
        DockPanel.SetDock(header, Dock.Top);
        header.Children.Add(DialogUi.Label("ProfilesHint", hint: true));
        var library = DialogUi.Section(header);
        profileList.DisplayMemberPath = "Label";
        profileList.SetResourceReference(Control.StyleProperty, "OutputPicker");
        AutomationProperties.SetName(profileList, AppResources.Text("Profiles"));
        profileList.SelectionChanged += SelectProfile;
        library.Children.Add(profileList);
        capture = DialogUi.Button("CaptureCurrent", async (_, _) => await CaptureAsync(replace: true));
        delete = DialogUi.Button("DeleteProfile", (_, _) => Delete());
        library.Children.Add(DialogUi.Buttons(DialogUi.Button("NewProfile", async (_, _) => await CaptureAsync(replace: false)), capture, delete));
        root.Children.Add(header);

        var footer = new StackPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        footer.Children.Add(DialogUi.Label("ProfileAvailability", hint: true));
        save = DialogUi.Button("Save", (_, _) => Save(), primary: true);
        apply = DialogUi.Button("ApplyProfile", async (_, _) => await ApplyAsync());
        var actions = DialogUi.Buttons(apply, DialogUi.Button("Done", isCancel: true), save);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        footer.Children.Add(actions);
        AutomationProperties.SetLiveSetting(feedback, AutomationLiveSetting.Polite);
        footer.Children.Add(feedback);
        root.Children.Add(footer);
        editor.Margin = new Thickness(0, 0, 0, 4);
        root.Children.Add(DialogUi.Scroll(editor));
        Content = root;
        RefreshList(settings.Document.Profiles.FirstOrDefault()?.Id);
    }

    private void RefreshList(Guid? selected)
    {
        updating = true;
        var entries = settings.Document.Profiles.Select(profile => new Item(profile.Id, profile.Name)).ToArray();
        profileList.ItemsSource = entries;
        profileList.SelectedItem = entries.FirstOrDefault(entry => entry.Id == selected);
        updating = false;
        ShowDraft(settings.Document.Profiles.FirstOrDefault(profile => profile.Id == selected));
    }

    private void SelectProfile(object sender, SelectionChangedEventArgs e)
    {
        if (!updating && profileList.SelectedItem is Item selected)
        {
            feedback.Text = string.Empty;
            ShowDraft(settings.Document.Profiles.FirstOrDefault(profile => profile.Id == selected.Id));
        }
    }

    private void ShowDraft(VolumeProfile? profile)
    {
        draft = profile;
        editor.Children.Clear();
        levels.Clear();
        masterIncluded = null;
        save.IsEnabled = profile is not null;
        delete.IsEnabled = profile is not null && settings.Document.Profiles.Any(item => item.Id == profile.Id);
        apply.IsEnabled = profile is not null && service is not null;
        capture.IsEnabled = profile is not null && service is not null;
        if (profile is null)
        {
            DialogUi.Section(editor).Children.Add(DialogUi.Label("ProfileEmpty", hint: true));
            return;
        }
        var details = DialogUi.Section(editor, "ProfileName");
        nameBox = DialogUi.Input("ProfileName", profile.Name);
        details.Children.Add(nameBox);
        if (profile.MasterDeviceId is null && profile.Channels.Count == 0)
            return;
        var mix = DialogUi.Section(editor, "ApplicationChannels");
        if (profile.MasterDeviceId is not null)
        {
            masterIncluded = DialogUi.Check("IncludeMaster", profile.Master is not null);
            masterIncluded.Margin = new Thickness(0, 8, 0, 0);
            mix.Children.Add(masterIncluded);
            var master = profile.Master ?? new AudioLevel(1, false);
            (masterVolume, masterMuted) = AddLevel(mix, "Master", master.Volume, master.Muted);
        }
        foreach (var channel in profile.Channels)
        {
            var (volume, muted) = AddLevel(mix, channel.Id == "system-sounds" ? AppResources.Text("SystemSounds") : channel.Name,
                channel.Volume, channel.Muted);
            levels.Add((channel, volume, muted));
        }
    }

    private static (TextBox Volume, CheckBox Muted) AddLevel(Panel panel, string name, float value, bool muted)
    {
        var row = new Grid { Margin = new Thickness(0, 5, 0, 0) };
        row.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new() { Width = new GridLength(68) });
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var label = new TextBlock { Text = name, ToolTip = name, TextTrimming = TextTrimming.CharacterEllipsis };
        var volume = DialogUi.Input("VolumePercent", Math.Round(value * 100).ToString(CultureInfo.CurrentCulture));
        AutomationProperties.SetName(volume, AppResources.Text("VolumeOf", name));
        var mute = DialogUi.Check("Muted", muted);
        AutomationProperties.SetName(mute, AppResources.Text("MuteOf", name));
        mute.Margin = new Thickness(10, 0, 0, 0);
        Grid.SetColumn(volume, 1);
        Grid.SetColumn(mute, 2);
        row.Children.Add(label);
        row.Children.Add(volume);
        row.Children.Add(mute);
        panel.Children.Add(row);
        return (volume, mute);
    }

    private async Task CaptureAsync(bool replace)
    {
        if (busy)
            return;
        busy = true;
        try
        {
            var name = replace ? nameBox?.Text ?? string.Empty : string.Empty;
            var id = replace ? draft?.Id : null;
            var profile = service is null ? new VolumeProfile(Guid.NewGuid(), name, [], null, null) : await service.CaptureAsync(name, id);
            if (!replace)
            {
                updating = true;
                profileList.SelectedItem = null;
                updating = false;
            }
            feedback.Text = string.Empty;
            ShowDraft(profile);
            if (!replace)
                nameBox?.Focus();
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceWarning("Profile capture failed ({0:X8}).", error.HResult);
            feedback.Text = AppResources.Text("ProfileApplyError");
        }
        finally { busy = false; }
    }

    private void Save()
    {
        if (busy || ReadDraft(checkName: true) is not { } updated)
            return;
        var document = settings.Document;
        var items = document.Profiles.ToList();
        var index = items.FindIndex(profile => profile.Id == updated.Id);
        if (index >= 0)
            items[index] = updated;
        else
            items.Add(updated);
        settings.Update(document with { Profiles = items.ToArray() });
        feedback.Text = string.Empty;
        RefreshList(updated.Id);
    }

    private void Delete()
    {
        if (busy || draft is null || !DialogUi.Confirm(this, "DeleteProfile", AppResources.Text("DeleteProfilePrompt", draft.Name)))
            return;
        var document = settings.Document;
        var remaining = document.Profiles.Where(profile => profile.Id != draft.Id).ToArray();
        settings.Update(document with { Profiles = remaining });
        feedback.Text = string.Empty;
        RefreshList(remaining.FirstOrDefault()?.Id);
    }

    private async Task ApplyAsync()
    {
        if (busy || service is null || ReadDraft(checkName: false) is not { } profile)
            return;
        busy = true;
        apply.IsEnabled = false;
        try
        {
            var result = await service.ApplyAsync(profile);
            feedback.Text = AppResources.Text("ProfileApplyResult", result.Applied, result.Unavailable, result.Failed);
        }
        catch (Exception error)
        {
            System.Diagnostics.Trace.TraceWarning("Profile apply failed ({0:X8}).", error.HResult);
            feedback.Text = AppResources.Text("ProfileApplyError");
        }
        finally { busy = false; apply.IsEnabled = draft is not null; }
    }

    private VolumeProfile? ReadDraft(bool checkName)
    {
        if (draft is null || nameBox is null)
            return null;
        var name = nameBox.Text.Trim();
        if (checkName && (name.Length == 0 || settings.Document.Profiles.Any(profile => profile.Id != draft.Id
            && profile.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase))))
        {
            feedback.Text = AppResources.Text("ProfileNameError");
            nameBox.Focus();
            return null;
        }
        var entries = new List<ProfileChannel>();
        foreach (var (channel, volume, muted) in levels)
        {
            if (!ReadPercent(volume, out var value))
                return null;
            entries.Add(channel with { Volume = PreserveUnedited(channel.Volume, value), Muted = muted.IsChecked == true });
        }
        AudioLevel? master = null;
        if (masterIncluded?.IsChecked == true)
        {
            if (!ReadPercent(masterVolume!, out var value))
                return null;
            master = new AudioLevel(draft.Master is { } original ? PreserveUnedited(original.Volume, value) : value,
                masterMuted?.IsChecked == true);
        }
        return draft with { Name = name, Channels = entries.ToArray(), Master = master };
    }

    private bool ReadPercent(TextBox box, out float value)
    {
        var valid = int.TryParse(box.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var percent) && percent is >= 0 and <= 100;
        value = percent / 100f;
        if (!valid)
        {
            feedback.Text = AppResources.Text("ProfileVolumeError");
            box.Focus();
        }
        return valid;
    }

    private static float PreserveUnedited(float captured, float entered) =>
        Math.Round(captured * 100) == Math.Round(entered * 100) ? captured : entered;

    private sealed record Item(Guid Id, string Label);
}
