using System.Runtime.InteropServices;
using MyControllerX.Core;
using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace MyControllerX.Tests;

/// <summary>
/// Uses one virtual controller as the "physical" pad and reads the app's own virtual controller back through XInput,
/// the way a game would. Needs the ViGEmBus driver. Real controllers may be connected but should be left alone.
/// </summary>
[Trait("Category", "Hardware")]
public class EndToEndTests
{
    [StructLayout(LayoutKind.Sequential)] private struct XState { public uint Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
    [StructLayout(LayoutKind.Sequential)] private struct XVibration { public ushort Left, Right; }
    [DllImport("xinput1_4.dll")] private static extern uint XInputGetState(uint slot, out XState s);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("xinput1_4.dll")] private static extern uint XInputSetState(uint slot, ref XVibration v);

    private static void WaitFor(Func<bool> condition, string what)
    {
        for (int i = 0; i < 500; i++) { if (condition()) return; Thread.Sleep(10); }
        Assert.Fail("Timed out: " + what);
    }

    [Fact]
    public void Remaps_a_real_XInput_device_and_never_reads_itself()
    {
        using var client = new ViGEmClient();
        var physical = client.CreateXbox360Controller();
        int rumble = 0;
        physical.FeedbackReceived += (_, e) => rumble = e.LargeMotor;
        VirtualPad.ConnectWithRetry(physical);

        using var service = new ControllerService();
        service.Start();
        try
        {
            string suffix = "XInput#" + VirtualPad.WaitForSlot(physical);
            bool Present() => service.Current.Devices.Any(d => d.Key.EndsWith(suffix));
            WaitFor(Present, "controller detected");
            Thread.Sleep(300);
            int connected = service.Current.Devices.Count;
            service.SelectDevice(service.Current.Devices.First(d => d.Key.EndsWith(suffix)).Key);
            WaitFor(() => service.Current.Active!.Key.EndsWith(suffix), "controller selected");

            var profile = new Profile();
            profile.Bindings[PadInput.A].Target = "pad:Y";
            profile.Bindings[PadInput.B].Target = "key:135"; // F24, which nothing reacts to
            profile.LeftTrigger.Digital = true;
            profile.LeftTrigger.ActivationPoint = 0.2;
            profile.RightTrigger.Deadzone = 0.5;
            profile.LeftStick.Deadzone = 0.3;
            service.SetProfile(profile, true);
            service.SetEnabled(true);
            WaitFor(() => service.Current.VirtualSlot is not null, "virtual pad: " + service.Current.Error);
            uint slot = (uint)service.Current.VirtualSlot!.Value;

            physical.SetButtonState(Xbox360Button.A, true);
            physical.SetSliderValue(Xbox360Slider.LeftTrigger, 90);
            physical.SetSliderValue(Xbox360Slider.RightTrigger, 100);
            physical.SetAxisValue(Xbox360Axis.LeftThumbX, 8000);
            XState s = default;
            WaitFor(() => XInputGetState(slot, out s) == 0 && s.Buttons == 0x8000 && s.LT == 255, "remapped output");
            Assert.Equal(0, s.RT);
            Assert.Equal(0, s.LX);

            physical.SetAxisValue(Xbox360Axis.LeftThumbX, 32767);
            physical.SetAxisValue(Xbox360Axis.LeftThumbY, 0);
            WaitFor(() => XInputGetState(slot, out s) == 0 && s.LX > 32700, "stick at full");

            physical.SetButtonState(Xbox360Button.B, true);
            WaitFor(() => GetAsyncKeyState(135) < 0, "key pressed");
            physical.SetButtonState(Xbox360Button.B, false);
            WaitFor(() => GetAsyncKeyState(135) >= 0, "key released");
            physical.SetButtonState(Xbox360Button.B, true);
            WaitFor(() => GetAsyncKeyState(135) < 0, "key pressed again");

            // Windows clears rumble once itself in the first ~100 ms after a controller is plugged in.
            Thread.Sleep(500);
            var v = new XVibration { Left = 65535 };
            XInputSetState(slot, ref v);
            WaitFor(() => rumble > 200, "rumble forwarded");
            v.Left = 0;
            XInputSetState(slot, ref v);
            WaitFor(() => rumble == 0, "rumble stopped");

            Thread.Sleep(1200);
            Assert.Equal(connected, service.Current.Devices.Count);
            Assert.True(service.Current.UpdatesPerSecond > 400, $"{service.Current.UpdatesPerSecond} updates/s");

            physical.Disconnect();
            WaitFor(() => !Present(), "unplug noticed");
            WaitFor(() => XInputGetState(slot, out s) == 0 && s.Buttons == 0 && s.LT == 0 && s.LX == 0, "outputs released");
            WaitFor(() => GetAsyncKeyState(135) >= 0, "held key released on unplug");
            Assert.Equal(connected - 1, service.Current.Devices.Count);
            physical.Connect();
            WaitFor(() => service.Current.Devices.Count == connected, "replug noticed");

            service.SetEnabled(false);
            WaitFor(() => service.Current.VirtualSlot is null, "virtual pad removed");
            Thread.Sleep(500);
            Assert.Equal(connected, service.Current.Devices.Count);
        }
        finally { try { physical.Disconnect(); } catch { } }
    }
}
