using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using VolumeDeck.Core;

namespace VolumeDeck.App;

internal sealed class FxSoundDialog : Window
{
    private readonly IFxSoundIntegration integration;
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(4) };
    private readonly TextBlock connection = new() { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock outputReport = ReportLabel();
    private readonly TextBlock presetReport = ReportLabel();
    private readonly TextBlock processing = ReportLabel();
    private readonly TextBlock feedback = ReportLabel();
    private readonly ComboBox output = Picker("FxOutput");
    private readonly ComboBox preset = Picker("FxPreset");
    private readonly Button powerButton;
    private readonly Button outputButton;
    private readonly Button presetButton;
    private readonly Button refreshButton;
    private FxSoundStatus? status;
    private bool busy;
    private bool applying;
    private bool closed;

    public FxSoundDialog(Window owner, IFxSoundIntegration integration)
    {
        this.integration = integration;
        DialogUi.Configure(this, owner, "FxSound", 545, 505);
        var root = DialogUi.Layout("FxSound");
        refreshButton = DialogUi.Button("FxRefresh", async (_, _) => await RefreshAsync());
        var actions = DialogUi.Buttons(refreshButton, DialogUi.Button("Done", (_, _) => Close(), primary: true));
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        DockPanel.SetDock(actions, Dock.Bottom);
        root.Children.Add(actions);

        var body = new StackPanel();
        body.Children.Add(DialogUi.Label("FxHelp", hint: true));
        var statusSection = DialogUi.Section(body);
        connection.Text = AppResources.Text("FxLoading");
        powerButton = DialogUi.Button("FxEnable", async (_, _) =>
        {
            if (status?.State is { } state)
                await ChangeAsync(token => integration.SetProcessingAsync(!state.ProcessingEnabled, token));
        });
        powerButton.Margin = new Thickness(8, 0, 0, 0);
        var state = new DockPanel();
        DockPanel.SetDock(powerButton, Dock.Right);
        state.Children.Add(powerButton);
        var stateReport = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stateReport.Children.Add(connection);
        stateReport.Children.Add(processing);
        state.Children.Add(stateReport);
        statusSection.Children.Add(state);
        outputButton = DialogUi.Button("FxSetOutput", async (_, _) =>
        {
            if (output.SelectedItem is Choice choice)
                await ChangeAsync(token => integration.SelectOutputAsync(choice.Name, token));
        });
        presetButton = DialogUi.Button("FxSetPreset", async (_, _) =>
        {
            if (preset.SelectedItem is Choice choice)
                await ChangeAsync(token => integration.SelectPresetAsync(choice.Name, token));
        });
        AddSelector(body, "FxOutput", output, outputButton, outputReport);
        AddSelector(body, "FxPreset", preset, presetButton, presetReport);
        feedback.Margin = new Thickness(0, 3, 0, 3);
        AutomationProperties.SetLiveSetting(feedback, AutomationLiveSetting.Polite);
        body.Children.Add(feedback);
        root.Children.Add(DialogUi.Scroll(body));
        Content = root;

        PreviewKeyDown += (_, args) =>
        {
            if (args.Key == System.Windows.Input.Key.Escape && !output.IsDropDownOpen && !preset.IsDropDownOpen)
            {
                Close();
                args.Handled = true;
            }
        };
        output.SelectionChanged += (_, _) => UpdateControls();
        preset.SelectionChanged += (_, _) => UpdateControls();
        timer.Tick += async (_, _) =>
        {
            if (IsVisible && WindowState != WindowState.Minimized && Owner.IsVisible && Owner.WindowState != WindowState.Minimized
                && !output.IsDropDownOpen && !preset.IsDropDownOpen)
                await RefreshAsync();
        };
        Loaded += async (_, _) =>
        {
            timer.Start();
            await RefreshAsync();
        };
        Closed += (_, _) =>
        {
            closed = true;
            timer.Stop();
            lifetime.Cancel();
            lifetime.Dispose();
        };
        UpdateControls();
    }

    private Task RefreshAsync() => RunAsync(null);

    private Task ChangeAsync(Func<CancellationToken, Task<FxSoundChange>> change) => RunAsync(change);

    private async Task RunAsync(Func<CancellationToken, Task<FxSoundChange>>? change)
    {
        if (busy || closed)
            return;
        busy = true;
        applying = change is not null;
        UpdateControls();
        try
        {
            if (change is null)
            {
                var updated = await integration.RefreshAsync(lifetime.Token);
                if (!closed)
                    ShowStatus(updated);
            }
            else
            {
                var result = await change(lifetime.Token);
                if (closed)
                    return;
                ShowStatus(result.Status);
                feedback.Text = AppResources.Text(result.Outcome switch
                {
                    FxSoundChangeOutcome.Confirmed => "FxConfirmed",
                    FxSoundChangeOutcome.UnknownChoice => "FxUnknownChoice",
                    FxSoundChangeOutcome.ModifiedPreset => "FxProtectDraft",
                    FxSoundChangeOutcome.RequiresProcessing => "FxPresetNeedsPower",
                    _ => "FxUnconfirmed"
                });
            }
        }
        catch (OperationCanceledException) when (closed) { }
        catch (Exception error)
        {
            Trace.TraceWarning("FxSound panel refresh failed ({0:X8}).", error.HResult);
            if (!closed)
                ShowStatus(new(FxSoundAvailability.Unresponsive, status?.Version));
        }
        finally
        {
            applying = false;
            busy = false;
            if (!closed)
                UpdateControls();
        }
    }

    private void ShowStatus(FxSoundStatus updated)
    {
        var previous = status?.State;
        var state = updated.State;
        status = updated;
        var version = string.IsNullOrWhiteSpace(updated.Version) ? "—" : updated.Version;
        connection.Text = updated.Availability switch
        {
            FxSoundAvailability.NotInstalled => AppResources.Text("FxNotInstalled"),
            FxSoundAvailability.NotRunning => AppResources.Text("FxNotRunning"),
            FxSoundAvailability.UnsupportedVersion => AppResources.Text("FxUnsupported", version),
            FxSoundAvailability.Ready => AppResources.Text("FxReady", version),
            _ => AppResources.Text("FxUnavailable")
        };

        processing.Text = state is null ? string.Empty : AppResources.Text(state.ProcessingEnabled ? "FxProcessingOn" : "FxProcessingOff");
        outputReport.Text = state is null ? string.Empty : AppResources.Text("FxReportedOutput", state.Output ?? "—");
        presetReport.Text = state is null ? string.Empty : AppResources.Text("FxReportedPreset", state.Preset ?? "—");
        powerButton.SetResourceReference(ContentControl.ContentProperty, state?.ProcessingEnabled == true ? "FxDisable" : "FxEnable");

        var outputs = state?.Outputs.GroupBy(name => name).Where(group => group.Count() == 1)
            .Select(group => new Choice(group.Key, group.Key)).ToArray() ?? [];
        var presets = state?.Presets.GroupBy(item => item.Name).Where(group => group.Count() == 1)
            .Select(group => group.Single()).Select(item => new Choice(item.Name,
                AppResources.Text(item.IsCustom ? "FxCustom" : "FxBuiltIn", item.Name))).ToArray() ?? [];
        UpdatePicker(output, outputs, previous?.Output, state?.Output);
        UpdatePicker(preset, presets, previous?.Preset, state?.Preset);
        if (state?.SelectedPresetModified == true)
            feedback.Text = AppResources.Text("FxProtectDraft");
        else if (previous is null || state is null || previous.SelectedPresetModified || previous.Output != state.Output
            || previous.Preset != state.Preset || previous.ProcessingEnabled != state.ProcessingEnabled)
            feedback.Text = string.Empty;
    }

    private void UpdateControls()
    {
        var state = status?.State;
        var writable = !applying && state is not null && !state.SelectedPresetModified;
        powerButton.IsEnabled = writable;
        output.IsEnabled = writable && output.HasItems;
        preset.IsEnabled = writable && state?.ProcessingEnabled == true && preset.HasItems;
        outputButton.IsEnabled = output.IsEnabled && output.SelectedItem is Choice outputChoice && outputChoice.Name != state?.Output;
        presetButton.IsEnabled = preset.IsEnabled && preset.SelectedItem is Choice presetChoice && presetChoice.Name != state?.Preset;
        refreshButton.IsEnabled = !busy;
    }

    private static void UpdatePicker(ComboBox picker, Choice[] choices, string? previous, string? current)
    {
        var pending = (picker.SelectedItem as Choice)?.Name;
        var target = pending is not null && pending != previous && choices.Any(choice => choice.Name == pending) ? pending : current;
        if (picker.ItemsSource is not IEnumerable<Choice> existing || !existing.SequenceEqual(choices))
            picker.ItemsSource = choices;
        picker.SelectedItem = ((IEnumerable<Choice>)picker.ItemsSource).FirstOrDefault(choice => choice.Name == target);
    }

    private static ComboBox Picker(string key)
    {
        var picker = new ComboBox { DisplayMemberPath = nameof(Choice.Label), Height = 38, Margin = new Thickness(0, 0, 8, 0) };
        picker.SetResourceReference(Control.StyleProperty, "OutputPicker");
        AutomationProperties.SetName(picker, AppResources.Text(key));
        return picker;
    }

    private static TextBlock ReportLabel()
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Secondary");
        return text;
    }

    private static void AddSelector(Panel panel, string key, ComboBox picker, Button apply, TextBlock report)
    {
        var section = DialogUi.Section(panel, key);
        apply.Margin = new Thickness(0);
        var row = new DockPanel();
        DockPanel.SetDock(apply, Dock.Right);
        row.Children.Add(apply);
        row.Children.Add(picker);
        section.Children.Add(row);
        section.Children.Add(report);
    }

    private sealed record Choice(string Name, string Label);
}
