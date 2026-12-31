using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using MyControllerX.Core;

namespace MyControllerX.UI;

public partial class MainWindow : Window
{
    private const string ViGEmUrl = "https://github.com/nefarius/ViGEmBus/releases/latest";
    private const string HidHideUrl = "https://github.com/nefarius/HidHide/releases/latest";
    private const string HidHideApp = @"C:\Program Files\Nefarius Software Solutions\HidHide\x64\HidHideClient.exe";

    private readonly ProfileStore _store;
    private readonly AppSettings _settings;
    private readonly ControllerService _service;
    private readonly List<Profile> _profiles;
    private readonly DispatcherTimer _frame, _save;
    private Profile _profile;

    private PadInput _selected = PadInput.A;
    private Button? _capture;
    private bool _loading = true;
    private PadState _previousRaw;
    private IReadOnlyList<DeviceInfo>? _shownDevices;
    private DeviceInfo? _shownActive;
    private string _noticeUrl = "";
    private string? _saveError;
    private uint _shownInputs = uint.MaxValue;
    private PadFamily _family;
    private readonly StickPlot[] _stickPlots = [new(), new()];
    private readonly TriggerPlot[] _triggerPlots = [new(), new()];

    public MainWindow(ProfileStore store)
    {
        InitializeComponent();
        _store = store;
        _settings = store.LoadSettings();
        _profiles = store.LoadAll(out var problems);
        if (_profiles.Count == 0)
        {
            _profiles.Add(new Profile());
            store.Save(_profiles[0]);
        }
        _profile = _profiles.FirstOrDefault(p => p.Id == _settings.ActiveProfile) ?? _profiles[0];
        if (problems.Count > 0) _saveError = "Skipped unreadable profile files: " + string.Join(", ", problems);

        _service = new ControllerService(store.ExtraMappingsFile);
        _service.SelectDevice(_settings.Controller);
        _service.SetProfile(ProfileStore.Clone(_profile), true);
        _service.SetEnabled(_settings.Enabled);

        _save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _save.Tick += (_, _) => SaveNow();
        _frame = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
        _frame.Tick += (_, _) => Refresh();

        Pad.Picked += i => { Tabs.SelectedIndex = 0; SelectInput(i); };
        PreviewKeyDown += CaptureKey;
        Deactivated += (_, _) => EndCapture();
        Closing += (_, _) => { _frame.Stop(); if (_save.IsEnabled) SaveNow(); SaveSettings(); _service.Dispose(); };

        FillProfiles();
        BuildPages();
        ShowEnabled();
        _loading = false;
        _service.Start();
        _frame.Start();
    }

    // ---------------------------------------------------------------- live view

    private void Refresh()
    {
        var s = _service.Current;
        if (!ReferenceEquals(s.Devices, _shownDevices) || s.Active != _shownActive) ShowDevices(s);
        var family = s.Active?.Family ?? PadFamily.Xbox;
        if (family != _family || s.AvailableInputs != _shownInputs)
        {
            (_family, _shownInputs) = (family, s.AvailableInputs);
            FillButtonList();
            BuildEditor();
        }
        ShowNotice(s);

        if (WindowState == WindowState.Minimized) return;
        Pad.Update(s.Raw, _family, s.Active is not null);
        _stickPlots[0].Update(s.Raw.LX, s.Raw.LY, _profile.LeftStick);
        _stickPlots[1].Update(s.Raw.RX, s.Raw.RY, _profile.RightStick);
        _triggerPlots[0].Update(s.Raw.LT, _profile.LeftTrigger);
        _triggerPlots[1].Update(s.Raw.RT, _profile.RightTrigger);
        OutText.Text = Describe(s);
        Rate.Text = s.Active is null ? "" : $"{s.UpdatesPerSecond} updates per second";

        if (IsActive && _settings.SelectByPressing && Tabs.SelectedIndex == 0 && _capture is null) SelectPressed(s.Raw);
        _previousRaw = s.Raw;
    }

