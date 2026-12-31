using System.Collections.Concurrent;
using System.Diagnostics;
using Nefarius.ViGEm.Client.Exceptions;
using SDL;
using static SDL.SDL3;

namespace MyControllerX.Core;

public sealed record DeviceInfo(uint Id, string Key, string Name, PadFamily Family);

/// <summary>An immutable picture of what the engine is doing, for the interface to display.</summary>
public sealed record Snapshot(
    IReadOnlyList<DeviceInfo> Devices, DeviceInfo? Active, uint AvailableInputs,
    PadState Raw, PadState Output, bool Running, int? VirtualSlot, int UpdatesPerSecond,
    string? Error, string? UnsupportedDevice)
{
    public static readonly Snapshot Empty = new([], null, 0, default, default, false, null, 0, null, null);
}

/// <summary>Owns the thread that reads the controller, runs the mapping and drives the outputs.</summary>
public sealed unsafe class ControllerService : IDisposable
{
    private readonly Thread _thread;
    private readonly ConcurrentQueue<Action> _commands = new();
    private readonly MappingEngine _engine = new();
    private readonly InputSender _sender = new();
    private readonly string? _extraMappings;
    private volatile bool _stop;
    private volatile Snapshot _snapshot = Snapshot.Empty;

    // Everything below is touched only by the engine thread.
    private Profile _profile = new();
    private bool _enabled;
    private string? _preferredKey;
    private SDL_Gamepad* _pad;
    private DeviceInfo? _active;
    private uint _available;
    private List<DeviceInfo> _devices = [];
    private string? _unsupported;
    private VirtualPad? _virtual;
    /// <summary>SDL ids that are (or were) our own virtual controller. SDL lists it briefly after it is removed.</summary>
    private readonly HashSet<uint> _own = [];
    private string? _error;
    private double _retryAt;
    private int _rumbleSent;
    private double _rumbleAt;

    public Snapshot Current => _snapshot;

    public ControllerService(string? extraMappingsFile = null)
    {
        _extraMappings = extraMappingsFile;
        _thread = new Thread(Run) { IsBackground = true, Name = "Controller engine", Priority = ThreadPriority.AboveNormal };
    }

    public void Start() => _thread.Start();

    /// <summary>Takes ownership of <paramref name="profile"/>; pass a copy if you keep editing it.</summary>
    public void SetProfile(Profile profile, bool resetState) => _commands.Enqueue(() =>
    {
        _profile = profile;
        if (resetState) _engine.Reset();
        _retryAt = 0;
    });

    public void SetEnabled(bool enabled) => _commands.Enqueue(() =>
    {
        _enabled = enabled;
        _engine.Reset();
        _retryAt = 0;
        _error = null;
    });

    public void SelectDevice(string? key) => _commands.Enqueue(() =>
    {
        _preferredKey = key;
        RefreshDevices();
    });

    public void Dispose()
    {
        _stop = true;
        if (_thread.IsAlive) _thread.Join(3000);
    }

    private void Run()
    {
        try { Loop(); }
        catch (Exception ex) { _snapshot = Snapshot.Empty with { Error = "The controller engine stopped: " + ex.Message }; }
        finally
        {
            _sender.ReleaseAll();
            ClosePad();
            _virtual?.Dispose();
            SDL_Quit();
        }
    }

