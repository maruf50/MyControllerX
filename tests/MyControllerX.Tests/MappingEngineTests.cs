using MyControllerX.Core;

namespace MyControllerX.Tests;

public class MappingEngineTests
{
    private readonly MappingEngine _engine = new();
    private readonly Profile _profile = new();

    private OutputFrame Tick(PadState s, double dt = 0.001) => _engine.Process(s, _profile, dt);
    private static PadState Press(params PadInput[] inputs)
    {
        var s = new PadState();
        foreach (var i in inputs) s.Set(i);
        return s;
    }

    [Fact]
    public void Default_profile_passes_every_button_through()
    {
        for (var i = PadInput.A; i <= PadInput.Right; i++)
        {
            if (i is PadInput.LT or PadInput.RT) continue;
            Assert.Equal(1u << (int)i, Tick(Press(i)).Pad.Buttons);
        }
    }

    [Fact]
    public void Remapped_button_no_longer_sends_the_original()
    {
        _profile.Bindings[PadInput.A].Target = "pad:B";
        var f = Tick(Press(PadInput.A));
        Assert.True(f.Pad.Has(PadInput.B));
        Assert.False(f.Pad.Has(PadInput.A));
    }

    [Fact]
    public void Button_can_send_key_mouse_trigger_or_nothing()
    {
        _profile.Bindings[PadInput.A].Target = "key:32";
        _profile.Bindings[PadInput.B].Target = "mouse:Left";
        _profile.Bindings[PadInput.X].Target = "pad:RT";
        _profile.Bindings[PadInput.Y].Target = "none";
        var f = Tick(Press(PadInput.A, PadInput.B, PadInput.X, PadInput.Y));
        Assert.Equal([(ushort)32], f.Keys);
        Assert.Equal(["Left"], f.MouseButtons);
        Assert.Equal(1f, f.Pad.RT);
        Assert.Equal(0u, f.Pad.Buttons);
    }

    [Theory]
    [InlineData(0.00, 0.0)]
    [InlineData(0.20, 0.0)]
    [InlineData(0.50, 0.5)]
    [InlineData(0.80, 1.0)]
    [InlineData(1.00, 1.0)]
    public void Trigger_deadzone_and_full_point_rescale_travel(double input, double expected)
    {
        _profile.LeftTrigger.Deadzone = 0.2;
        _profile.LeftTrigger.FullAt = 0.8;
        Assert.Equal(expected, Tick(new PadState { LT = (float)input }).Pad.LT, 3);
    }

    [Fact]
    public void Digital_trigger_is_all_or_nothing_with_hysteresis()
    {
        _profile.RightTrigger.Digital = true;
        _profile.RightTrigger.ActivationPoint = 0.3;
        Assert.Equal(0f, Tick(new PadState { RT = 0.29f }).Pad.RT);
        Assert.Equal(1f, Tick(new PadState { RT = 0.31f }).Pad.RT);
        Assert.Equal(1f, Tick(new PadState { RT = 0.28f }).Pad.RT);
        Assert.Equal(0f, Tick(new PadState { RT = 0.20f }).Pad.RT);
        Assert.Equal(0f, Tick(new PadState { RT = 0.28f }).Pad.RT);
    }

    [Fact]
    public void Trigger_mapped_to_a_button_uses_the_activation_point()
    {
        _profile.Bindings[PadInput.LT].Target = "pad:LB";
        _profile.LeftTrigger.ActivationPoint = 0.5;
        Assert.False(Tick(new PadState { LT = 0.4f }).Pad.Has(PadInput.LB));
        var f = Tick(new PadState { LT = 0.6f });
        Assert.True(f.Pad.Has(PadInput.LB));
        Assert.Equal(0f, f.Pad.LT);
    }

    [Fact]
    public void Radial_deadzone_ignores_drift_and_keeps_direction()
    {
        _profile.LeftStick.Deadzone = 0.2;
        Assert.Equal(0f, Tick(new PadState { LX = 0.13f, LY = 0.13f }).Pad.LX);
        var f = Tick(new PadState { LX = 0.6f, LY = 0.3f });
        Assert.Equal(0.5, f.Pad.LY / f.Pad.LX, 3);
        Assert.Equal(1f, Tick(new PadState { LX = 1f }).Pad.LX, 4);
    }

    [Fact]
    public void Axial_deadzone_treats_axes_separately()
    {
        _profile.LeftStick.Deadzone = 0.2;
        _profile.LeftStick.Shape = DeadzoneShape.Axial;
        var f = Tick(new PadState { LX = 0.6f, LY = 0.15f });
        Assert.Equal(0.5f, f.Pad.LX, 3);
        Assert.Equal(0f, f.Pad.LY);
    }

    [Fact]
    public void Zero_deadzone_is_an_exact_pass_through()
    {
        _profile.LeftStick.Deadzone = 0;
        foreach (var (x, y) in new[] { (0.02f, -0.5f), (0.9f, 0.9f), (-1f, 0f), (0.3f, 0.7f) })
        {
            var f = Tick(new PadState { LX = x, LY = y });
            Assert.Equal(x, f.Pad.LX, 4);
            Assert.Equal(y, f.Pad.LY, 4);
        }
    }