    private string Describe(Snapshot s)
    {
        if (s.Active is null) return "Waiting for a controller.";
        if (!s.Running) return "Remapping is off, so games see your controller unchanged.";
        if (!_profile.VirtualPad) return "Keyboard and mouse only. The virtual controller is off for this profile.";
        var o = s.Output;
        var pressed = Enum.GetValues<PadInput>().Where(i => o.Has(i)).Select(Labels.Xbox);
        return $"Left {o.LX,6:0.00} {o.LY,6:0.00}   Right {o.RX,6:0.00} {o.RY,6:0.00}\nLT {o.LT * 100,3:0}%   RT {o.RT * 100,3:0}%\n{string.Join(" + ", pressed)}";
    }

    private void SelectPressed(in PadState raw)
    {
        foreach (var i in Enum.GetValues<PadInput>())
        {
            bool hit = i switch
            {
                PadInput.LT => raw.LT > 0.6 && _previousRaw.LT <= 0.6,
                PadInput.RT => raw.RT > 0.6 && _previousRaw.RT <= 0.6,
                _ => raw.Has(i) && !_previousRaw.Has(i),
            };
            if (hit) { SelectInput(i); return; }
        }
    }

    private void ShowDevices(Snapshot s)
    {
        _loading = true;
        (_shownDevices, _shownActive) = (s.Devices, s.Active);
        DeviceBox.ItemsSource = s.Devices.Select(d => d.Name).ToList();
        DeviceBox.SelectedIndex = s.Devices.ToList().FindIndex(d => d.Id == s.Active?.Id);
        DeviceBox.Visibility = s.Devices.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        NoDevice.Visibility = s.Devices.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
        Dot.Fill = Ui.Brush(s.Active is null ? "Muted" : "Raw");
        PadHint.Text = s.Active is null
            ? "Plug in a controller or connect it over Bluetooth. It is picked up automatically."
            : "Click a button here, or press it on the controller, to change it.";
        _loading = false;
    }

