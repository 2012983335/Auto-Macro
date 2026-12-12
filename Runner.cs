using System.Diagnostics;
using System.Globalization;

namespace BAAxis;

internal sealed class Runner
{
    private const int FrameIntervalMs = 17; // One 60 Hz frame, rounded up for millisecond axes.
    private readonly object gate = new();
    private readonly Dictionary<string, AxisEvent> held = [];
    private readonly Stopwatch clock = new();
    private readonly AxisDocument document;
    private readonly int limit;
    private readonly Action<AxisEvent> sendInput;
    private readonly Func<Rectangle, Bitmap> captureScreen;
    private readonly Func<bool>? targetActive;
    private List<(AxisEvent Event, long At)>? prepared;
    private bool stopped, paused, restart, reopening;
    private bool interrupted;
    private double liveBattleOffset;
    public Action<string>? Status;
    public Action? Finished;
    public long SentCount { get; private set; }
    public bool NeedsRelease { get { lock (gate) return held.Count != 0; } }
    public long LateCount { get; private set; }
    public double MaxDelay { get; private set; }
    public Runner(AxisDocument document, int limit, Action<AxisEvent>? sendInput = null, Func<Rectangle, Bitmap>? captureScreen = null, Func<bool>? targetActive = null)
    {
        this.document = document; this.limit = limit;
        this.sendInput = sendInput ?? Native.Send;
        this.captureScreen = captureScreen ?? Capture;
        this.targetActive = targetActive;
        liveBattleOffset=document.BattleStartOffsetMs;
    }
    public string Remaining { get { lock (gate) return clock.Elapsed.TotalMilliseconds < liveBattleOffset ? "前置重开 " + AxisDocument.Format((long)(liveBattleOffset-clock.Elapsed.TotalMilliseconds)) : AxisDocument.Format((long)(AxisDocument.Parse(document.Total)+liveBattleOffset-clock.Elapsed.TotalMilliseconds)); } }
    public void Stop() { lock (gate) { stopped = true; clock.Stop(); Release(); Monitor.PulseAll(gate); } }
    public void Restart()
    {
        lock (gate)
        {
            if ((reopening && !paused) || restart) return;
            restart = true;
            paused = false;
            interrupted = false;
            Release();
            Monitor.PulseAll(gate);
        }
    }
    public void Pause()
    {
        lock (gate)
        {
            if (interrupted) { Status?.Invoke("长按已中断，请按 F9 重来或 F8 停止"); return; }
            paused = !paused;
            if (paused) { clock.Stop(); interrupted = held.Count > 0; Release(); }
            else clock.Start();
            Status?.Invoke(paused ? (interrupted ? "长按已中断，请按 F9 重来" : "已暂停，F7 继续") : "继续执行");
            Monitor.PulseAll(gate);
        }
    }
    private void Release()
    {
        var failures = new List<Exception>();
        foreach (var pair in held.ToArray())
        {
            var e = pair.Value;
            var up = new AxisEvent { Action = e.Action == ActionKind.KeyDown ? ActionKind.KeyUp : ActionKind.MouseUp, Code = e.Code, Extended = e.Extended, X = e.X, Y = e.Y };
            try
            {
                sendInput(up);
                held.Remove(pair.Key);
            }
            catch (Exception ex)
            {
                failures.Add(new IOException($"{pair.Key} 松开发送失败", ex));
            }
        }
        if (failures.Count == 0) return;
        stopped = true;
        clock.Stop();
        Monitor.PulseAll(gate);
        throw new IOException("未能释放 " + string.Join("、", held.Keys), new AggregateException(failures));
    }
    private void Send(AxisEvent e)
    {
        sendInput(e);
        if (e.Action is ActionKind.KeyDown or ActionKind.MouseDown) held[AxisDocument.Identity(e)] = new() { Action = e.Action, Code = e.Code, Extended = e.Extended, X = e.X, Y = e.Y };
        if (e.Action is ActionKind.KeyUp or ActionKind.MouseUp) held.Remove(AxisDocument.Identity(e));
        if (e.Action == ActionKind.Move)
            foreach (var down in held.Values)
                if (down.Action == ActionKind.MouseDown) { down.X = e.X; down.Y = e.Y; }
    }
    private void CheckTarget()
    {
        if (targetActive?.Invoke() == false) throw new InvalidOperationException("游戏窗口已离开前台，回放已停止。");
    }
    private void Wait(double target)
    {
        while (true)
        {
            lock (gate)
            {
                if (stopped) throw new OperationCanceledException();
                if (restart) throw new RestartRequested();
                if (paused) { Monitor.Wait(gate, 20); continue; }
                double remaining = target - clock.Elapsed.TotalMilliseconds;
                if (remaining <= 0) return;
                if (remaining > 2) CheckTarget();
                if (remaining > 2) Monitor.Wait(gate, Math.Max(1, (int)Math.Min(remaining - 1, 10)));
            }
            Thread.SpinWait(100);
        }
    }
    private void Delay(int ms) => Wait(clock.Elapsed.TotalMilliseconds + ms);
    private double SendAt(AxisEvent e, double at)
    {
        while (true)
        {
            Wait(at);
            lock (gate)
            {
                if (stopped) throw new OperationCanceledException();
                if (restart) throw new RestartRequested();
                if (paused) continue;
                CheckTarget();
                Send(e);
                return clock.Elapsed.TotalMilliseconds;
            }
        }
    }
    private void Tap(string scan, bool mouse = false, Point position = default)
    {
        SendAt(new() { Action = mouse ? ActionKind.MouseDown : ActionKind.KeyDown, Code = mouse ? "Left" : scan, X = position.X, Y = position.Y }, clock.Elapsed.TotalMilliseconds);
        SendAt(new() { Action = mouse ? ActionKind.MouseUp : ActionKind.KeyUp, Code = mouse ? "Left" : scan, X = position.X, Y = position.Y }, clock.Elapsed.TotalMilliseconds + 40);
    }
    private bool ShouldContinue()
    {
        Status?.Invoke("按 Esc 检查是否进入下一轮");
        Tap("1");
        double deadline=clock.Elapsed.TotalMilliseconds+2000;
        using var sample=RestartDetection.CreateSample();
        while(clock.Elapsed.TotalMilliseconds<deadline)
        {
            Delay(100);
            using var screen=captureScreen(RestartDetection.Region);
            if(!Matches(sample,screen)) continue;
            Status?.Invoke("已识别暂停菜单，关闭菜单后执行下一轮前置重开");
            Tap("1");
            return true;
        }
        Status?.Invoke("未出现暂停菜单，已结束循环");
        return false;
    }
    public List<(AxisEvent Event, long At)> Prepare()
    {
        if (document.Events.Count == 0 && document.Skills.Count == 0)
            throw new ArgumentException("当前轴没有录制操作。请先按 F6 录制，或打开已有动作轴。");
        if(limit>1 && document.BattleStartOffsetMs<=0)
            throw new ArgumentException("循环前请录下开头重开操作，并标记开战零点。旧轴可单次执行。");
        return prepared ??= document.Compile();
    }
    public void Run()
    {
        var previousPriority=Thread.CurrentThread.Priority;
        bool timerPeriodSet=false;
        StreamWriter? timingLog=null;
        try
        {
            try
            {
                Directory.CreateDirectory("logs");
                timingLog=new StreamWriter(Path.Combine("logs",DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N")+".csv"),false,System.Text.Encoding.UTF8,65536);
                timingLog.WriteLine("round,event,planned_ms,actual_ms,error_ms");
            }
            catch(Exception ex) {Status?.Invoke("日志创建失败："+ex.Message);}
            timerPeriodSet=Native.timeBeginPeriod(1)==0;
            Thread.CurrentThread.Priority=ThreadPriority.AboveNormal;
            var events=Prepare();
            long checkAt=document.CheckAt(events);
            int round=1;
            while(round<=limit)
            {
                try
                {
                    lock(gate) { if(stopped) throw new OperationCanceledException(); liveBattleOffset=document.BattleStartOffsetMs; clock.Restart(); if(paused) clock.Stop(); }
                    Status?.Invoke($"执行第 {round}/{limit} 轮 · 前置重开及战斗轴");
                    int index=0;
                    double battleShift=0;
                    (long Planned, double Sent)? lastButton = null;
                    var lastByButton = new Dictionary<string, (long Planned, double Sent)>();
                    foreach(var item in events)
                    {
                        double planned=item.At+battleShift;
                        double target=planned;
                        string? button = item.Event.Action is ActionKind.KeyDown or ActionKind.KeyUp or ActionKind.MouseDown or ActionKind.MouseUp
                            ? AxisDocument.Identity(item.Event) : null;
                        if (button != null)
                        {
                            // Keep recorded frame-sized gaps even when overdue inputs are catching up.
                            if (lastButton is { } previous && item.At - previous.Planned >= FrameIntervalMs)
                                target = Math.Max(target, previous.Sent + FrameIntervalMs);
                            if (lastByButton.TryGetValue(button, out var same) && item.At - same.Planned >= FrameIntervalMs)
                                target = Math.Max(target, same.Sent + FrameIntervalMs);
                        }
                        double actual=SendAt(item.Event,target);
                        if (button != null)
                        {
                            var sent = (item.At, actual);
                            lastButton = sent;
                            lastByButton[button] = sent;
                        }
                        if(item.Event.IsBattleStart)
                        {
                            battleShift=actual-item.At;
                            lock(gate) liveBattleOffset=actual;
                        }
                        double delay = actual - planned;
                        SentCount++;
                        if (delay > 1000d / 60) LateCount++;
                        MaxDelay = Math.Max(MaxDelay, delay);
                        if(timingLog!=null)
                        {
                            try {WriteTiming(timingLog, round, index, planned, actual, delay);}
                            catch(Exception ex) {Status?.Invoke("日志写入失败："+ex.Message);try {timingLog.Dispose();} catch { } timingLog=null;}
                        }
                        index++;
                    }
                    Status?.Invoke("操作执行完毕，等待收轴判定时间");
                    Wait(document.EndMode==EndCheckMode.AfterLastAction ? clock.Elapsed.TotalMilliseconds+document.EndWaitMs : checkAt+battleShift);
                    lock(gate) Release();
                    if(round==limit) { Status?.Invoke("已达到次数上限"); break; }
                    lock(gate) reopening=true;
                    bool next;
                    try { next=ShouldContinue(); }
                    finally { lock(gate) reopening=false; }
                    if(!next) break;
                    round++;
                }
                catch(RestartRequested)
                {
                    lock(gate) { restart=false; paused=false; interrupted=false; Release(); }
                    if(document.BattleStartOffsetMs<=0) throw new ArgumentException("此轴尚无前置重开片段，请先标记开战零点。");
                    Status?.Invoke("重试本轮，将重新执行前置重开片段");
                }
            }
        }
        catch(OperationCanceledException) { Status?.Invoke("已停止"); }
        catch(Exception ex) { Status?.Invoke(ex.Message); }
        finally
        {
            lock(gate) { try { Release(); } catch(Exception ex) { Status?.Invoke("释放失败，请按 F8 重试或手动松开键鼠。"+ex.Message); } }
            if(timerPeriodSet) Native.timeEndPeriod(1);
            Thread.CurrentThread.Priority=previousPriority;
            try { timingLog?.Dispose(); }
            catch(Exception ex) { Status?.Invoke("日志保存失败："+ex.Message); }
            Finished?.Invoke();
        }
    }
    private static void WriteTiming(StreamWriter log, int round, int index, double planned, double actual, double delay)
    {
        Span<char> line = stackalloc char[128];
        if (line.TryWrite(CultureInfo.InvariantCulture, $"{round},{index},{planned:F3},{actual:F3},{delay:F3}", out int length))
            log.WriteLine(line[..length]);
        else throw new IOException("回放日志行过长。");
    }
    public static Bitmap Capture(Rectangle region)
    {
        var image = new Bitmap(region.Width, region.Height);
        try
        {
            using var g = Graphics.FromImage(image);
            g.CopyFromScreen(region.Location, Point.Empty, region.Size);
            return image;
        }
        catch { image.Dispose(); throw; }
    }
    public static bool Matches(Bitmap a, Bitmap b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a.Size != b.Size) return false;
        var bounds = new Rectangle(Point.Empty, a.Size);
        using var sample = new PixelRegion(a, bounds);
        using var frame = new PixelRegion(b, bounds);
        long error = 0, count = 0;
        for (int y = 0; y < bounds.Height; y += 2)
            for (int x = 0; x < bounds.Width; x += 2)
            { var p = sample[x,y]; var q = frame[x,y]; error += Math.Abs(p.R-q.R)+Math.Abs(p.G-q.G)+Math.Abs(p.B-q.B); count += 3; }
        return count > 0 && error / (double)count <= 12;
    }
    private sealed class RestartRequested : Exception;
}

