namespace BAAxis;

internal sealed class AutoGuideSession
{
    internal sealed record Step(string Text, bool Hina, bool Charge, int Count,int StudentId=0,bool Copied=false,int SourceLine=0);
    private sealed record State(int Row, int Part, int Shots, int Required, bool Opening, int HinaSlot=-1);
    private State state = new(0, 0, 0, 1, false);
    private long? displayDeadline;
    private readonly HashSet<int> transitions = [];
    private readonly int[] stepLines;
    public Step[] Steps { get; }
    public string[] DisplayLines { get; }
    public int Row => state.Row;
    public int Part => state.Part;
    public int DisplayRow { get; private set; }
    public bool Complete => Row >= Steps.Length;
    public bool TransitionBefore(int row) => transitions.Contains(row);
    public bool Accepts(GuideCastKind kind,int slot=-1)
    {
        if(Complete) return false;
        var step=Steps[Row];
        if(step.Hina)
        {
            bool opening=state.Opening && Part==0;
            return kind==(opening?GuideCastKind.HinaOpen:GuideCastKind.HinaShot) &&
                (opening || state.HinaSlot<0 || slot==state.HinaSlot);
        }
        if(step.StudentId==10134) return kind==(step.Charge?GuideCastKind.Charge:GuideCastKind.Fire);
        if(step.StudentId==20041) return kind==GuideCastKind.Copy;
        return true;
    }
    public AutoGuideSession(string text,IEnumerable<StudentAlias>? aliases=null)
    {
        var stepTransitions = new HashSet<int>();
        Steps = StudentNames.Parse(text,aliases,stepTransitions);
        if (Steps.Length == 0) throw new ArgumentException("请填写轴文本，每行一步。");
        var source = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        stepLines = new int[Steps.Length + 1];
        var display = new List<string>();
        int step = 0;
        foreach (var line in Steps.GroupBy(item => item.SourceLine))
        {
            if (stepTransitions.Contains(step)) transitions.Add(display.Count);
            foreach (var _ in line) stepLines[step++] = display.Count;
            display.Add(source[line.Key - 1].Trim());
        }
        stepLines[step] = display.Count;
        if (stepTransitions.Contains(step)) transitions.Add(display.Count);
        DisplayLines = display.ToArray();
        // Validate the full shot sequence before showing a guide, not during a cast.
        int shots=0;
        for(int row=0;row<Steps.Length;row++)
        {
            var next=Enter(row,shots);
            if(Steps[row].Hina) shots=(next.Opening?3:shots)-(next.Required-(next.Opening?1:0));
        }
        state = Enter(0, 0);
    }
    private State Enter(int row, int shots)
    {
        if (row == Steps.Length) return new(row, 0, shots, 1, false);
        var step = Steps[row];
        bool opening = step.Hina && shots == 0;
        int required = step.Hina ? (opening ? 1 : 0) + Math.Max(opening ? 0 : 1, step.Count) : Math.Max(1, step.Count);
        if (step.Hina && !opening && required > shots)
            throw new ArgumentException($"第 {row + 1} 行要求的礼奈枪数超过剩余枪数。");
        return new(row, 0, shots, required, opening);
    }
    public void Confirm(long now,int slot=-1)
    {
        if (Complete) return;
        int shots = state.Shots;
        if (Steps[Row].Hina) shots = state.Opening && Part == 0 ? 3 : shots - 1;
        int hinaSlot=Steps[Row].Hina && state.Opening && Part==0?slot:state.HinaSlot;
        var next = state with { Part = Part + 1, Shots = shots, HinaSlot=hinaSlot };
        bool rowDone = next.Part == next.Required;
        if (rowDone) next = Enter(Row + 1, shots) with {HinaSlot=hinaSlot};
        bool lineDone = stepLines[state.Row] != stepLines[next.Row];
        state = next;
        if (lineDone) displayDeadline ??= now + 500;
    }
    public void Reset()
    {
        state = Enter(0, 0); DisplayRow = 0; displayDeadline = null;
    }
    public bool Tick(long now)
    {
        if (!displayDeadline.HasValue || now < displayDeadline.Value) return false;
        DisplayRow = stepLines[Row]; displayDeadline = null; return true;
    }
}
