using System.ComponentModel;
using System.Runtime.InteropServices;

namespace BAAxis;

internal static class Native
{
    public static readonly string[] Buttons = ["Left", "Right", "Middle", "X1", "X2"];
    public const nuint Marker = 0x42414158;
    public const nuint ClickMarker = 0x42414143;
    [DllImport("user32.dll")] internal static extern uint MapVirtualKey(uint key, uint type);
    [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
    internal static nint RootWindowAt(Point point) => GetAncestor(WindowFromPoint(point), 2);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint pid);
    internal static string ForegroundProcessName(nint window)
    {
        if (window == 0 || GetWindowThreadProcessId(window, out uint id) == 0) return "";
        try { using var process = System.Diagnostics.Process.GetProcessById((int)id); return process.ProcessName; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception) { return ""; }
    }
    internal static bool IsGameWindow(nint window) => ForegroundProcessName(window).Equals("BlueArchive", StringComparison.OrdinalIgnoreCase);
    [StructLayout(LayoutKind.Sequential)] public struct Input { public uint Type; public InputUnion Data; }
    [StructLayout(LayoutKind.Explicit)] public struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }
    [StructLayout(LayoutKind.Sequential)] public struct MouseInput
    { public int X, Y; public uint Data, Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)] public struct KeyboardInput
    { public ushort Vk, Scan; public uint Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)] public struct KeyboardHook
    { public uint Vk, Scan, Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)] public struct MouseHook
    { public Point Point; public uint Data, Flags, Time; public nuint Extra; }
    public delegate nint HookProc(int code, nint message, nint data);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll", SetLastError = true)] public static extern nint SetWindowsHookEx(int id, HookProc callback, nint module, uint thread);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] public static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern nint GetModuleHandle(string? name);
    [DllImport("winmm.dll")] public static extern uint timeBeginPeriod(uint milliseconds);
    [DllImport("winmm.dll")] public static extern uint timeEndPeriod(uint milliseconds);

    [ThreadStatic] private static Input[]? sendBuffer;
    private static readonly int InputSize = Marshal.SizeOf<Input>();

    public static void Send(AxisEvent e) => Send(e, Marker);

    public static void Send(AxisEvent e, nuint marker)
    {
        var input = new Input();
        if (e.Action is ActionKind.KeyDown or ActionKind.KeyUp)
        {
            input.Type = 1;
            input.Data.Keyboard = new() { Scan = ushort.Parse(e.Code), Flags = 8u | (e.Extended ? 1u : 0u) | (e.Action == ActionKind.KeyUp ? 2u : 0u), Extra = marker };
        }
        else
        {
            uint flags = 0x8000 | 0x4000 | 1;
            uint data = 0;
            if (e.Action is ActionKind.MouseDown or ActionKind.MouseUp)
            {
                flags |= e.Code switch { "Left" => 2u, "Right" => 8u, "Middle" => 32u, _ => 128u };
                if (e.Action == ActionKind.MouseUp) { flags &= ~((uint)2 | 8 | 32 | 128); flags |= e.Code switch { "Left" => 4u, "Right" => 16u, "Middle" => 64u, _ => 256u }; }
                data = e.Code == "X1" ? 1u : e.Code == "X2" ? 2u : 0u;
            }
            if (e.Action == ActionKind.Wheel) { flags |= 0x800; data = unchecked((uint)e.Delta); }
            var desktop = SystemInformation.VirtualScreen;
            input.Data.Mouse = new() { X = (int)Math.Round((e.X - desktop.Left) * 65535.0 / (desktop.Width - 1)), Y = (int)Math.Round((e.Y - desktop.Top) * 65535.0 / (desktop.Height - 1)), Flags = flags, Data = data, Extra = marker };
        }
        var inputs = sendBuffer ??= new Input[1];
        inputs[0] = input;
        if (SendInput(1, inputs, InputSize) != 1)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "输入发送失败，请检查游戏与软件权限等级。");
    }
}

internal sealed class Recorder : IDisposable
{
    private readonly Native.HookProc keyboard, mouse;
    private readonly nint keyboardHandle;
    private nint mouseHandle;
    public Action<AxisEvent>? Captured;
    public bool SkippedKeyboardInput;
    public Action<int>? ControlKey;
    public Func<Keys, bool, bool>? PhysicalTrigger;

