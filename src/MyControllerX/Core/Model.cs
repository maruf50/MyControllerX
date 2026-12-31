using System.Text.Json.Serialization;

namespace MyControllerX.Core;

/// <summary>Every digital-style control on the physical controller. Face buttons are positional (A = bottom).</summary>
public enum PadInput
{
    A, B, X, Y, LB, RB, LT, RT, Back, Start, Guide, LS, RS,
    Up, Down, Left, Right,
    Paddle1, Paddle2, Paddle3, Paddle4, Misc, Touchpad,
}

public enum StickMode { LeftStick, RightStick, DPad, Wasd, Arrows, Mouse, Off }
public enum DeadzoneShape { Radial, Axial }
public enum PadFamily { Xbox, PlayStation, Nintendo }

/// <summary>State of a gamepad. Axes are -1..1 with Y pointing up; triggers are 0..1.</summary>
public struct PadState
{
    public uint Buttons;
    public float LX, LY, RX, RY, LT, RT;

    public readonly bool Has(PadInput b) => (Buttons & (1u << (int)b)) != 0;
    public void Set(PadInput b) => Buttons |= 1u << (int)b;
}

public sealed class Binding
{
    /// <summary>"pad:A", "key:65" (virtual-key code), "mouse:Left" or "none".</summary>
    public string Target { get; set; } = Targets.None;
    public bool Turbo { get; set; }
    public double TurboRate { get; set; } = 10;
    /// <summary>Press once to hold, press again to release.</summary>
    public bool Toggle { get; set; }

    [JsonIgnore] public bool IsModified => Turbo || Toggle;
}

public sealed class StickSettings
{
    public StickMode Mode { get; set; }
    public double Deadzone { get; set; } = 0.08;
    /// <summary>Physical deflection at which the output reaches 100%.</summary>
    public double FullAt { get; set; } = 1.0;
    /// <summary>Output starts here as soon as the stick leaves the deadzone; cancels a game's own deadzone.</summary>
    public double AntiDeadzone { get; set; }
    /// <summary>Exponent. 1 is linear, above 1 is finer near the centre.</summary>
    public double Curve { get; set; } = 1.0;
    public DeadzoneShape Shape { get; set; } = DeadzoneShape.Radial;
    public bool InvertX { get; set; }
    public bool InvertY { get; set; }
    /// <summary>Deflection needed before a direction counts as pressed (D-pad and key modes).</summary>
    public double DirectionThreshold { get; set; } = 0.5;
    /// <summary>Pixels per second at full tilt (mouse mode).</summary>
    public double MouseSpeed { get; set; } = 1200;
}

public sealed class TriggerSettings
{
    public double Deadzone { get; set; }
    public double FullAt { get; set; } = 1.0;
    public double AntiDeadzone { get; set; }
    public double Curve { get; set; } = 1.0;
    /// <summary>When set the trigger is a switch: 0% until the activation point, then 100%.</summary>
    public bool Digital { get; set; }
    public double ActivationPoint { get; set; } = 0.25;
}

public sealed class Profile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Default";
    public Dictionary<PadInput, Binding> Bindings { get; set; } = [];
    public StickSettings LeftStick { get; set; } = new() { Mode = StickMode.LeftStick };
    public StickSettings RightStick { get; set; } = new() { Mode = StickMode.RightStick };
    public TriggerSettings LeftTrigger { get; set; } = new();
    public TriggerSettings RightTrigger { get; set; } = new();
    /// <summary>Present an Xbox 360 controller to games. Turn off for keyboard/mouse-only profiles.</summary>
    public bool VirtualPad { get; set; } = true;
    public double Rumble { get; set; } = 1.0;

    public Profile() => Normalize();

    /// <summary>Fills in missing entries and clamps values, so a hand-edited file cannot break the engine.</summary>
    public Profile Normalize()
    {
        Bindings ??= [];
        foreach (var input in Enum.GetValues<PadInput>())
        {
            if (!Bindings.TryGetValue(input, out var b) || b is null) Bindings[input] = DefaultBinding(input);
            else
            {
                if (!Targets.IsValid(b.Target)) b.Target = DefaultBinding(input).Target;
                b.TurboRate = Clamp(b.TurboRate, 1, 30, 10);
            }
        }
        LeftStick ??= new() { Mode = StickMode.LeftStick };
        RightStick ??= new() { Mode = StickMode.RightStick };
        LeftTrigger ??= new();
        RightTrigger ??= new();
        foreach (var s in new[] { LeftStick, RightStick })
        {
            s.Deadzone = Clamp(s.Deadzone, 0, 0.9, 0.08);
            s.FullAt = Clamp(s.FullAt, s.Deadzone + 0.05, 1, 1);
            s.AntiDeadzone = Clamp(s.AntiDeadzone, 0, 0.9, 0);
            s.Curve = Clamp(s.Curve, 0.3, 4, 1);
            s.DirectionThreshold = Clamp(s.DirectionThreshold, 0.05, 0.95, 0.5);
            s.MouseSpeed = Clamp(s.MouseSpeed, 100, 5000, 1200);
        }
        foreach (var t in new[] { LeftTrigger, RightTrigger })
        {
            t.Deadzone = Clamp(t.Deadzone, 0, 0.9, 0);
            t.FullAt = Clamp(t.FullAt, t.Deadzone + 0.05, 1, 1);
            t.AntiDeadzone = Clamp(t.AntiDeadzone, 0, 0.9, 0);
            t.Curve = Clamp(t.Curve, 0.3, 4, 1);
            t.ActivationPoint = Clamp(t.ActivationPoint, 0.01, 1, 0.25);
        }
        Rumble = Clamp(Rumble, 0, 1, 1);
        if (string.IsNullOrWhiteSpace(Name)) Name = "Unnamed";
        return this;
    }

    private static double Clamp(double v, double lo, double hi, double fallback) =>
        double.IsFinite(v) ? Math.Clamp(v, lo, hi) : fallback;

    public static Binding DefaultBinding(PadInput input) => new()
    {
        Target = input <= PadInput.Right ? Targets.Pad(input) : Targets.None,
    };
}

/// <summary>Parses and formats binding targets.</summary>
public static class Targets
{
    public const string None = "none";
    public static readonly string[] MouseActions = ["Left", "Right", "Middle", "X1", "X2", "WheelUp", "WheelDown"];

    public static string Pad(PadInput i) => "pad:" + i;
    public static string Key(int vk) => "key:" + vk;
    public static string Mouse(string action) => "mouse:" + action;

    public static bool TryPad(string t, out PadInput input)
    {
        input = default;
        return t.StartsWith("pad:") && Enum.TryParse(t.AsSpan(4), out input) && input is >= PadInput.A and <= PadInput.Right;
    }

    public static bool TryKey(string t, out ushort vk)
    {
        vk = 0;
        return t.StartsWith("key:") && ushort.TryParse(t.AsSpan(4), out vk) && vk is > 0 and < 255;
    }

    public static bool TryMouse(string t, out string action)
    {
        action = t.StartsWith("mouse:") ? t[6..] : "";
        return MouseActions.Contains(action);
    }

    public static bool IsValid(string? t) =>
        t is not null && (t == None || TryPad(t, out _) || TryKey(t, out _) || TryMouse(t, out _));
}
