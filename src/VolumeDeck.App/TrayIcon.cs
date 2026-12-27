using System.Drawing;
using System.Windows;
using Forms = System.Windows.Forms;

namespace VolumeDeck.App;

internal sealed class TrayIcon : IDisposable
{
    private readonly Icon artwork;
    private readonly Forms.NotifyIcon icon;
    private readonly Forms.ContextMenuStrip menu = new();
    private readonly Forms.ToolStripMenuItem show = new();
    private readonly Forms.ToolStripMenuItem hide = new();
    private readonly Forms.ToolStripMenuItem exit = new();

    public TrayIcon(Action showMixer, Action hideMixer, Action exitMixer)
    {
        using var stream = Application.GetResourceStream(new Uri("Resources/VolumeDeck.ico", UriKind.Relative)).Stream;
        using var source = new Icon(stream);
        artwork = (Icon)source.Clone();
        icon = new Forms.NotifyIcon { Icon = artwork, Text = "VolumeDeck" };
        show.Click += (_, _) => showMixer();
        hide.Click += (_, _) => hideMixer();
        exit.Click += (_, _) => exitMixer();
        icon.DoubleClick += (_, _) => showMixer();
        menu.Items.Add(show);
        menu.Items.Add(hide);
        menu.Items.Add(exit);
        icon.ContextMenuStrip = menu;
    }

    public void Update(bool visible)
    {
        show.Text = AppResources.Text("ShowMixer");
        hide.Text = AppResources.Text("HideMixer");
        exit.Text = AppResources.Text("Exit");
        icon.Visible = visible;
    }

    public void Dispose()
    {
        icon.Visible = false;
        icon.Dispose();
        artwork.Dispose();
        menu.Dispose();
    }
}
