namespace MyControllerX.Core;

/// <summary>What should be held or moved after one tick.</summary>
public sealed class OutputFrame
{
    public PadState Pad;
    public readonly HashSet<ushort> Keys = [];
    public readonly HashSet<string> MouseButtons = [];
    public int MouseDX, MouseDY, WheelClicks;

    public void Clear()
    {
        Pad = default;
        Keys.Clear();
        MouseButtons.Clear();
        MouseDX = MouseDY = WheelClicks = 0;
    }
}

/// <summary>Turns physical controller state into output according to a profile. No I/O, so it can be unit tested.</summary>
public sealed class MappingEngine
{
    private const double WheelInterval = 0.08;
    private static readonly PadInput[] Inputs = Enum.GetValues<PadInput>();

    private struct ButtonMemory { public bool WasDown, Latched; public double HeldFor, WheelTimer; }

    private readonly ButtonMemory[] _memory = new ButtonMemory[Inputs.Length];
    private readonly bool[] _triggerOn = new bool[2];
    private double _mouseX, _mouseY;
    private readonly OutputFrame _frame = new();

    /// <summary>Forgets held, toggled and turbo state. Call when the profile or the controller changes.</summary>
    public void Reset()
    {
        Array.Clear(_memory);
        Array.Clear(_triggerOn);
        _mouseX = _mouseY = 0;
    }

    /// <summary>The returned frame is reused by the next call.</summary>
    public OutputFrame Process(in PadState raw, Profile p, double dt)
    {
        var f = _frame;
        f.Clear();

        foreach (var input in Inputs)
        {
            bool down;
            double analog;
            if (input is PadInput.LT or PadInput.RT)
            {
                bool left = input == PadInput.LT;
                var s = left ? p.LeftTrigger : p.RightTrigger;
                double value = left ? raw.LT : raw.RT;
                down = _triggerOn[left ? 0 : 1] = IsTriggerOn(value, s.ActivationPoint, _triggerOn[left ? 0 : 1]);
                analog = s.Digital ? (down ? 1 : 0) : ShapeTrigger(value, s);
            }
            else
            {
                down = raw.Has(input);
                analog = down ? 1 : 0;
            }
            ApplyBinding(f, p.Bindings[input], ref _memory[(int)input], down, analog, dt);
        }

        ApplyStick(f, raw.LX, raw.LY, p.LeftStick, dt);
        ApplyStick(f, raw.RX, raw.RY, p.RightStick, dt);

        f.MouseDX = TakeWhole(ref _mouseX);
        f.MouseDY = TakeWhole(ref _mouseY);
        return f;
    }

    private static void ApplyBinding(OutputFrame f, Binding b, ref ButtonMemory m, bool down, double analog, double dt)
    {
        bool isTriggerTarget = b.Target is "pad:LT" or "pad:RT";
        bool active = down;

        if (b.Toggle)
        {
            if (down && !m.WasDown) m.Latched = !m.Latched;
            active = m.Latched;
            analog = active ? 1 : 0;
        }
        else if (b.Turbo && isTriggerTarget)
        {
            // Analog travel below the activation point must still start the pulses.
            active = analog > 0;
        }
        m.WasDown = down;

        if (active)
        {
            if (b.Turbo)
            {
                // Starts in the "on" half so a quick tap always registers.
                bool on = m.HeldFor * b.TurboRate % 1.0 < 0.5;
                if (!on) { active = false; analog = 0; }
            }
            m.HeldFor += dt;
        }
        else m.HeldFor = 0;

        if (Targets.TryPad(b.Target, out var pad))
        {
            if (pad == PadInput.LT) f.Pad.LT = Math.Max(f.Pad.LT, (float)analog);
            else if (pad == PadInput.RT) f.Pad.RT = Math.Max(f.Pad.RT, (float)analog);
            else if (active) f.Pad.Set(pad);
        }
        else if (Targets.TryKey(b.Target, out var vk))
        {
            if (active) f.Keys.Add(vk);
        }
        else if (Targets.TryMouse(b.Target, out var action))
        {
            if (action is "WheelUp" or "WheelDown")
            {
                if (!active) { m.WheelTimer = 0; return; }
                if (m.WheelTimer <= 0)
                {
                    f.WheelClicks += action == "WheelUp" ? 1 : -1;
                    m.WheelTimer += WheelInterval;
                }
                m.WheelTimer -= dt;
            }
            else if (active) f.MouseButtons.Add(action);
        }
    }

