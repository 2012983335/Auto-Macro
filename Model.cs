using System.Globalization;
using System.Text.Json;

namespace BAAxis;

public enum ActionKind { KeyDown, KeyUp, MouseDown, MouseUp, Move, Wheel, SelectStudent, MouseClick }
public enum EndCheckMode { Remaining, AfterLastAction }
public sealed record StudentAlias(string From,string To);

public sealed class AxisEvent
{
    internal AxisEvent Snapshot() => (AxisEvent)MemberwiseClone();
    public string Remaining { get; set; } = "03:00.000";
    public ActionKind Action { get; set; }
    // Keyboard uses Windows scan codes. Mouse uses Left, Right, Middle, X1, X2.
    public string Code { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
    public bool Extended { get; set; }
    public int Delta { get; set; }
    public int StudentId { get; set; } = 1;
    public bool IsBattleStart { get; set; }
}

public sealed partial class AxisDocument
{
    internal AxisDocument Snapshot()
    {
        var copy=(AxisDocument)MemberwiseClone();
        copy.Events=Events.Select(e=>e.Snapshot()).ToList();
        copy.Students=Students.ToList();
        copy.StudentAliases=(StudentAliases??[]).ToList();
        copy.Skills=Skills.Select(s=>new SkillAction { SelectRemaining=s.SelectRemaining,ReleaseRemaining=s.ReleaseRemaining,StudentId=s.StudentId,X=s.X,Y=s.Y }).ToList();
        return copy;
    }
    public int Version { get; set; } = 4;
    public string Total { get; set; } = "03:00.000";
    public string End { get; set; } = "00:00.000";
    // Empty arrays are valid. A JSON object without any axis field is not a document.
    internal bool HasAxisData { get; private set; }
    public List<AxisEvent> Events { get; set { field = value; HasAxisData = true; } } = [];
    public long BattleStartOffsetMs { get; set; }
    public EndCheckMode EndMode { get; set; }
    public long EndWaitMs { get; set; } = 2000;
    public string PositionNotes { get; set; } = "";
    public string CardNotes { get; set; } = "";
    public string ScoreNotes { get; set; } = "";
    public string ManualGuideText { get; set { field = value; HasAxisData = true; } } = "";
    public List<StudentAlias> StudentAliases { get; set; } = [];
    public GuideDisplayOptions GuideDisplay { get; set; } = new();

    private const long MaxTimeMs = int.MaxValue * 60000L + 59999;
    public static long Parse(string value)
    {
        if (string.IsNullOrEmpty(value)) throw new ArgumentException("请填写时间，例如 03:00.000。");
        bool negative = value.StartsWith('-');
        var time = value.AsSpan(negative ? 1 : 0);
        static bool Digits(ReadOnlySpan<char> part, out int number) =>
            int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out number);
        if (time.Length < 9 || time[^7] != ':' || time[^4] != '.' ||
            !Digits(time[..^7], out int minutes) || !Digits(time[^6..^4], out int seconds) || seconds > 59 ||
            !Digits(time[^3..], out int milliseconds))
            throw new ArgumentException("时间格式应为 分:秒.毫秒，例如 03:00.000（秒数 00–59）。");
        long result = minutes * 60000L + seconds * 1000 + milliseconds;
        return negative ? -result : result;
    }

    public static string Format(long milliseconds)
    {
        long ms = Math.Abs(milliseconds);
        return string.Create(CultureInfo.InvariantCulture, $"{(milliseconds < 0 ? "-" : "")}{ms / 60000:D2}:{ms / 1000 % 60:D2}.{ms % 1000:D3}");
    }

