using System.Windows;
using System.Windows.Controls;

namespace MyControllerX.UI;

/// <summary>Asks for a profile name.</summary>
public sealed class NameDialog : Window
{
    private readonly TextBox _box = new() { Margin = new Thickness(0, 6, 0, 16) };

    private NameDialog(Window owner, string title, string value)
    {
        Owner = owner;
        Title = title;
        Width = 360;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Ui.Brush("Bg");
        Foreground = Ui.Brush("Text");
        _box.Text = value;
        _box.MaxLength = 60;

        var ok = new Button { Content = "Save", IsDefault = true, MinWidth = 90, IsEnabled = value.Trim() != "" };
        ok.SetResourceReference(StyleProperty, "AccentButtonStyle");
        ok.Click += (_, _) => DialogResult = true;
        _box.TextChanged += (_, _) => ok.IsEnabled = _box.Text.Trim() != "";
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } };
        Content = new StackPanel { Margin = new Thickness(20), Children = { new Label { Content = "Name", Target = _box, Padding = new Thickness(0) }, _box, buttons } };
        Loaded += (_, _) => { _box.Focus(); _box.SelectAll(); };
    }

    public static string? Ask(Window owner, string title, string value)
    {
        var d = new NameDialog(owner, title, value);
        return d.ShowDialog() == true ? d._box.Text.Trim() : null;
    }
}
