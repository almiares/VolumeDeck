using System.Diagnostics;
using System.Windows.Threading;
using VolumeDeck.Core;

namespace VolumeDeck.App;

internal sealed class SettingsSession
{
    private readonly ISettingsStore store;
    private readonly DispatcherTimer debounce;
    private readonly Dispatcher dispatcher;
    private Task write = Task.CompletedTask;
    private bool dirty;

    public SettingsSession(ISettingsStore store, SettingsLoadResult loaded, Dispatcher dispatcher)
    {
        this.store = store;
        this.dispatcher = dispatcher;
        Document = loaded.Document;
        Status = loaded.Status;
        debounce = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(350) };
        debounce.Tick += (_, _) => Flush();
    }

    public SettingsDocument Document { get; private set; }
    public SettingsLoadStatus Status { get; }
    public event Action? Changed;
    public event Action? SaveFailed;

    public void Update(SettingsDocument document, bool notify = true)
    {
        if (document == Document)
            return;
        Document = document;
        dirty = true;
        if (Status != SettingsLoadStatus.UnsupportedVersion)
        {
            debounce.Stop();
            debounce.Start();
        }
        if (notify)
            Changed?.Invoke();
    }

    public Task Flush()
    {
        debounce.Stop();
        if (dirty && Status != SettingsLoadStatus.UnsupportedVersion)
        {
            dirty = false;
            var snapshot = Document;
            var previous = write;
            write = Task.Run(async () =>
            {
                await previous.ConfigureAwait(false);
                try { await store.SaveAsync(snapshot).ConfigureAwait(false); }
                catch (Exception error)
                {
                    Trace.TraceWarning("Settings write failed ({0:X8}).", error.HResult);
                    if (!dispatcher.HasShutdownStarted)
                        _ = dispatcher.BeginInvoke(() => SaveFailed?.Invoke());
                }
            });
        }
        return write;
    }
}
