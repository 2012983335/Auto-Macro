using System.Diagnostics;

namespace BAAxis;

internal enum ClickTrigger { Hold, Toggle, Once }
internal enum ClickAction { Key, Mouse, Wait }
internal sealed record ClickStep(ClickAction Action, string Code, int Duration, int? X = null, int? Y = null);
internal sealed record ClickRule(int Trigger, ClickTrigger Mode, string Process, decimal Period, List<ClickStep> Steps)
{
    public int Duration => Steps.Sum(step => step.Duration);
    public void Validate()
    {
        var key = (Keys)Trigger & Keys.KeyCode;
        if (!Enum.IsDefined(key) || (int)key > 255 || key is Keys.None or Keys.LButton or Keys.RButton or Keys.MButton or
            Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LControlKey or Keys.RControlKey or
            Keys.LShiftKey or Keys.RShiftKey or Keys.LMenu or Keys.RMenu or >= Keys.F6 and <= Keys.F9 ||
            ((Keys)Trigger & ~(Keys.KeyCode | Keys.Control | Keys.Alt | Keys.Shift)) != 0)
            throw new ArgumentException("请选择有效触发键。F6–F9 用于录制与回放。");
        if (!Enum.IsDefined(Mode) || Period is < 1 or > 60000 || Steps.Count is < 1 or > 100 ||
            Process.Any(ch => !char.IsLetterOrDigit(ch) && ch is not ('_' or '-' or ' ' or '.')))
            throw new ArgumentException("请检查触发方式、周期、程序名和动作数量。");
        for (int i = 0; i < Steps.Count; i++)
        {
            var step = Steps[i];
            if (step.Duration is < 1 or > 60000 ||
                (step.Action switch
                {
                    ClickAction.Key => !TryMapKey(step.Code, out _),
                    ClickAction.Mouse => !Native.Buttons.Contains(step.Code) ||
                        (step.X.HasValue != step.Y.HasValue) ||
                        (step.X.HasValue && !SystemInformation.VirtualScreen.Contains(new Point(step.X.Value, step.Y!.Value))),
                    ClickAction.Wait => false,
                    _ => true
                }))
                throw new ArgumentException($"第 {i + 1} 步的按键、坐标或时长无效。请检查键名、屏幕位置和 1–60000 毫秒的时长。");
        }
        if (Steps.All(step => step.Action == ClickAction.Wait))
            throw new ArgumentException("至少添加一个按键或鼠标动作。");
        if (Duration > Period)
            throw new ArgumentException($"动作合计 {Duration} 毫秒，最高每秒 {1000m / Duration:0.###} 次。");
    }

    internal static bool TryMapKey(string code, out uint scan)
    {
        scan = 0;
        if (!Enum.TryParse<Keys>(code, out var key) || key != (key & Keys.KeyCode) ||
            key is Keys.None or >= Keys.F6 and <= Keys.F9) return false;
        scan = Native.MapVirtualKey((uint)key, 4);
        return (scan & 255) != 0;
    }
}

internal sealed record ClickPlan(string Name, List<ClickRule>? Rules, string? Script, string? Directory = null)
{
    public override string ToString() => Name;
    internal static ClickPlan GamePreset() => new("BA 60 帧预设",
        new[] { Keys.Z, Keys.X, Keys.C }.Select((key, slot) => new ClickRule((int)key, ClickTrigger.Hold,
            "BlueArchive", 136, [new(ClickAction.Key, $"D{slot + 1}", 34), new(ClickAction.Wait, "", 34),
                new(ClickAction.Mouse, "Left", 34), new(ClickAction.Wait, "", 34)])).ToList(), null);
}

// All state lives on the UI thread. Hook callbacks only select or cancel work.
internal sealed class ClickEngine(Action<AxisEvent> send, Func<double>? timestamp = null, Func<string, bool>? matchesWindow = null)
{
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly object gate = new();
    private readonly HashSet<Keys> consumed = [];
    private readonly HashSet<Keys> pressedTriggers = [];
    private readonly HashSet<Keys> modifiers = [];
    private List<ClickRule>? rules;
    private ClickRule? current, pending;
    private AxisEvent? held;
    private nint window;
    private Keys modifierKeys;
    private string executable = "";
    private int step;
    private double deadline, started;
    private bool cancel, stepRunning;
    public bool Enabled { get { lock (gate) return rules != null; } }
    public bool NeedsRelease { get { lock (gate) return held != null; } }
    public bool HasWork { get { lock (gate) return current != null || pending != null; } }
    public bool Aiming { get { lock (gate) return !cancel && (current != null || pending != null); } }
    public int NextDelay
    {
        get
        {
            lock (gate)
            {
                if (pending != null || cancel) return 0;
                if (current == null) return Timeout.Infinite;
                // Only process-specific rules need to recheck the foreground during a long step.
                int delay = Math.Max(1, (int)(deadline - Now));
                return current.Process.Length == 0 ? delay : Math.Min(8, delay);
            }
        }
    }

    private double Now => timestamp?.Invoke() ?? clock.Elapsed.TotalMilliseconds;
    private bool Matches(string process)
    {
        if (matchesWindow != null) return matchesWindow(process);
        if (process.Length == 0) return true;
        nint foreground = Native.GetForegroundWindow();
        if (foreground != window)
        {
            window = foreground;
            executable = Native.ForegroundProcessName(window);
        }
        return string.Equals(executable, process.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? process[..^4] : process, StringComparison.OrdinalIgnoreCase);
    }

