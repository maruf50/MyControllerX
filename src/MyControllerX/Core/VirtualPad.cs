using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace MyControllerX.Core;

/// <summary>The virtual Xbox 360 controller that games see, provided by the ViGEmBus driver.</summary>
public sealed class VirtualPad : IDisposable
{
    private readonly ViGEmClient _client;
    private readonly IXbox360Controller _pad;
    private PadState _last;
    private volatile int _rumble;

    /// <summary>XInput slot (0-3), used to avoid reading our own output back as input.</summary>
    public int Slot { get; }
    public byte RumbleLarge => (byte)(_rumble >> 8);
    public byte RumbleSmall => (byte)_rumble;

    public VirtualPad()
    {
        _client = new ViGEmClient();
        try
        {
            _pad = _client.CreateXbox360Controller();
            _pad.AutoSubmitReport = false;
            _pad.FeedbackReceived += (_, e) => _rumble = (e.LargeMotor << 8) | e.SmallMotor;
            ConnectWithRetry(_pad);
            Slot = WaitForSlot(_pad);
        }
        catch
        {
            _client.Dispose();
            throw;
        }
    }

    /// <summary>The very first connection can fail while Windows is still installing the device driver.</summary>
    public static void ConnectWithRetry(IXbox360Controller pad)
    {
        for (int attempt = 1; ; attempt++)
        {
            try { pad.Connect(); return; }
            catch (System.ComponentModel.Win32Exception) when (attempt < 4) { Thread.Sleep(500); }
        }
    }

    public static int WaitForSlot(IXbox360Controller pad)
    {
        for (int i = 0; ; i++)
        {
            try { return pad.UserIndex; }
            catch (Exception) when (i < 200) { Thread.Sleep(10); }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Windows did not assign the virtual controller a slot. Four controllers may already be connected.", ex);
            }
        }
    }

    public void Send(in PadState s)
    {
        if (s.Equals(_last)) return;
        _last = s;
        _pad.SetButtonsFull(ToXInputButtons(s));
        _pad.SetAxisValue(Xbox360Axis.LeftThumbX, Axis(s.LX));
        _pad.SetAxisValue(Xbox360Axis.LeftThumbY, Axis(s.LY));
        _pad.SetAxisValue(Xbox360Axis.RightThumbX, Axis(s.RX));
        _pad.SetAxisValue(Xbox360Axis.RightThumbY, Axis(s.RY));
        _pad.SetSliderValue(Xbox360Slider.LeftTrigger, (byte)Math.Round(Math.Clamp(s.LT, 0, 1) * 255));
        _pad.SetSliderValue(Xbox360Slider.RightTrigger, (byte)Math.Round(Math.Clamp(s.RT, 0, 1) * 255));
        _pad.SubmitReport();
    }

    private static short Axis(float v) => (short)Math.Clamp(Math.Round(v * (v < 0 ? 32768 : 32767)), -32768, 32767);

    public static ushort ToXInputButtons(in PadState s)
    {
        int r = 0;
        foreach (var (input, bit) in Bits) if (s.Has(input)) r |= bit;
        return (ushort)r;
    }

    private static readonly (PadInput, int)[] Bits =
    [
        (PadInput.Up, 0x1), (PadInput.Down, 0x2), (PadInput.Left, 0x4), (PadInput.Right, 0x8),
        (PadInput.Start, 0x10), (PadInput.Back, 0x20), (PadInput.LS, 0x40), (PadInput.RS, 0x80),
        (PadInput.LB, 0x100), (PadInput.RB, 0x200), (PadInput.Guide, 0x400),
        (PadInput.A, 0x1000), (PadInput.B, 0x2000), (PadInput.X, 0x4000), (PadInput.Y, 0x8000),
    ];

    public void Dispose()
    {
        try { _pad.Disconnect(); } catch (Exception) { /* the driver may already have dropped it */ }
        _client.Dispose();
    }
}