    private void Loop()
    {
        // One backend per controller type: XInput for Xbox pads, HIDAPI for PlayStation/Switch, DirectInput for the rest.
        // XInput also reports slot numbers, which is how our own virtual controller is recognised and skipped.
        SDL_SetHint("SDL_JOYSTICK_ALLOW_BACKGROUND_EVENTS"u8, "1"u8);
        SDL_SetHint("SDL_JOYSTICK_RAWINPUT"u8, "0"u8);
        SDL_SetHint("SDL_JOYSTICK_WGI"u8, "0"u8);
        SDL_SetHint("SDL_JOYSTICK_GAMEINPUT"u8, "0"u8);
        SDL_SetHint("SDL_XINPUT_ENABLED"u8, "1"u8);
        SDL_SetHint("SDL_JOYSTICK_THREAD"u8, "1"u8);
        if (!SDL_Init(SDL_InitFlags.SDL_INIT_GAMEPAD))
            throw new InvalidOperationException(SDL_GetError());
        if (_extraMappings is not null && File.Exists(_extraMappings)) SDL_AddGamepadMappingsFromFile(_extraMappings);

        RefreshDevices();
        var clock = Stopwatch.StartNew();
        double last = 0, rateFrom = 0;
        int ticks = 0, rate = 0;

        while (!_stop)
        {
            while (_commands.TryDequeue(out var command)) command();

            bool devicesChanged = false;
            SDL_Event e;
            while (SDL_PollEvent(&e))
                devicesChanged |= e.Type is SDL_EventType.SDL_EVENT_JOYSTICK_ADDED or SDL_EventType.SDL_EVENT_JOYSTICK_REMOVED;
            if (devicesChanged) RefreshDevices();

            double now = clock.Elapsed.TotalSeconds;
            // After a stall or sleep, do not turn the gap into one huge mouse jump.
            double dt = Math.Min(now - last, 0.05);
            last = now;

            var raw = _pad != null ? ReadPad() : default;
            bool running = _enabled && _pad != null;
            UpdateVirtualPad(running && _profile.VirtualPad, now);

            var output = default(PadState);
            if (running)
            {
                var frame = _engine.Process(raw, _profile, dt);
                output = frame.Pad;
                _sender.Apply(frame);
                _virtual?.Send(output);
                UpdateRumble(now);
            }
            else _sender.ReleaseAll();

            ticks++;
            if (now - rateFrom >= 1)
            {
                rate = (int)Math.Round(ticks / (now - rateFrom));
                ticks = 0;
                rateFrom = now;
            }
            _snapshot = new Snapshot(_devices, _active, _available, raw, output, running, _virtual?.Slot, rate, _error, _unsupported);

            SDL_DelayNS(_pad != null ? 1_000_000u : 15_000_000u);
        }
    }

    private void RefreshDevices()
    {
        var found = new List<DeviceInfo>();
        string? unsupported = null;
        string? ownPath = _virtual is null ? null : "XInput#" + _virtual.Slot;

        using (var ids = SDL_GetJoysticks())
        {
            for (int i = 0; ids is not null && i < ids.Count; i++)
            {
                var id = ids[i];
                string path = SDL_GetJoystickPathForID(id) ?? "";
                if (path == ownPath) _own.Add((uint)id);
                if (_own.Contains((uint)id)) continue;
                string name = SDL_GetJoystickNameForID(id) ?? "Controller";
                if (!SDL_IsGamepad(id)) { unsupported = name; continue; }

                var family = SDL_GetGamepadTypeForID(id) switch
                {
                    SDL_GamepadType.SDL_GAMEPAD_TYPE_PS3 or SDL_GamepadType.SDL_GAMEPAD_TYPE_PS4 or SDL_GamepadType.SDL_GAMEPAD_TYPE_PS5 => PadFamily.PlayStation,
                    SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_PRO or SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_LEFT
                        or SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_RIGHT or SDL_GamepadType.SDL_GAMEPAD_TYPE_NINTENDO_SWITCH_JOYCON_PAIR => PadFamily.Nintendo,
                    _ => PadFamily.Xbox,
                };
                string key = $"{SDL_GetJoystickVendorForID(id):X4}:{SDL_GetJoystickProductForID(id):X4}:{path}";
                string shown = SDL_GetGamepadNameForID(id) ?? name;
                // SDL only knows the slot number for unbranded Xbox-compatible pads.
                if (shown.StartsWith("XInput Controller")) shown = "Xbox-compatible controller" + shown["XInput Controller".Length..];
                found.Add(new DeviceInfo((uint)id, key, shown, family));
            }
        }

        _devices = found;
        _unsupported = found.Count == 0 ? unsupported : null;
        // Stay on the current controller unless the user picked another or it went away.
        var next = found.FirstOrDefault(d => d.Key == _preferredKey)
                   ?? found.FirstOrDefault(d => d.Id == _active?.Id)
                   ?? found.FirstOrDefault(d => _preferredKey is { Length: > 9 } k && d.Key.StartsWith(k[..10])) // same model, other port
                   ?? found.FirstOrDefault();
        if (next?.Id == _active?.Id) return;

        ClosePad();
        _engine.Reset();
        if (next is null) return;
        _pad = SDL_OpenGamepad((SDL_JoystickID)next.Id);
        if (_pad == null) { _error = "Could not open the controller: " + SDL_GetError(); return; }
        _active = next;
        _available = 0;
        foreach (var (button, input) in ButtonMap)
            if (SDL_GamepadHasButton(_pad, button)) _available |= 1u << (int)input;
        _available |= 1u << (int)PadInput.LT | 1u << (int)PadInput.RT;
    }