    public void Enable(List<ClickRule> active)
    {
        lock (gate)
        {
            rules = active;
            consumed.Clear();
            pressedTriggers.Clear();
            modifiers.Clear();
            modifierKeys = Keys.None;
            foreach (var key in new[] { Keys.LControlKey, Keys.RControlKey, Keys.LMenu, Keys.RMenu, Keys.LShiftKey, Keys.RShiftKey })
                if (Native.GetAsyncKeyState((int)key) < 0) UpdateModifier(key, true);
            foreach (var rule in active)
            {
                var key = (Keys)rule.Trigger & Keys.KeyCode;
                if (Native.GetAsyncKeyState((int)key) < 0) pressedTriggers.Add(key);
            }
        }
    }

    private void UpdateModifier(Keys key, bool down)
    {
        if (down) modifiers.Add(key); else modifiers.Remove(key);
        modifierKeys = Keys.None;
        foreach (var modifier in modifiers)
            modifierKeys |= modifier switch
            {
                Keys.ControlKey or Keys.LControlKey or Keys.RControlKey => Keys.Control,
                Keys.Menu or Keys.LMenu or Keys.RMenu => Keys.Alt,
                _ => Keys.Shift
            };
    }

    public bool Trigger(Keys key, bool down)
    {
        lock (gate)
        {
            if (key is Keys.ControlKey or Keys.LControlKey or Keys.RControlKey or Keys.Menu or Keys.LMenu or Keys.RMenu or
                Keys.ShiftKey or Keys.LShiftKey or Keys.RShiftKey)
            {
                if (rules != null) UpdateModifier(key, down);
                if (!down && current is { Mode: ClickTrigger.Hold } && !ModifiersHeld(current)) cancel = true;
                if (!down && pending is { Mode: ClickTrigger.Hold } && !ModifiersHeld(pending)) pending = null;
                return false;
            }
            if (!down)
            {
                pressedTriggers.Remove(key);
                if (pending is { Mode: ClickTrigger.Hold } && (Keys)(pending.Trigger & 65535) == key) pending = null;
                if (current is { Mode: ClickTrigger.Hold } && (Keys)(current.Trigger & 65535) == key) cancel = true;
                return consumed.Remove(key);
            }
            if (consumed.Contains(key)) return true;
            if (rules == null || !pressedTriggers.Add(key)) return false;
            var rule = rules.FirstOrDefault(candidate => candidate.Trigger == (int)(key | modifierKeys) && Matches(candidate.Process));
            if (rule == null) return false;
            consumed.Add(key);
            if (rule.Mode == ClickTrigger.Toggle && (pending == rule || current == rule && !cancel))
            {
                pending = null;
                cancel = true;
            }
            else
            {
                pending = rule;
                if (current != null) cancel = true;
            }
            return true;
        }
    }

    private bool ModifiersHeld(ClickRule rule) => ((Keys)rule.Trigger & Keys.Modifiers & modifierKeys) == ((Keys)rule.Trigger & Keys.Modifiers);

    public void Stop(bool disable)
    {
        lock (gate)
        {
            if (disable) rules = null;
            pending = null;
            current = null;
            cancel = false;
            try { Release(); }
            catch { rules = null; throw; }
        }
    }

    private void Release()
    {
        if (held == null) return;
        var up = held.Snapshot();
        up.Action = up.Action == ActionKind.KeyDown ? ActionKind.KeyUp : ActionKind.MouseUp;
        if (up.Action == ActionKind.MouseUp) (up.X, up.Y) = (Cursor.Position.X, Cursor.Position.Y);
        send(up);
        held = null;
    }

    public void Tick()
    {
        lock (gate)
        {
            if (pending != null || cancel || current != null && !Matches(current.Process))
            {
                var next = pending;
                Stop(false);
                if (next == null || !Matches(next.Process)) return;
                current = next;
                step = 0;
                stepRunning = false;
                started = deadline = Now;
            }
            if (current == null || Now < deadline) return;
            if (stepRunning)
            {
                Release();
                step++;
                stepRunning = false;
                if (step == current.Steps.Count)
                {
                    if (current.Mode == ClickTrigger.Once) { current = null; return; }
                    step = 0;
                    started = Math.Max(started + (double)current.Period, Now);
                    deadline = started;
                    if (Now < deadline) return;
                }
            }
            var action = current.Steps[step];
            if (action.Action != ClickAction.Wait)
            {
                uint scan = 0;
                if (action.Action == ClickAction.Key && !ClickRule.TryMapKey(action.Code, out scan))
                    throw new InvalidOperationException($"无法发送按键 {action.Code}。");
                var point = action.Action != ClickAction.Mouse ? Point.Empty :
                    action.X.HasValue ? new Point(action.X.Value, action.Y!.Value) : Cursor.Position;
                var down = new AxisEvent
                {
                    Action = action.Action == ClickAction.Key ? ActionKind.KeyDown : ActionKind.MouseDown,
                    Code = action.Action == ClickAction.Key ? (scan & 255).ToString() : action.Code,
                    Extended = (scan & 0xFF00) == 0xE000,
                    X = point.X, Y = point.Y
                };
                send(down);
                held = down;
            }
            stepRunning = true;
            // A late release must not consume the following wait.
            deadline = Now + action.Duration;
        }
    }
}
