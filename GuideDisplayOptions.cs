namespace BAAxis;

public sealed record GuideDisplayOptions
{
    public int Pages { get; init; } = 1;
    public bool ManualPageBreaks { get; init; }
    public bool AutoAdvance { get; init; }
    public int HandSize { get; init; } = 3;
    public int X { get; init; } = 20;
    public int Y { get; init; } = 110;
    public int Width { get; init; } = 500;
    public int Height { get; init; } = 650;
    public int FontSize { get; init; } = 18;
    public int OpacityPercent { get; init; } = 90;
    public bool Background { get; init; } = true;
    public bool TextOutline { get; init; } = true;
    public bool Locked { get; init; } = true;
    public int TextColor { get; init; } = Color.White.ToArgb();
    public int NextKey { get; init; } = (int)Keys.F10;
    public int PreviousKey { get; init; } = (int)Keys.F11;
    public int Page1Key { get; init; } = (int)(Keys.Control | Keys.Alt | Keys.D1);
    public int Page2Key { get; init; } = (int)(Keys.Control | Keys.Alt | Keys.D2);
    public int Page3Key { get; init; } = (int)(Keys.Control | Keys.Alt | Keys.D3);
    public int Page4Key { get; init; } = (int)(Keys.Control | Keys.Alt | Keys.D4);
    public int LockKey { get; init; } = (int)(Keys.Control | Keys.Alt | Keys.L);
    public int ResetKey { get; init; } = (int)Keys.F9;
    public int StepBackKey { get; init; }
    public int StepForwardKey { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public int[] Hotkeys => [NextKey, PreviousKey, Page1Key, Page2Key, Page3Key, Page4Key, LockKey, ResetKey, StepBackKey, StepForwardKey];
    internal bool UsesHotkey(int index) => index == 6 || (AutoAdvance ? index is >= 7 and <= 9 : index < 6);
    public void Validate()
    {
        if(HandSize is not (3 or 5)) throw new ArgumentException("手牌布局须为三牌或五牌。");
        if (Pages is < 1 or > 4 || Width is < 160 or > 7680 || Height is < 100 or > 4320 || FontSize is < 8 or > 72 || OpacityPercent is < 10 or > 100)
            throw new ArgumentException("分页、大小、字号或透明度超出允许范围。");
        var assigned = Hotkeys.Where((key, index) => key != 0 && UsesHotkey(index)).ToArray();
        if (assigned.Distinct().Count() != assigned.Length) throw new ArgumentException("快捷键不能重复。");
        foreach (int key in assigned)
        {
            var code = (Keys)key & Keys.KeyCode;
            if (!Enum.IsDefined(code) || (int)code > 255 ||
                ((Keys)key & ~(Keys.KeyCode | Keys.Control | Keys.Alt | Keys.Shift)) != 0 ||
                code is Keys.None or Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LControlKey or Keys.RControlKey or
                    Keys.LShiftKey or Keys.RShiftKey or Keys.LMenu or Keys.RMenu ||
                code is >= Keys.F6 and <= Keys.F9 && !(AutoAdvance && key == ResetKey && key == (int)Keys.F9))
                throw new ArgumentException("请选择有效按键，F6–F9 已用于录制与回放控制。");
        }
    }
}


