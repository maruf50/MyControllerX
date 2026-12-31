using System.Windows.Input;
using MyControllerX.Core;

namespace MyControllerX.UI;

public static class Labels
{
    /// <summary>Name printed on the physical controller for a position.</summary>
    public static string Input(PadInput i, PadFamily family) => (family, i) switch
    {
        (PadFamily.PlayStation, PadInput.A) => "Cross",
        (PadFamily.PlayStation, PadInput.B) => "Circle",
        (PadFamily.PlayStation, PadInput.X) => "Square",
        (PadFamily.PlayStation, PadInput.Y) => "Triangle",
        (PadFamily.PlayStation, PadInput.LB) => "L1",
        (PadFamily.PlayStation, PadInput.RB) => "R1",
        (PadFamily.PlayStation, PadInput.LT) => "L2",
        (PadFamily.PlayStation, PadInput.RT) => "R2",
        (PadFamily.PlayStation, PadInput.LS) => "L3",
        (PadFamily.PlayStation, PadInput.RS) => "R3",
        (PadFamily.PlayStation, PadInput.Back) => "Share",
        (PadFamily.PlayStation, PadInput.Start) => "Options",
        (PadFamily.PlayStation, PadInput.Guide) => "PS button",
        (PadFamily.Nintendo, PadInput.A) => "B",
        (PadFamily.Nintendo, PadInput.B) => "A",
        (PadFamily.Nintendo, PadInput.X) => "Y",
        (PadFamily.Nintendo, PadInput.Y) => "X",
        (PadFamily.Nintendo, PadInput.LB) => "L",
        (PadFamily.Nintendo, PadInput.RB) => "R",
        (PadFamily.Nintendo, PadInput.LT) => "ZL",
        (PadFamily.Nintendo, PadInput.RT) => "ZR",
        (PadFamily.Nintendo, PadInput.Back) => "Minus",
        (PadFamily.Nintendo, PadInput.Start) => "Plus",
        (PadFamily.Nintendo, PadInput.Guide) => "Home",
        (PadFamily.Nintendo, PadInput.Misc) => "Capture",
        _ => Xbox(i),
    };

    public static string Xbox(PadInput i) => i switch
    {
        PadInput.Back => "View",
        PadInput.Start => "Menu",
        PadInput.Guide => "Guide",
        PadInput.LS => "L-stick click",
        PadInput.RS => "R-stick click",
        PadInput.Up => "D-pad up",
        PadInput.Down => "D-pad down",
        PadInput.Left => "D-pad left",
        PadInput.Right => "D-pad right",
        PadInput.Paddle1 => "Paddle 1 (right)",
        PadInput.Paddle2 => "Paddle 2 (left)",
        PadInput.Paddle3 => "Paddle 3 (right)",
        PadInput.Paddle4 => "Paddle 4 (left)",
        PadInput.Misc => "Share",
        PadInput.Touchpad => "Touchpad click",
        _ => i.ToString(),
    };

    public static string Mouse(string action) => action switch
    {
        "Left" => "Left click",
        "Right" => "Right click",
        "Middle" => "Middle click",
        "X1" => "Back button",
        "X2" => "Forward button",
        "WheelUp" => "Scroll up",
        _ => "Scroll down",
    };

    public static string KeyName(int vk)
    {
        if (vk is >= 0x30 and <= 0x5A) return ((char)vk).ToString();
        return vk switch
        {
            0x0D => "Enter", 0x1B => "Esc", 0x20 => "Space", 0x08 => "Backspace", 0x09 => "Tab", 0x14 => "Caps Lock",
            0x10 or 0xA0 => "Left Shift", 0xA1 => "Right Shift", 0x11 or 0xA2 => "Left Ctrl", 0xA3 => "Right Ctrl",
            0x12 or 0xA4 => "Left Alt", 0xA5 => "Right Alt", 0x5B => "Windows",
            0x25 => "Left arrow", 0x26 => "Up arrow", 0x27 => "Right arrow", 0x28 => "Down arrow",
            0x21 => "Page Up", 0x22 => "Page Down",
            0xBA => ";", 0xBB => "=", 0xBC => ",", 0xBD => "-", 0xBE => ".", 0xBF => "/", 0xC0 => "`",
            0xDB => "[", 0xDC => "\\", 0xDD => "]", 0xDE => "'",
            _ => KeyInterop.KeyFromVirtualKey(vk).ToString(),
        };
    }

    public static string Target(string t)
    {
        if (Targets.TryPad(t, out var p)) return Xbox(p);
        if (Targets.TryKey(t, out var vk)) return KeyName(vk) + " key";
        if (Targets.TryMouse(t, out var m)) return Mouse(m);
        return "Nothing";
    }

    public static string StickMode(StickMode m) => m switch
    {
        Core.StickMode.LeftStick => "Left stick",
        Core.StickMode.RightStick => "Right stick",
        Core.StickMode.DPad => "D-pad",
        Core.StickMode.Wasd => "W A S D keys",
        Core.StickMode.Arrows => "Arrow keys",
        Core.StickMode.Mouse => "Mouse movement",
        _ => "Nothing",
    };
}
