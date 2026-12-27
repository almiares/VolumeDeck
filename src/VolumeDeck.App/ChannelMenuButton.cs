using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace VolumeDeck.App;

public sealed class ChannelMenuButton : Button
{
    protected override void OnClick()
    {
        base.OnClick();
        if (ContextMenu is { } menu)
        {
            menu.PlacementTarget = this;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }
}