    private void ShowNotice(Snapshot s)
    {
        string? text = _saveError ?? s.Error;
        string button = "", url = "";
        if (s.Error?.Contains("ViGEmBus driver") == true && _saveError is null) (button, url) = ("Get the driver", ViGEmUrl);
        if (text is null && s.UnsupportedDevice is { } name)
            text = $"“{name}” is connected, but its button layout is unknown. If it has a mode switch, try its XInput (Xbox) mode.";
        if (NoticeText.Text == (text ?? "") && _noticeUrl == url) return;
        NoticeText.Text = text ?? "";
        _noticeUrl = url;
        NoticeButton.Content = button;
        NoticeButton.Visibility = url == "" ? Visibility.Collapsed : Visibility.Visible;
        Notice.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Notice_Click(object sender, RoutedEventArgs e) => Open(_noticeUrl);

    // ---------------------------------------------------------------- saving

    /// <summary>Applies edits at once and writes them to disk shortly after.</summary>
    private void Changed()
    {
        _service.SetProfile(ProfileStore.Clone(_profile), false);
        _save.Stop();
        _save.Start();
    }

    private void SaveNow()
    {
        _save.Stop();
        TryDisk(() => _store.Save(_profile));
    }

    private void SaveSettings()
    {
        _settings.ActiveProfile = _profile.Id;
        TryDisk(() => _store.SaveSettings(_settings));
    }

    private bool TryDisk(Action action)
    {
        try { action(); _saveError = null; return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _saveError = "Could not save: " + ex.Message;
            return false;
        }
    }

    // ---------------------------------------------------------------- header

    private void ShowEnabled()
    {
        EnableButton.Content = _settings.Enabled ? "Stop remapping" : "Start remapping";
        EnableButton.SetResourceReference(StyleProperty, _settings.Enabled ? typeof(Button) : "AccentButtonStyle");
    }

    private void Enable_Click(object sender, RoutedEventArgs e)
    {
        _settings.Enabled = !_settings.Enabled;
        _service.SetEnabled(_settings.Enabled);
        ShowEnabled();
        SaveSettings();
    }

    private void DeviceBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || DeviceBox.SelectedIndex < 0 || _shownDevices is null) return;
        _settings.Controller = _shownDevices[DeviceBox.SelectedIndex].Key;
        _service.SelectDevice(_settings.Controller);
        SaveSettings();
    }

    private void FillProfiles()
    {
        bool was = _loading;
        _loading = true;
        ProfileBox.ItemsSource = _profiles.Select(p => p.Name).ToList();
        ProfileBox.SelectedIndex = _profiles.IndexOf(_profile);
        _loading = was;
    }

    private void ProfileBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && ProfileBox.SelectedIndex >= 0) UseProfile(_profiles[ProfileBox.SelectedIndex]);
    }

    private void UseProfile(Profile p)
    {
        if (_save.IsEnabled) SaveNow();
        _profile = p;
        _service.SetProfile(ProfileStore.Clone(p), true);
        FillProfiles();
        BuildPages();
        SaveSettings();
    }

    private void AddProfile(Profile p)
    {
        if (!TryDisk(() => _store.Save(p))) return;
        _profiles.Add(p);
        UseProfile(p);
    }

    private void NewProfile_Click(object sender, RoutedEventArgs e)
    {
        if (NameDialog.Ask(this, "New profile", "") is { } name) AddProfile(new Profile { Name = name });
    }

    private void DuplicateProfile_Click(object sender, RoutedEventArgs e)
    {
        if (NameDialog.Ask(this, "Duplicate profile", _profile.Name + " copy") is not { } name) return;
        var copy = ProfileStore.Clone(_profile);
        copy.Id = Guid.NewGuid().ToString("N");
        copy.Name = name;
        AddProfile(copy);
    }

    private void RenameProfile_Click(object sender, RoutedEventArgs e)
    {
        if (NameDialog.Ask(this, "Rename profile", _profile.Name) is not { } name) return;
        _profile.Name = name;
        SaveNow();
        FillProfiles();
    }

    private void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, $"Delete the profile “{_profile.Name}”? This cannot be undone.", "Delete profile",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        _save.Stop();
        var gone = _profile;
        if (!TryDisk(() => _store.Delete(gone))) return;
        _profiles.Remove(gone);
        if (_profiles.Count == 0) AddProfile(new Profile());
        else UseProfile(_profiles[0]);
    }

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != Tabs || Pad is null) return;
        EndCapture();
        Pad.Select(Tabs.SelectedIndex == 0 ? _selected : null);
    }

    // ---------------------------------------------------------------- pages

    private void BuildPages()
    {
        FillButtonList();
        BuildEditor();
        BuildSticks();
        BuildTriggers();
        BuildOutput();
    }

    private bool IsShown(PadInput i) =>
        i <= PadInput.Right || (_service.Current.AvailableInputs & (1u << (int)i)) != 0 || _profile.Bindings[i].Target != Targets.None;

    private void FillButtonList()
    {
        bool was = _loading;
        _loading = true;
        ButtonList.Items.Clear();
        foreach (var i in Enum.GetValues<PadInput>().Where(IsShown))
        {
            var item = new ListBoxItem { Tag = i, Content = RowFor(i) };
            System.Windows.Automation.AutomationProperties.SetName(item, $"{Labels.Input(i, _family)}: {Labels.Target(_profile.Bindings[i].Target)}");
            ButtonList.Items.Add(item);
        }
        _loading = was;
        if (!IsShown(_selected)) _selected = PadInput.A;
        MarkSelected();
    }

    private FrameworkElement RowFor(PadInput i)
    {
        var b = _profile.Bindings[i];
        bool changed = b.IsModified || b.Target != Profile.DefaultBinding(i).Target;
        string extra = (b.Turbo ? ", turbo" : "") + (b.Toggle ? ", toggle" : "");
        var row = new DockPanel();
        var target = new TextBlock { Text = Labels.Target(b.Target) + extra, Foreground = Ui.Brush(changed ? "Out" : "Muted"), TextTrimming = TextTrimming.CharacterEllipsis };
        var name = new TextBlock { Text = Labels.Input(i, _family), Width = 112, Foreground = Ui.Brush("Text") };
        row.Children.Add(name);
        row.Children.Add(target);
        return row;
    }

    private void MarkSelected()
    {
        bool was = _loading;
        _loading = true;
        foreach (ListBoxItem item in ButtonList.Items)
            if ((PadInput)item.Tag == _selected) { ButtonList.SelectedItem = item; ButtonList.ScrollIntoView(item); }
        _loading = was;
        Pad.Select(Tabs.SelectedIndex == 0 ? _selected : null);
    }

    private void ButtonList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && ButtonList.SelectedItem is ListBoxItem { Tag: PadInput i }) SelectInput(i);
    }

    private void SelectInput(PadInput i)
    {
        if (i == _selected || !IsShown(i)) return;
        _selected = i;
        MarkSelected();
        BuildEditor();
    }

    private void SetTarget(string target)
    {
        _profile.Bindings[_selected].Target = target;
        BindingChanged();
        BuildEditor();
    }

    private void BindingChanged()
    {
        foreach (ListBoxItem item in ButtonList.Items)
            if ((PadInput)item.Tag == _selected) item.Content = RowFor(_selected);
        Changed();
    }

    private void BuildEditor()
    {
        EndCapture();
        var b = _profile.Bindings[_selected];
        var e = Editor.Children;
        e.Clear();
        e.Add(Ui.Heading($"{Labels.Input(_selected, _family)} acts as {Labels.Target(b.Target)}"));

        void Section(string text) => e.Add(new TextBlock { Text = text, Foreground = Ui.Brush("Muted"), Margin = new Thickness(0, 12, 0, 6) });

        Section("Controller");
        // The tile groups are separate, so each one starts from the same current target.
        e.Add(Ui.Tiles(Enum.GetValues<PadInput>().Where(i => i <= PadInput.Right).Select(i => (Targets.Pad(i), Labels.Xbox(i))), b.Target, SetTarget));

        Section("Keyboard");
        bool isKey = Targets.TryKey(b.Target, out var vk);
        var capture = new Button { Content = isKey ? $"{Labels.KeyName(vk)}  (click to change)" : "Choose a key…" };
        capture.Click += (_, _) => { _capture = capture; capture.Content = "Press any key…"; };
        e.Add(capture);

        Section("Mouse");
        e.Add(Ui.Tiles(Targets.MouseActions.Select(m => (Targets.Mouse(m), Labels.Mouse(m))), b.Target, SetTarget));

        Section("Disable");
        e.Add(Ui.Tiles([(Targets.None, "Nothing")], b.Target, SetTarget));

        Section("Behaviour");
        FrameworkElement? rate = null;
        var checks = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        checks.Children.Add(Ui.Check("Turbo (repeat while held)", b.Turbo, v => { b.Turbo = v; rate!.Visibility = v ? Visibility.Visible : Visibility.Collapsed; BindingChanged(); }));
        checks.Children.Add(Ui.Check("Toggle (press on, press off)", b.Toggle, v => { b.Toggle = v; BindingChanged(); }));
        e.Add(checks);
        rate = Ui.Slider("Turbo speed", "How many presses per second while the button is held.", 1, 30, 1, b.TurboRate, v => $"{v:0} per second", v => { b.TurboRate = v; Changed(); });
        rate.Visibility = b.Turbo ? Visibility.Visible : Visibility.Collapsed;
        e.Add(rate);

        if (_selected is PadInput.LT or PadInput.RT)
            e.Add(Ui.Hint("The Triggers tab sets how far to pull before this counts as pressed.", 4));

        var foot = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        foot.Children.Add(Ui.Button("Reset this button", () => { _profile.Bindings[_selected] = Profile.DefaultBinding(_selected); BindingChanged(); BuildEditor(); }));
        foot.Children.Add(Ui.Button("Reset all buttons", () =>
        {
            if (MessageBox.Show(this, "Put every button in this profile back to its default?", "Reset all buttons", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
            _profile.Bindings.Clear();
            _profile.Normalize();
            Changed();
            FillButtonList();
            BuildEditor();
        }));
        e.Add(foot);
        var follow = Ui.Check("Select a button here by pressing it on the controller", _settings.SelectByPressing, v => { _settings.SelectByPressing = v; SaveSettings(); });
        follow.Margin = new Thickness(0, 14, 0, 0);
        e.Add(follow);
    }

    private void CaptureKey(object sender, KeyEventArgs e)
    {
        if (_capture is null) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk is > 0 and < 255) SetTarget(Targets.Key(vk));
    }

    private void EndCapture()
    {
        if (_capture is null) return;
        _capture = null;
        BuildEditor();
    }

    private static Panel[] Columns(Grid grid)
    {
        grid.Children.Clear();
        grid.ColumnDefinitions.Clear();
        var columns = new StackPanel[2];
        for (int i = 0; i < 2; i++)
        {
            if (i == 1) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            columns[i] = new StackPanel();
            Grid.SetColumn(columns[i], i * 2);
            grid.Children.Add(columns[i]);
        }
        return columns;
    }

    private static void Detach(FrameworkElement e) => (e.Parent as Panel)?.Children.Remove(e);

    private void BuildSticks()
    {
        foreach (var p in _stickPlots) Detach(p);
        var columns = Columns(SticksPage);
        for (int i = 0; i < 2; i++)
        {
            bool left = i == 0;
            var s = left ? _profile.LeftStick : _profile.RightStick;
            var c = columns[i].Children;
            c.Add(Ui.Heading(left ? "Left stick" : "Right stick"));
            c.Add(Ui.Hint("Acts as", 8, 0));
            c.Add(Ui.Combo(left ? "Left stick acts as" : "Right stick acts as",
                Enum.GetValues<StickMode>().Select(m => (m, Labels.StickMode(m))).ToList(), s.Mode, m => { s.Mode = m; Changed(); Later(BuildSticks); }));

            var plot = _stickPlots[i];
            plot.Height = 170;
            plot.Margin = new Thickness(0, 0, 0, 10);
            c.Add(plot);

            bool directions = s.Mode is StickMode.DPad or StickMode.Wasd or StickMode.Arrows;
            if (directions)
                c.Add(Ui.Slider("Press direction at", "How far to push before a direction counts as pressed.", 0.05, 0.95, 0.01, s.DirectionThreshold, Ui.Percent, v => { s.DirectionThreshold = v; Changed(); }));
            else if (s.Mode != StickMode.Off)
            {
                c.Add(Ui.Slider("Deadzone", "Movement inside this area is ignored. Raise it until a resting stick stops drifting.", 0, 0.6, 0.01, s.Deadzone, Ui.Percent, v => { s.Deadzone = v; Changed(); }));
                c.Add(Ui.Slider("Full output at", "Reach 100% before the stick hits its edge. Useful for worn sticks.", 0.65, 1, 0.01, s.FullAt, Ui.Percent, v => { s.FullAt = v; Changed(); }));
                if (s.Mode == StickMode.Mouse)
                    c.Add(Ui.Slider("Mouse speed", "Pixels per second with the stick fully tilted.", 100, 4000, 50, s.MouseSpeed, v => $"{v:0} px/s", v => { s.MouseSpeed = v; Changed(); }));
                else
                    c.Add(Ui.Slider("Anti-deadzone", "Skips the start of the output range, to cancel a deadzone built into the game.", 0, 0.5, 0.01, s.AntiDeadzone, Ui.Percent, v => { s.AntiDeadzone = v; Changed(); }));
                c.Add(Ui.Slider("Response curve", "1.0 is linear. Higher gives finer control near the centre; lower reacts faster.", 0.4, 3, 0.1, s.Curve, v => $"{v:0.0}", v => { s.Curve = v; Changed(); }));
                c.Add(Ui.Hint("Deadzone shape", 2, 6));
                c.Add(Ui.Tiles([(DeadzoneShape.Radial, "Circle"), (DeadzoneShape.Axial, "Cross (per axis)")], s.Shape, v => { s.Shape = v; Changed(); }));
            }
            if (s.Mode != StickMode.Off)
            {
                var checks = new WrapPanel { Margin = new Thickness(0, 4, 0, 10) };
                checks.Children.Add(Ui.Check("Invert left/right", s.InvertX, v => { s.InvertX = v; Changed(); }));
                checks.Children.Add(Ui.Check("Invert up/down", s.InvertY, v => { s.InvertY = v; Changed(); }));
                c.Add(checks);
            }
            c.Add(Ui.Button(left ? "Reset left stick" : "Reset right stick", () =>
            {
                if (left) _profile.LeftStick = new() { Mode = StickMode.LeftStick };
                else _profile.RightStick = new() { Mode = StickMode.RightStick };
                Changed();
                BuildSticks();
            }));
        }
    }

    private void BuildTriggers()
    {
        foreach (var p in _triggerPlots) Detach(p);
        var columns = Columns(TriggersPage);
        for (int i = 0; i < 2; i++)
        {
            bool left = i == 0;
            var t = left ? _profile.LeftTrigger : _profile.RightTrigger;
            var c = columns[i].Children;
            c.Add(Ui.Heading(left ? "Left trigger" : "Right trigger"));
            var mode = Ui.Tiles([(false, "Analog"), (true, "Digital (on/off)")], t.Digital, v => { t.Digital = v; Changed(); Later(BuildTriggers); });
            mode.Margin = new Thickness(0, 10, 0, 6);
            c.Add(mode);

            var plot = _triggerPlots[i];
            plot.Height = 170;
            plot.Margin = new Thickness(0, 0, 0, 6);
            c.Add(plot);
            c.Add(Ui.Hint("Across: how far you pull. Up: what the game gets.", 0, 12));

            var activation = Ui.Slider(t.Digital ? "Turns on at" : "Counts as pressed at",
                "How far to pull before the trigger is on. Also used when a trigger is mapped to a button or key.",
                0.01, 1, 0.01, t.ActivationPoint, Ui.Percent, v => { t.ActivationPoint = v; Changed(); });
            if (t.Digital) c.Add(activation);
            else
            {
                c.Add(Ui.Slider("Deadzone", "Pull inside this range is ignored.", 0, 0.6, 0.01, t.Deadzone, Ui.Percent, v => { t.Deadzone = v; Changed(); }));
                c.Add(Ui.Slider("Full output at", "Reach 100% before the trigger is fully pulled.", 0.65, 1, 0.01, t.FullAt, Ui.Percent, v => { t.FullAt = v; Changed(); }));
                c.Add(Ui.Slider("Anti-deadzone", "Skips the start of the output range, to cancel a deadzone built into the game.", 0, 0.5, 0.01, t.AntiDeadzone, Ui.Percent, v => { t.AntiDeadzone = v; Changed(); }));
                c.Add(Ui.Slider("Response curve", "1.0 is linear. Higher is gentler at the start of the pull.", 0.4, 3, 0.1, t.Curve, v => $"{v:0.0}", v => { t.Curve = v; Changed(); }));
                c.Add(activation);
                c.Add(Ui.Hint("“Counts as pressed” only matters when this trigger is mapped to a button, key or click."));
            }
            c.Add(Ui.Button(left ? "Reset left trigger" : "Reset right trigger", () =>
            {
                if (left) _profile.LeftTrigger = new();
                else _profile.RightTrigger = new();
                Changed();
                BuildTriggers();
            }));
        }
    }

    private void BuildOutput()
    {
        var c = OutputPage.Children;
        c.Clear();
        c.Add(Ui.Heading("Virtual controller"));
        c.Add(Ui.Hint("Games see an Xbox 360 controller carrying your changes. Turn it off for profiles that only use the keyboard and mouse.", 6));
        c.Add(Ui.Check("Create a virtual Xbox controller for this profile", _profile.VirtualPad, v => { _profile.VirtualPad = v; Changed(); }));
        var rumble = Ui.Slider("Rumble strength", "Scales the vibration games send back to your controller.", 0, 1, 0.05, _profile.Rumble, Ui.Percent, v => { _profile.Rumble = v; Changed(); });
        rumble.Margin = new Thickness(0, 14, 0, 26);
        c.Add(rumble);

        bool hidHide = File.Exists(HidHideApp);
        c.Add(Ui.Heading("If a game reacts twice"));
        c.Add(Ui.Hint("Your real controller stays visible next to the virtual one, so some games read both or pick the wrong one. " +
                      "HidHide, a free driver, hides the real controller from games. " +
                      (hidHide
                          ? "It is installed. In HidHide, add MyControllerX.exe on the Applications tab first, then tick your controller on the Devices tab and enable hiding."
                          : "After installing it, add MyControllerX.exe on its Applications tab first, then tick your controller on the Devices tab."), 6, 10));
        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 26) };
        row.Children.Add(Ui.Button(hidHide ? "Open HidHide" : "Get HidHide", () => Open(hidHide ? HidHideApp : HidHideUrl)));
        c.Add(row);

        c.Add(Ui.Heading("Profile files"));
        c.Add(Ui.Hint("Each profile is one file. Copy it to back it up or share it. Added files appear after a restart.", 6, 10));
        row = new WrapPanel();
        row.Children.Add(Ui.Button("Open profile folder", () => Open(_store.ProfilesFolder)));
        c.Add(row);
    }

    /// <summary>Rebuilding a page from inside one of its own controls' events must wait until the event ends.</summary>
    private void Later(Action action) => Dispatcher.BeginInvoke(action);

    private void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show(this, "Could not open " + target + "\n\n" + ex.Message, "MyControllerX"); }
    }
}