    private void ClosePad()
    {
        if (_pad != null) SDL_CloseGamepad(_pad);
        _pad = null;
        _active = null;
        _available = 0;
        _rumbleSent = 0;
    }

    private void UpdateVirtualPad(bool wanted, double now)
    {
        if (!wanted)
        {
            // Survive a brief unplug without games seeing the virtual controller vanish.
            if (_virtual is not null && (!_enabled || !_profile.VirtualPad)) { _virtual.Dispose(); _virtual = null; RefreshDevices(); }
            else _virtual?.Send(default);
            return;
        }
        if (_virtual is not null || now < _retryAt) return;
        try
        {
            _virtual = new VirtualPad();
            _error = null;
            RefreshDevices();
        }
        catch (VigemBusNotFoundException)
        {
            _error = "The ViGEmBus driver is not installed, so games cannot see the remapped controller.";
        }
        catch (Exception ex)
        {
            _error = "Could not create the virtual controller: " + ex.Message;
        }
        _retryAt = now + 5;
    }

    private void UpdateRumble(double now)
    {
        int wanted = _virtual is null ? 0
            : (int)(_virtual.RumbleLarge * _profile.Rumble) << 8 | (int)(_virtual.RumbleSmall * _profile.Rumble);
        // Rumble expires by itself, so a held value is renewed.
        if (wanted == _rumbleSent && (wanted == 0 || now - _rumbleAt < 1)) return;
        SDL_RumbleGamepad(_pad, (ushort)((wanted >> 8) * 257), (ushort)((wanted & 0xFF) * 257), 2000);
        _rumbleSent = wanted;
        _rumbleAt = now;
    }

    private PadState ReadPad()
    {
        var s = new PadState
        {
            LX = Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTX),
            LY = -Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFTY),
            RX = Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTX),
            RY = -Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHTY),
            LT = Math.Max(0, Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_LEFT_TRIGGER)),
            RT = Math.Max(0, Axis(SDL_GamepadAxis.SDL_GAMEPAD_AXIS_RIGHT_TRIGGER)),
        };
        foreach (var (button, input) in ButtonMap)
            if (SDL_GetGamepadButton(_pad, button)) s.Set(input);
        return s;
    }

    private float Axis(SDL_GamepadAxis axis)
    {
        short v = SDL_GetGamepadAxis(_pad, axis);
        return v < 0 ? v / 32768f : v / 32767f;
    }

    private static readonly (SDL_GamepadButton, PadInput)[] ButtonMap =
    [
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH, PadInput.A),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_EAST, PadInput.B),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_WEST, PadInput.X),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_NORTH, PadInput.Y),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_SHOULDER, PadInput.LB),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_SHOULDER, PadInput.RB),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_BACK, PadInput.Back),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_START, PadInput.Start),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_GUIDE, PadInput.Guide),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_STICK, PadInput.LS),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_STICK, PadInput.RS),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_UP, PadInput.Up),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_DOWN, PadInput.Down),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_LEFT, PadInput.Left),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_DPAD_RIGHT, PadInput.Right),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_PADDLE1, PadInput.Paddle1),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_PADDLE1, PadInput.Paddle2),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_RIGHT_PADDLE2, PadInput.Paddle3),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_LEFT_PADDLE2, PadInput.Paddle4),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_MISC1, PadInput.Misc),
        (SDL_GamepadButton.SDL_GAMEPAD_BUTTON_TOUCHPAD, PadInput.Touchpad),
    ];
}
