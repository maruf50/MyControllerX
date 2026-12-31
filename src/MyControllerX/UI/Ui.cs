using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace MyControllerX.UI;

/// <summary>Small builders for the settings pages.</summary>
public static class Ui
{
    public static Brush Brush(string key) => (Brush)Application.Current.Resources[key];
    public static Style Style(string key) => (Style)Application.Current.Resources[key];

    public static TextBlock Heading(string text) => new() { Text = text, Style = Style("H") };
    public static TextBlock Hint(string text, double top = 0, double bottom = 8) =>
        new() { Text = text, Style = Style("Hint"), Margin = new Thickness(0, top, 0, bottom) };

    /// <summary>Label, live value and slider. <paramref name="set"/> runs on every change.</summary>
    public static FrameworkElement Slider(string label, string tip, double min, double max, double step, double value,
        Func<double, string> format, Action<double> set)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 5), ToolTip = tip };
        ToolTipService.SetInitialShowDelay(panel, 400);
        var top = new DockPanel();
        var number = new TextBlock { Text = format(value), Foreground = Brush("Text"), FontWeight = FontWeights.SemiBold };
        DockPanel.SetDock(number, Dock.Right);
        top.Children.Add(number);
        top.Children.Add(new TextBlock { Text = label, Foreground = Brush("Muted") });
        var slider = new Slider
        {
            Minimum = min, Maximum = max, Value = value, SmallChange = step, LargeChange = step * 5,
            TickFrequency = step, IsSnapToTickEnabled = true,
        };
        AutomationProperties.SetName(slider, label);
        slider.ValueChanged += (_, e) => { number.Text = format(e.NewValue); set(e.NewValue); };
        panel.Children.Add(top);
        panel.Children.Add(slider);
        return panel;
    }

    public static CheckBox Check(string label, bool value, Action<bool> set)
    {
        var box = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0, 0, 14, 0) };
        // Not Click: screen readers toggle the box without raising it.
        box.Checked += (_, _) => set(true);
        box.Unchecked += (_, _) => set(false);
        return box;
    }

    /// <summary>A row of tiles where exactly one is chosen.</summary>
    public static Panel Tiles<T>(IEnumerable<(T Value, string Text)> items, T current, Action<T> pick)
    {
        var panel = new WrapPanel();
        string group = Guid.NewGuid().ToString();
        foreach (var (value, text) in items)
        {
            var tile = new RadioButton { Content = text, Style = Style("Tile"), GroupName = group, IsChecked = EqualityComparer<T>.Default.Equals(value, current) };
            tile.Checked += (_, _) => pick(value);
            panel.Children.Add(tile);
        }
        return panel;
    }

    public static ComboBox Combo<T>(string name, IReadOnlyList<(T Value, string Text)> items, T current, Action<T> pick)
    {
        var box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 4, 0, 10) };
        AutomationProperties.SetName(box, name);
        foreach (var (_, text) in items) box.Items.Add(text);
        box.SelectedIndex = items.ToList().FindIndex(i => EqualityComparer<T>.Default.Equals(i.Value, current));
        box.SelectionChanged += (_, _) => { if (box.SelectedIndex >= 0) pick(items[box.SelectedIndex].Value); };
        return box;
    }

    public static Button Button(string text, Action click)
    {
        var b = new Button { Content = text, Margin = new Thickness(0, 0, 8, 0) };
        b.Click += (_, _) => click();
        return b;
    }

    public static string Percent(double v) => $"{v * 100:0}%";
}
