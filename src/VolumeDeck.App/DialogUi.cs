using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace VolumeDeck.App;

internal static class DialogUi
{
    public static void ApplyCaption(Window window)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) || SystemParameters.HighContrast)
            return;
        var handle = new WindowInteropHelper(window).Handle;
        const int captionColor = 35, textColor = 36;
        var background = ColorRef("Surface");
        var foreground = ColorRef("Text");
        _ = DwmSetWindowAttribute(handle, captionColor, ref background, sizeof(int));
        _ = DwmSetWindowAttribute(handle, textColor, ref foreground, sizeof(int));

        int ColorRef(string key)
        {
            var color = ((SolidColorBrush)window.FindResource(key)).Color;
            return color.R | color.G << 8 | color.B << 16;
        }
    }

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(IntPtr handle, int attribute, ref int value, int size);

    public static void Configure(Window dialog, Window owner, string title, double width, double height)
    {
        dialog.Owner = owner;
        dialog.Icon = owner.Icon;
        dialog.Title = AppResources.Text(title);
        dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var workspace = SystemParameters.WorkArea;
        dialog.Width = Math.Min(width, workspace.Width);
        dialog.Height = Math.Min(height, workspace.Height);
        dialog.MinWidth = Math.Min(390, dialog.Width);
        dialog.MinHeight = Math.Min(360, dialog.Height);
        dialog.ShowInTaskbar = false;
        dialog.FontFamily = new FontFamily("Segoe UI");
        dialog.FontSize = 13;
        dialog.SetResourceReference(Control.BackgroundProperty, "Surface");
        dialog.SetResourceReference(Control.ForegroundProperty, "Text");
        dialog.SourceInitialized += (_, _) => ApplyCaption(dialog);
    }

    public static DockPanel Layout(string title)
    {
        var root = new DockPanel { Margin = new Thickness(18, 13, 18, 14), UseLayoutRounding = true };
        var heading = Label(title);
        heading.FontSize = 22;
        heading.FontWeight = FontWeights.SemiBold;
        heading.Margin = new Thickness(0, 0, 0, 11);
        DockPanel.SetDock(heading, Dock.Top);
        root.Children.Add(heading);
        return root;
    }

    public static StackPanel Section(Panel parent, string? key = null)
    {
        var body = new StackPanel();
        var card = new Border
        {
            Child = body, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(13, 10, 13, 9), Margin = new Thickness(0, 0, 0, 8)
        };
        card.SetResourceReference(Border.BackgroundProperty, "Panel");
        card.SetResourceReference(Border.BorderBrushProperty, "Line");
        parent.Children.Add(card);
        if (key is not null)
        {
            var title = Label(key);
            title.FontSize = 15;
            title.FontWeight = FontWeights.SemiBold;
            title.Margin = new Thickness(0, 0, 0, 8);
            body.Children.Add(title);
        }
        return body;
    }

    public static bool Confirm(Window owner, string action, string message)
    {
        var dialog = new Window { SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize };
        Configure(dialog, owner, action, 400, 360);
        dialog.MinHeight = 0;
        var root = Layout(action);
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });
        var cancel = Button("Cancel", isCancel: true);
        var actions = Buttons(cancel, Button(action, (_, _) => dialog.DialogResult = true));
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        body.Children.Add(actions);
        root.Children.Add(body);
        dialog.Content = root;
        dialog.Loaded += (_, _) => cancel.Focus();
        return dialog.ShowDialog() == true;
    }

    public static Button Button(string key, RoutedEventHandler? action = null, bool isDefault = false, bool isCancel = false, bool primary = false)
    {
        var button = new Button { MinHeight = 38, Margin = new Thickness(0, 0, 8, 0), IsDefault = isDefault, IsCancel = isCancel };
        button.SetResourceReference(Control.StyleProperty, "DeckButton");
        button.SetResourceReference(ContentControl.ContentProperty, key);
        if (primary)
        {
            button.SetResourceReference(Control.BackgroundProperty, "BrandSurface");
            button.SetResourceReference(Control.BorderBrushProperty, "Green");
        }
        if (action is not null)
            button.Click += action;
        return button;
    }

    public static TextBlock Label(string key, bool hint = false)
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 7) };
        text.SetResourceReference(TextBlock.TextProperty, key);
        if (hint)
            text.SetResourceReference(TextBlock.ForegroundProperty, "Secondary");
        return text;
    }

    public static CheckBox Check(string key, bool value)
    {
        var box = new CheckBox { IsChecked = value };
        box.SetResourceReference(Control.StyleProperty, "PreferenceToggle");
        box.SetResourceReference(ContentControl.ContentProperty, key);
        box.SetResourceReference(Control.ForegroundProperty, "Text");
        return box;
    }

    public static TextBox Input(string key, string value)
    {
        var box = new TextBox { Text = value, MinHeight = 34, Padding = new Thickness(7, 2, 7, 2),
            VerticalContentAlignment = VerticalAlignment.Center };
        box.SetResourceReference(Control.StyleProperty, "DialogInput");
        AutomationProperties.SetName(box, AppResources.Text(key));
        return box;
    }

    public static WrapPanel Buttons(params Button[] buttons)
    {
        var group = new WrapPanel { Margin = new Thickness(0, 7, 0, 0) };
        foreach (var button in buttons)
            group.Children.Add(button);
        return group;
    }

    public static ScrollViewer Scroll(UIElement content) => new()
    {
        Content = content, PanningMode = PanningMode.VerticalOnly,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
    };
}
