using System.Windows;
using System.Windows.Media;
using MyControllerX.Core;
using MyControllerX.UI;

namespace MyControllerX;

public partial class App : Application
{
    private Mutex? _single;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Optional: --data <folder> keeps profiles somewhere else (portable use, testing).
        int i = Array.IndexOf(e.Args, "--data");
        string? folder = i >= 0 && i + 1 < e.Args.Length ? e.Args[i + 1] : null;

        // Two copies would each remap the other's virtual controller.
        _single = new Mutex(true, "MyControllerX.SingleInstance", out bool first);
        if (!first)
        {
            MessageBox.Show("MyControllerX is already running. Look for it on the taskbar.", "MyControllerX");
            Shutdown();
            return;
        }

        // Fluent controls take their accent from these keys; use the app's "output" orange.
        var accent = (Color)ColorConverter.ConvertFromString("#FF9147");
        foreach (var key in new[] { SystemColors.AccentColorLight2Key, SystemColors.AccentColorLight1Key, SystemColors.AccentColorLight3Key, SystemColors.AccentColorKey })
            Resources[key] = accent;
        foreach (var key in new[] { SystemColors.AccentColorLight2BrushKey, SystemColors.AccentColorLight1BrushKey, SystemColors.AccentColorLight3BrushKey, SystemColors.AccentColorBrushKey })
            Resources[key] = new SolidColorBrush(accent);

        try
        {
            MainWindow = new MainWindow(new ProfileStore(folder));
            MainWindow.Show();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("MyControllerX could not open its profile folder.\n\n" + ex.Message, "MyControllerX");
            Shutdown();
        }
    }
}