    public List<(AxisEvent Event, long At)> Compile()
    {
        if (Version is not (1 or 2 or 3 or 4)) throw new ArgumentException("不支持此动作轴版本。");
        long total = Parse(Total), end = EndMode==EndCheckMode.Remaining?Parse(End):0;
        if (total <= 0 || !Enum.IsDefined(EndMode) || EndWaitMs is < 0 or > MaxTimeMs || BattleStartOffsetMs is < 0 or > MaxTimeMs)
            throw new ArgumentException("总时间、前置时长或收轴设置无效。");
        if (EndMode == EndCheckMode.Remaining && (end < 0 || end > total))
            throw new ArgumentException("按剩余时间收轴时，应填写 0 到总时长之间的时间。");
        int markers = 0;
        bool expand = Skills.Count != 0;
        foreach (var e in Events)
        {
            if (e.Action is ActionKind.SelectStudent or ActionKind.MouseClick) expand = true;
            if (e.IsBattleStart && (++markers > 1 || Parse(e.Remaining) != total))
                throw new ArgumentException("请重新标记开战零点，零点行的剩余时间须等于总时长。");
        }
        if (BattleStartOffsetMs > 0 && markers == 0)
            throw new ArgumentException("请重新标记开战零点，零点行的剩余时间须等于总时长。");
        // Recordings are already chronological. Imported axes may require a stable sort.
        var source = expand ? ExpandSelections(Events.Concat(ExpandSkills())) : Events;
        var ordered = new List<(AxisEvent Event, long At)>(Events.Count);
        bool sorted = true;
        foreach (var e in source)
        {
            long at = total - Parse(e.Remaining) + BattleStartOffsetMs;
            if (ordered.Count > 0 && at < ordered[^1].At) sorted = false;
            ordered.Add((e, at));
        }
        if (!sorted) ordered = ordered.OrderBy(item => item.At).ToList();
        var held = new HashSet<string>();
        foreach (var item in ordered)
        {
            var e = item.Event;
            if (!Enum.IsDefined(e.Action) || item.At < 0 || (EndMode == EndCheckMode.Remaining && item.At > BattleStartOffsetMs + total - end))
                throw new ArgumentException("动作必须位于起轴与收轴之间。");
            if (e.X < 0 || e.X >= 1920 || e.Y < 0 || e.Y >= 1080)
                throw new ArgumentException("坐标应位于 1920×1080 范围内。");
            if (e.Action is ActionKind.KeyDown or ActionKind.KeyUp)
            {
                if (!ushort.TryParse(e.Code, out var code) || code is 0 or > 255)
                    throw new ArgumentException("键盘 Code 应为扫描码 1–255，可用录制取得。");
            }
            if (e.Action is ActionKind.MouseDown or ActionKind.MouseUp && !Native.Buttons.Contains(e.Code))
                throw new ArgumentException("鼠标 Code 应为 Left、Right、Middle、X1 或 X2。");
            if (e.Action is ActionKind.KeyDown or ActionKind.MouseDown)
            {
                if (!held.Add(Identity(e))) throw new ArgumentException("同一按键重复按下，请补充松开事件。");
            }
            if (e.Action is ActionKind.KeyUp or ActionKind.MouseUp)
            {
                if (!held.Remove(Identity(e))) throw new ArgumentException("松开事件前缺少对应按下事件。");
            }
        }
        if (held.Count != 0) throw new ArgumentException("动作轴存在未松开的键鼠。");
        return ordered;
    }

    public long CheckAt(List<(AxisEvent Event,long At)> events) => EndMode == EndCheckMode.AfterLastAction
        ? (events.Count == 0 ? BattleStartOffsetMs : events[^1].At) + EndWaitMs
        : BattleStartOffsetMs + Parse(Total) - Parse(End);

    public static string Identity(AxisEvent e)
    {
        bool keyboard = e.Action is ActionKind.KeyDown or ActionKind.KeyUp;
        string code = keyboard && ushort.TryParse(e.Code, out var scan) ? scan.ToString(CultureInfo.InvariantCulture) : e.Code;
        return $"{(keyboard ? "K" : "M")}/{code}/{keyboard && e.Extended}";
    }
    public static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
}
