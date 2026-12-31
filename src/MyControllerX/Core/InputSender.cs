using System.Runtime.InteropServices;

namespace MyControllerX.Core;

/// <summary>Keeps the system keyboard and mouse in step with the engine's output using SendInput.</summary>
public sealed class InputSender
{
    private readonly HashSet<ushort> _keys = [];
    private readonly HashSet<string> _buttons = [];
    private readonly List<INPUT> _queue = [];

    public void Apply(OutputFrame f)
    {
        foreach (var k in _keys) if (!f.Keys.Contains(k)) QueueKey(k, false);
        foreach (var k in f.Keys) if (!_keys.Contains(k)) QueueKey(k, true);
        foreach (var b in _buttons) if (!f.MouseButtons.Contains(b)) QueueButton(b, false);
        foreach (var b in f.MouseButtons) if (!_buttons.Contains(b)) QueueButton(b, true);
        if (f.MouseDX != 0 || f.MouseDY != 0) QueueMouse(0x0001, 0, f.MouseDX, f.MouseDY);
        if (f.WheelClicks != 0) QueueMouse(0x0800, f.WheelClicks * 120);
        if (_queue.Count == 0) return;

        _keys.Clear();
        _keys.UnionWith(f.Keys);
        _buttons.Clear();
        _buttons.UnionWith(f.MouseButtons);
        Flush();
    }

    /// <summary>Lets go of everything this app is holding down.</summary>
    public void ReleaseAll()
    {
        foreach (var k in _keys) QueueKey(k, false);
        foreach (var b in _buttons) QueueButton(b, false);
        _keys.Clear();
        _buttons.Clear();
        Flush();
    }

    private void Flush()
    {
        if (_queue.Count == 0) return;
        var items = _queue.ToArray();
        _queue.Clear();
        SendInput((uint)items.Length, items, Marshal.SizeOf<INPUT>());
    }

    private void QueueKey(ushort vk, bool down)
    {
        // Games commonly read scan codes, so send those when the key has one.
        uint scan = MapVirtualKeyW(vk, 4);
        uint flags = down ? 0u : 2u;
        var ki = new KEYBDINPUT { wVk = vk };
        if ((scan & 0xFF) != 0 && (scan >> 8) != 0xE1)
        {
            ki.wVk = 0;
            ki.wScan = (ushort)(scan & 0xFF);
            flags |= 8;
            if ((scan >> 8) == 0xE0) flags |= 1;
        }
        ki.dwFlags = flags;
        _queue.Add(new INPUT { type = 1, u = new InputUnion { ki = ki } });
    }

    private void QueueButton(string name, bool down)
    {
        var (flag, data) = name switch
        {
            "Left" => (down ? 0x0002u : 0x0004u, 0),
            "Right" => (down ? 0x0008u : 0x0010u, 0),
            "Middle" => (down ? 0x0020u : 0x0040u, 0),
            "X1" => (down ? 0x0080u : 0x0100u, 1),
            _ => (down ? 0x0080u : 0x0100u, 2),
        };
        QueueMouse(flag, data);
    }

    private void QueueMouse(uint flags, int data, int dx = 0, int dy = 0) =>
        _queue.Add(new INPUT { type = 0, u = new InputUnion { mi = new MOUSEINPUT { dx = dx, dy = dy, mouseData = data, dwFlags = flags } } });

    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint type; public InputUnion u; }
    [StructLayout(LayoutKind.Explicit)] private struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int dx, dy, mouseData; public uint dwFlags, time; public nint dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public nint dwExtraInfo; }

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll")] private static extern uint MapVirtualKeyW(uint code, uint mapType);
}