    private readonly HashSet<uint> controlKeysHeld = [];
    public Recorder(bool captureMouse = true)
    {
        keyboard = OnKeyboard; mouse = OnMouse;
        keyboardHandle = Native.SetWindowsHookEx(13, keyboard, Native.GetModuleHandle(null), 0);
        if (keyboardHandle == 0) throw new Win32Exception("无法注册键盘录制钩子。");
        try { SetMouseCapture(captureMouse); }
        catch { Dispose(); throw; }
    }
    internal bool MouseCaptureEnabled => mouseHandle != 0;
    internal void SetMouseCapture(bool enabled)
    {
        if (enabled == MouseCaptureEnabled) return;
        if (enabled)
        {
            mouseHandle = Native.SetWindowsHookEx(14, mouse, Native.GetModuleHandle(null), 0);
            if (mouseHandle == 0) throw new Win32Exception("无法启用鼠标采集。");
        }
        else
        {
            Native.UnhookWindowsHookEx(mouseHandle);
            mouseHandle = 0;
        }
    }
    private nint OnKeyboard(int code, nint message, nint data)
    {
        if (code >= 0)
        {
            var k = Marshal.PtrToStructure<Native.KeyboardHook>(data);
            if (k.Extra == Native.ClickMarker) return Native.CallNextHookEx(0, code, message, data);
            if (ControlKey != null && k.Extra != Native.Marker && (k.Flags & 0x10) == 0 && k.Vk is >= 0x75 and <= 0x78)
            {
                if ((k.Flags & 128) != 0) controlKeysHeld.Remove(k.Vk);
                else if (controlKeysHeld.Add(k.Vk)) ControlKey((int)k.Vk-0x74);
                return 1;
            }
            bool trigger = (k.Flags & 0x10) == 0 && PhysicalTrigger?.Invoke((Keys)k.Vk, (k.Flags & 128) == 0) == true;
            if (Captured != null && !trigger && k.Extra != Native.Marker && k.Vk is not (>= 0x75 and <= 0x78))
            {
                // VK_PACKET carries a Unicode character, not a physical scan code.
                if (k.Vk == 0xE7 || k.Scan is 0 or > 255) SkippedKeyboardInput = true;
                else Captured(new() { Action = (k.Flags & 128) != 0 ? ActionKind.KeyUp : ActionKind.KeyDown, Code = k.Scan.ToString(), Extended = (k.Flags & 1) != 0 });
            }
        }
        return Native.CallNextHookEx(0, code, message, data);
    }
    private nint OnMouse(int code, nint message, nint data)
    {
        if (code >= 0)
        {
            var m = Marshal.PtrToStructure<Native.MouseHook>(data);
            bool trigger = (m.Flags & 1) == 0 && (int)message is 0x20B or 0x20C &&
                PhysicalTrigger?.Invoke((m.Data >> 16) == 1 ? Keys.XButton1 : Keys.XButton2, (int)message == 0x20B) == true;
            if (!trigger && m.Extra != Native.Marker && m.Extra != Native.ClickMarker)
            {
                var action = (int)message switch { 0x200 => ActionKind.Move, 0x201 or 0x204 or 0x207 or 0x20B => ActionKind.MouseDown, 0x202 or 0x205 or 0x208 or 0x20C => ActionKind.MouseUp, 0x20A => ActionKind.Wheel, _ => (ActionKind?)null };
                if (action.HasValue) Captured?.Invoke(new() { Action = action.Value, X = m.Point.X, Y = m.Point.Y, Delta = (short)(m.Data >> 16), Code = (int)message switch { 0x201 or 0x202 => "Left", 0x204 or 0x205 => "Right", 0x207 or 0x208 => "Middle", 0x20B or 0x20C => (m.Data >> 16) == 1 ? "X1" : "X2", _ => "" } });
            }
        }
        return Native.CallNextHookEx(0, code, message, data);
    }
    public void Dispose() { SetMouseCapture(false); if (keyboardHandle != 0) Native.UnhookWindowsHookEx(keyboardHandle); }
}