    private void ApplyStick(OutputFrame f, float rawX, float rawY, StickSettings s, double dt)
    {
        if (s.Mode == StickMode.Off) return;

        if (s.Mode is StickMode.DPad or StickMode.Wasd or StickMode.Arrows)
        {
            double x = s.InvertX ? -rawX : rawX, y = s.InvertY ? -rawY : rawY;
            double mag = Math.Sqrt(x * x + y * y);
            if (mag < s.DirectionThreshold) return;
            // Eight equal 45-degree sectors.
            const double sector = 0.38268343236; // sin(22.5 deg)
            if (y / mag > sector) Direction(f, s.Mode, 0);
            if (x / mag < -sector) Direction(f, s.Mode, 1);
            if (y / mag < -sector) Direction(f, s.Mode, 2);
            if (x / mag > sector) Direction(f, s.Mode, 3);
            return;
        }

        var (ox, oy) = ShapeStick(rawX, rawY, s);
        if (s.Mode == StickMode.Mouse)
        {
            _mouseX += ox * s.MouseSpeed * dt;
            _mouseY -= oy * s.MouseSpeed * dt;
        }
        else if (s.Mode == StickMode.LeftStick) Merge(ref f.Pad.LX, ref f.Pad.LY, ox, oy);
        else Merge(ref f.Pad.RX, ref f.Pad.RY, ox, oy);
    }

    private static void Direction(OutputFrame f, StickMode mode, int i)
    {
        if (mode == StickMode.DPad)
            f.Pad.Set(i switch { 0 => PadInput.Up, 1 => PadInput.Left, 2 => PadInput.Down, _ => PadInput.Right });
        else if (mode == StickMode.Wasd) f.Keys.Add("WASD"[i]);
        else f.Keys.Add((ushort)(i switch { 0 => 0x26, 1 => 0x25, 2 => 0x28, _ => 0x27 }));
    }

    /// <summary>If both sticks drive the same output, the one pushed further wins.</summary>
    private static void Merge(ref float x, ref float y, double nx, double ny)
    {
        if (nx * nx + ny * ny <= x * x + y * y) return;
        x = (float)nx;
        y = (float)ny;
    }

    private static int TakeWhole(ref double v)
    {
        int whole = (int)v;
        v -= whole;
        return whole;
    }

    /// <summary>Releases slightly below the activation point so a finger resting there does not chatter.</summary>
    public static bool IsTriggerOn(double value, double activation, bool wasOn) =>
        value >= (wasOn ? Math.Max(activation - 0.04, activation * 0.5) : activation);

    public static double ShapeTrigger(double value, TriggerSettings s) =>
        Shape(value, s.Deadzone, s.FullAt, s.AntiDeadzone, s.Curve);

    public static (double X, double Y) ShapeStick(double x, double y, StickSettings s)
    {
        if (s.InvertX) x = -x;
        if (s.InvertY) y = -y;

        if (s.Shape == DeadzoneShape.Axial) return (Axis(x, s), Axis(y, s));

        double mag = Math.Sqrt(x * x + y * y);
        if (mag <= 0) return (0, 0);
        // Many sticks exceed 1.0 on diagonals; keep that excess so an untouched profile is a true pass-through.
        double target = Shape(Math.Min(mag, 1), s.Deadzone, s.FullAt, s.AntiDeadzone, s.Curve) * Math.Max(mag, 1);
        return (Math.Clamp(x / mag * target, -1, 1), Math.Clamp(y / mag * target, -1, 1));
    }

    private static double Axis(double v, StickSettings s) =>
        Math.Sign(v) * Shape(Math.Abs(v), s.Deadzone, s.FullAt, s.AntiDeadzone, s.Curve);

    private static double Shape(double v, double deadzone, double fullAt, double anti, double curve)
    {
        if (v <= deadzone) return 0;
        double t = Math.Clamp((v - deadzone) / Math.Max(fullAt - deadzone, 0.001), 0, 1);
        return anti + (1 - anti) * Math.Pow(t, curve);
    }
}
