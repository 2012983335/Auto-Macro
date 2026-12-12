using System.Globalization;
using System.Text;

namespace BAAxis;

internal static class ClickScript
{
    private static string AhkKey(Keys key) => key switch
    {
        Keys.XButton1 => "XButton1",
        Keys.XButton2 => "XButton2",
        _ => $"vk{(int)key:X2}"
    };

    public static string Generate(List<ClickRule> rules)
    {
        var script = new StringBuilder("""
            #Requires AutoHotkey v2.0
            #SingleInstance Off
            InstallKeybdHook()
            InstallMouseHook()
            SetKeyDelay -1, -1
            SetMouseDelay -1
            CoordMode "Mouse", "Screen"
            active := 0
            held := ""
            step := 1
            due := 0
            started := 0
            pressed := Map()
            OnExit Stop

            """).AppendLine();
        var releaseKeys = new HashSet<string>();
        for (int i = 0; i < rules.Count; i++)
        {
            var rule = rules[i];
            var trigger = (Keys)rule.Trigger;
            string key = AhkKey(trigger & Keys.KeyCode);
            string mods = (trigger.HasFlag(Keys.Control) ? "^" : "") + (trigger.HasFlag(Keys.Alt) ? "!" : "") + (trigger.HasFlag(Keys.Shift) ? "+" : "");
            string releaseMods = string.Join(", ", new[] { ("^", "Ctrl"), ("!", "Alt"), ("+", "Shift") }
                .Where(pair => mods.Contains(pair.Item1)).Select(pair => $"\"{pair.Item2}\""));
            string process = rule.Process.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? rule.Process : rule.Process + ".exe";
            if (rule.Process.Length == 0) process = "";
            var actions = rule.Steps.Select(action =>
            {
                string output = "";
                if (action.Action == ClickAction.Key)
                {
                    ClickRule.TryMapKey(action.Code, out uint scan);
                    uint ahkScan = (scan & 255) | ((scan & 0xFF00) == 0xE000 ? 256u : 0);
                    output = $"sc{ahkScan:X3}";
                }
                else if (action.Action == ClickAction.Mouse) output = action.Code switch
                {
                    "Left" => "LButton", "Right" => "RButton", "Middle" => "MButton",
                    "X1" => "XButton1", _ => "XButton2"
                };
                bool fixedPosition = action.Action == ClickAction.Mouse && action.X.HasValue;
                return $"[\"{output}\", {action.Duration}, {(fixedPosition ? 1 : 0)}, {action.X ?? 0}, {action.Y ?? 0}]";
            });
            string hotkey = "~" + (key.StartsWith("vk", StringComparison.Ordinal) ? "$" : "") + mods + key;
            script.AppendLine($"Hotkey \"{hotkey}\", Activate.Bind({i + 1}, \"{key}\", [{releaseMods}], {(int)rule.Mode}, \"{process}\", {rule.Period.ToString(CultureInfo.InvariantCulture)}, [{string.Join(", ", actions)}])");
            if (releaseKeys.Add(key)) script.AppendLine($"Hotkey \"~*{key} Up\", TriggerUp.Bind(\"{key}\")");
        }
        return script.AppendLine("""

            Activate(id, key, mods, mode, process, period, actions, *) {
                global active, step, due, started
                Critical
                if pressed.Has(key)
                    return
                pressed[key] := true
                if process != "" && !WinActive("ahk_exe " process)
                    return
                previous := active ? active.id : 0
                Stop()
                if mode = 1 && previous = id
                    return
                active := {id: id, key: key, mods: mods, mode: mode, process: process, period: period, actions: actions}
                step := 1
                started := due := DllCall("GetTickCount64", "UInt64")
                SetTimer Tick, 5
                Tick()
            }

            TriggerUp(key, *) {
                Critical
                if pressed.Has(key)
                    pressed.Delete(key)
                if active && active.mode = 0 && active.key = key
                    Stop()
            }

            Tick() {
                global active, step, due, started, held
                Critical
                if !active
                    return
                if active.process != "" && !WinActive("ahk_exe " active.process) {
                    Stop()
                    return
                }
                if active.mode = 0 {
                    if !GetKeyState(active.key, "P") {
                        Stop()
                        return
                    }
                    for modifier in active.mods
                        if !GetKeyState(modifier, "P") {
                            Stop()
                            return
                        }
                }
                now := DllCall("GetTickCount64", "UInt64")
                if now < due
                    return
                Release()
                if step > active.actions.Length {
                    if active.mode = 2 {
                        Stop()
                        return
                    }
                    if now < started + active.period
                        return
                    step := 1
                }
                if step = 1
                    started := now
                action := active.actions[step]
                if action[3]
                    MouseMove action[4], action[5], 0
                if action[1] != "" {
                    SendEvent "{Blind}{" action[1] " down}"
                    held := action[1]
                }
                due := DllCall("GetTickCount64", "UInt64") + action[2]
                step += 1
            }

            Release() {
                global held
                if held != "" {
                    SendEvent "{Blind}{" held " up}"
                    held := ""
                }
            }

            Stop(*) {
                global active
                SetTimer Tick, 0
                active := 0
                Release()
            }
            """).ToString();
    }
}