    [Fact]
    public void Anti_deadzone_inversion_and_curve_apply()
    {
        var s = new StickSettings { Deadzone = 0, AntiDeadzone = 0.25, InvertY = true };
        Assert.Equal(-(0.25 + 0.75 * 0.4), MappingEngine.ShapeStick(0, 0.4, s).Y, 4);
        s = new StickSettings { Deadzone = 0, Curve = 2 };
        Assert.Equal(0.25, MappingEngine.ShapeStick(0.5, 0, s).X, 4);
    }

    [Fact]
    public void Swapped_sticks_and_direction_modes()
    {
        _profile.LeftStick.Mode = StickMode.RightStick;
        _profile.RightStick.Mode = StickMode.Wasd;
        var f = Tick(new PadState { LX = 1, RX = 0.7f, RY = 0.7f });
        Assert.Equal(1f, f.Pad.RX, 4);
        Assert.Equal(0f, f.Pad.LX);
        Assert.True(f.Keys.SetEquals([(ushort)'W', (ushort)'D']));
        Assert.True(Tick(new PadState { RY = -1, RX = 0.1f }).Keys.SetEquals([(ushort)'S']));
    }

    [Fact]
    public void Mouse_mode_covers_the_configured_distance()
    {
        _profile.RightStick.Mode = StickMode.Mouse;
        _profile.RightStick.MouseSpeed = 1000;
        int x = 0, y = 0;
        for (int i = 0; i < 1000; i++) x += Tick(new PadState { RX = 1 }).MouseDX;
        for (int i = 0; i < 1000; i++) y += Tick(new PadState { RY = 1 }).MouseDY;
        Assert.InRange(x, 998, 1001);
        Assert.InRange(y, -1001, -998);
    }

    [Fact]
    public void Turbo_pulses_at_the_configured_rate()
    {
        _profile.Bindings[PadInput.A].Turbo = true;
        _profile.Bindings[PadInput.A].TurboRate = 10;
        int presses = 0;
        bool was = false;
        for (int i = 0; i < 1000; i++)
        {
            bool on = Tick(Press(PadInput.A)).Pad.Has(PadInput.A);
            if (on && !was) presses++;
            was = on;
        }
        Assert.InRange(presses, 9, 11);
    }

    [Fact]
    public void Turbo_with_a_trigger_target_restarts_on_each_pull()
    {
        _profile.Bindings[PadInput.RT].Turbo = true;
        Assert.Equal(1f, Tick(new PadState { RT = 1 }).Pad.RT);
        Tick(new PadState { RT = 1 }, 0.06);
        Assert.Equal(0f, Tick(new PadState { RT = 1 }).Pad.RT);
    }

    [Fact]
    public void Toggle_holds_until_pressed_again()
    {
        _profile.Bindings[PadInput.LS].Toggle = true;
        Assert.True(Tick(Press(PadInput.LS)).Pad.Has(PadInput.LS));
        Assert.True(Tick(default).Pad.Has(PadInput.LS));
        Assert.False(Tick(Press(PadInput.LS)).Pad.Has(PadInput.LS));
        Assert.False(Tick(default).Pad.Has(PadInput.LS));
    }

    [Fact]
    public void Wheel_scrolls_once_per_interval_while_held()
    {
        _profile.Bindings[PadInput.Up].Target = "mouse:WheelUp";
        int clicks = 0;
        for (int i = 0; i < 400; i++) clicks += Tick(Press(PadInput.Up)).WheelClicks;
        Assert.InRange(clicks, 5, 6);
    }
}

public class ProfileStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mcx-" + Guid.NewGuid().ToString("N"));
    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void Round_trips_a_profile()
    {
        var store = new ProfileStore(_dir);
        var p = new Profile { Name = "Racing" };
        p.LeftTrigger.Digital = true;
        p.Bindings[PadInput.X] = new Binding { Target = "key:112", Turbo = true, TurboRate = 7 };
        store.Save(p);
        var loaded = Assert.Single(store.LoadAll(out var problems));
        Assert.Empty(problems);
        Assert.Equal(("Racing", p.Id, true, "key:112", 7.0),
            (loaded.Name, loaded.Id, loaded.LeftTrigger.Digital, loaded.Bindings[PadInput.X].Target, loaded.Bindings[PadInput.X].TurboRate));
    }

    [Fact]
    public void Broken_files_are_reported_and_bad_values_repaired()
    {
        var store = new ProfileStore(_dir);
        File.WriteAllText(Path.Combine(store.ProfilesFolder, "bad.json"), "{ nope");
        File.WriteAllText(Path.Combine(store.ProfilesFolder, "odd.json"),
            """{"Name":"Odd","Bindings":{"A":{"Target":"pad:Nope"},"B":null},"LeftStick":{"Deadzone":7},"LeftTrigger":null}""");
        var p = Assert.Single(store.LoadAll(out var problems));
        Assert.Equal(["bad.json"], problems);
        Assert.Equal("pad:A", p.Bindings[PadInput.A].Target);
        Assert.Equal("pad:B", p.Bindings[PadInput.B].Target);
        Assert.InRange(p.LeftStick.Deadzone, 0, 0.9);
        Assert.True(File.Exists(Path.Combine(store.ProfilesFolder, "bad.json")));
    }
}
