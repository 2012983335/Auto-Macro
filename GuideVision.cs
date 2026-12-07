using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Collections.Concurrent;
using System.Text.Json;

namespace BAAxis;

internal enum GuideCastKind { Charge, Fire, Copy, HinaOpen, HinaShot, Unknown }
internal sealed record GuideCast(GuideCastKind Kind, int Slot, long At, int Generation);
internal readonly record struct CardAppearance(double Saturation, double Brightness);

// A cast needs a selection, a release attempt and a sustained cooldown image.
// Cost is intentionally not used as a completion condition.
internal sealed class GuideCastDetector
{
    private sealed class Attempt(int slot, CardAppearance before, long started)
    {
        public int Slot = slot;
        public CardAppearance Before = before;
        public long Started = started;
        public long? Released;
        public bool SelectionSeen;
        public int CooldownFrames;
        public GuideCastKind Kind = GuideCastKind.Unknown;
        public bool WaitForReady;
    }
    private readonly List<Attempt> pending = [];
    private long pausedDuration;
    private long? pauseStarted;
    private long ActiveTime(long now) => now-pausedDuration-(pauseStarted.HasValue?now-pauseStarted.Value:0);
    public int Generation { get; private set; }
    public bool SelectingCopy => pending.LastOrDefault() is { SelectionSeen:true, Released:null, Kind:GuideCastKind.Copy };
    public void CancelSelection() => pending.Clear();
    public void Reset()
    {
        Generation++;
        pending.Clear();
        pauseStarted=null;pausedDuration=0;
    }
    public void Select(int slot, CardAppearance before, long now)
    {
        now=ActiveTime(now);
        // Preserve released casts while the next card is already being selected.
        pending.RemoveAll(item => !item.Released.HasValue);
        bool sameSlot=pending.Any(item=>item.Slot==slot);
        // A later use of the same slot must have its own ready -> cooldown cycle.
        // With no cooldown evidence for an older request, a reselection replaces it.
        pending.RemoveAll(item=>item.Slot==slot && item.CooldownFrames==0);
        pending.Add(new(slot,before,now){WaitForReady=sameSlot});
    }
    public void Release(long now)
    {
        now=ActiveTime(now);
        var attempt=pending.LastOrDefault();
        if(attempt!=null) attempt.Released ??= now;
    }
    public GuideCast? Observe(CardAppearance[] cards, bool selecting, GuideCastKind kind, long now,bool paused=false)
    {
        if(paused){pauseStarted??=now;return null;}
        if(pauseStarted.HasValue){pausedDuration+=now-pauseStarted.Value;pauseStarted=null;}
        long observedAt=now;
        now=ActiveTime(now);
        pending.RemoveAll(item => now-item.Started>10000 || item.Released.HasValue && now-item.Released.Value>1800);
        var latest=pending.LastOrDefault();
        if(latest!=null && selecting)
        {
            latest.SelectionSeen=true;
            if(kind!=GuideCastKind.Unknown) latest.Kind=kind;
        }
        foreach(var attempt in pending)
        {
            if(attempt.Slot>=cards.Length) continue;
            var current=cards[attempt.Slot];
            if(attempt.WaitForReady && current.Saturation>Math.Max(.18,attempt.Before.Saturation*.7)) attempt.WaitForReady=false;
            if(attempt.WaitForReady || !attempt.SelectionSeen || !attempt.Released.HasValue || selecting && attempt==latest) continue;
            bool gray=current.Saturation<Math.Min(.13,attempt.Before.Saturation*.55) && current.Brightness is > .1 and < .83;
            attempt.CooldownFrames=gray?attempt.CooldownFrames+1:0;
        }
        var first=pending.FirstOrDefault();
        if(first==null || first.CooldownFrames<2) return null;
        pending.RemoveAt(0);
        return new GuideCast(first.Kind,first.Slot,observedAt,Generation);
    }
}

internal sealed class GuideVision : IDisposable
{
    private readonly object gate=new();
    private readonly GuideCastDetector detector=new();
    private readonly CancellationTokenSource cancellation=new();
    private nint gameWindow;
    private bool finished;
    private readonly int handSize;
    private readonly Action<GuideCast> completed;
    private readonly Action<string> status;
    private CardAppearance[]? lastCards;
    private CardAppearance[]? readyCards;
    private bool escapeHeld;
    private int inputVersion;
    private readonly HashSet<string> pressedNumbers=[];
    private readonly ConcurrentQueue<(long At,AxisEvent Input)> inputs=[];
    private readonly int[] centers;
    public volatile bool Enabled;
    public int Generation {get {lock(gate) return detector.Generation;}}
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window,out uint processId);
    public GuideVision(int handSize,Action<GuideCast> completed,Action<string> status)
    {
        this.handSize=handSize;this.completed=completed;this.status=status;
        centers=handSize==5?[1197,1317,1437,1557,1677]:[1347,1497,1647];
        new Thread(Run){IsBackground=true,Name="Guide frame observer"}.Start();
    }
    private static bool IsGameWindow(nint window)
    {
        GetWindowThreadProcessId(window,out uint id);
        try {using var process=Process.GetProcessById((int)id);return process.ProcessName.Equals("BlueArchive",StringComparison.OrdinalIgnoreCase);}
        catch(ArgumentException){return false;}
        catch(InvalidOperationException){return false;}
        catch(System.ComponentModel.Win32Exception){return false;}
    }
    public void Reset() {lock(gate){detector.Reset();lastCards=null;readyCards=null;pressedNumbers.Clear();escapeHeld=false;inputVersion++;}}
    public void Input(AxisEvent input)
    {
        if(input.Action==ActionKind.Move) return;
        nint foreground = Volatile.Read(ref gameWindow);
        if(!Enabled || foreground == 0 || foreground != GetForegroundWindow()) return;
        lock(gate)
        {
            if(lastCards==null) return;
            long now=Environment.TickCount64;
            if(input.Action is ActionKind.MouseDown or ActionKind.MouseUp ||
                input.Action is ActionKind.KeyDown or ActionKind.KeyUp && int.TryParse(input.Code,out int code) && code is >=1 and <=6)
                inputs.Enqueue((now,input));
            if(input.Action==ActionKind.KeyUp){pressedNumbers.Remove(input.Code);if(input.Code=="1") escapeHeld=false;return;}
            if(input.Action==ActionKind.KeyDown && input.Code=="1")
            {
                // Esc can pause an in-flight cast. Only a right-click cancels here.
                if(!escapeHeld){escapeHeld=true;inputVersion++;}
                return;
            }
            if(input.Action==ActionKind.MouseDown && input.Code=="Right") {detector.CancelSelection();inputVersion++;return;}
            if(input.Action==ActionKind.KeyDown && int.TryParse(input.Code,out int scan) && scan>=2 && scan<=handSize+1)
            {
                if(!pressedNumbers.Add(input.Code)) return;
                if(detector.SelectingCopy) detector.Release(now);
                else detector.Select(scan-2,readyCards?[scan-2]??lastCards[scan-2],now);
                inputVersion++;
            }
            if(input.Action==ActionKind.MouseDown && input.Code=="Left" && input.Y is > 830 and < 1025)
            {
                int slot=Array.FindIndex(centers,x=>Math.Abs(input.X-x)<(handSize==5?55:65));
                if(slot>=0)
                {
                    if(detector.SelectingCopy) detector.Release(now);
                    else detector.Select(slot,readyCards?[slot]??lastCards[slot],now);
                    inputVersion++;
                }
            }
            if(input.Action==ActionKind.MouseUp && input.Code=="Left" &&
                !(input.Y>830 && centers.Any(x=>Math.Abs(input.X-x)<(handSize==5?55:65)))) {detector.Release(now);inputVersion++;}
        }
    }
    private void Run()
    {
        StreamWriter? trace=null;
        try
        {
            try
            {
                Directory.CreateDirectory("logs");
                trace=new StreamWriter(Path.Combine("logs","guide-"+Guid.NewGuid().ToString("N")+".jsonl"));
                trace.WriteLine(JsonSerializer.Serialize(new {Type="start",Utc=DateTime.UtcNow,At=Environment.TickCount64,HandSize=handSize}));
            }
            catch(IOException){trace=null;}
            catch(UnauthorizedAccessException){trace=null;}
            var templates=LoadTemplates();
            using var pauseSample=RestartDetection.CreateSample();
            nint lastForeground = 0;
            bool inGame = false;
            while(!cancellation.IsCancellationRequested)
            {
                nint foreground = Enabled ? GetForegroundWindow() : 0;
                if (foreground != lastForeground)
                {
                    inGame = foreground != 0 && IsGameWindow(foreground);
                    Volatile.Write(ref gameWindow, inGame ? foreground : 0);
                    if (lastForeground != 0) Reset();
                    lastForeground = foreground;
                }
                if(!inGame) {cancellation.Token.WaitHandle.WaitOne(50);continue;}
                if(SystemInformation.VirtualScreen.Width<1920 || SystemInformation.VirtualScreen.Height<1080)
                    throw new InvalidOperationException("自动识别需要 1920×1080 游戏画面。");
                long started=Environment.TickCount64;
                int version;
                lock(gate) version=inputVersion;
                using var menu=Runner.Capture(RestartDetection.Region);
                bool paused=Runner.Matches(pauseSample,menu);
                using var frame=Runner.Capture(new Rectangle(0,0,300,150));
                using var hand=Runner.Capture(new Rectangle(1160,875,560,120));
                var cards=centers.Select(x=>ReadCard(hand,new Rectangle(x-1195,handSize==5?50:10,70,65))).ToArray();
                bool selecting=HasSelectionBanner(frame);
                var kind=selecting ? Classify(frame,templates) : GuideCastKind.Unknown;
                GuideCast? cast;
                lock(gate)
                {
                    cast=null;
                    if(version==inputVersion)
                    {
                        if(!paused)
                        {
                            lastCards=cards;readyCards??=(CardAppearance[])cards.Clone();
                            for(int i=0;i<cards.Length;i++) if(cards[i].Saturation>.18) readyCards[i]=cards[i];
                        }
                        cast=detector.Observe(cards,selecting,kind,Environment.TickCount64,paused);
                    }
                }
                if(cast!=null) completed(cast);
                try
                {
                    while(inputs.TryDequeue(out var input))
                        trace?.WriteLine(JsonSerializer.Serialize(new {Type="input",input.At,input.Input}));
                    if(cast!=null) trace?.WriteLine(JsonSerializer.Serialize(new {Type="cast",Cast=cast}));
                }
                catch(IOException){try{trace?.Dispose();}catch(IOException){} trace=null;}
                int remaining=(int)Math.Max(1,17-(Environment.TickCount64-started));
                cancellation.Token.WaitHandle.WaitOne(remaining);
            }
        }
        catch(Exception ex){if(!cancellation.IsCancellationRequested) status("自动识别已暂停："+ex.Message);}
        finally
        {
            Volatile.Write(ref gameWindow, 0);
            try { trace?.Dispose(); } catch (IOException) { }
            lock (gate) { finished = true; cancellation.Dispose(); }
        }
    }
    private static Bitmap Load(string name)
    {
        using var stream=typeof(GuideVision).Assembly.GetManifestResourceStream("BAAxis.GuideRecognition."+name)!;
        using var image=new Bitmap(stream);return new Bitmap(image);
    }
    internal static (GuideCastKind Kind,bool[] Mask)[] LoadTemplates()
    {
        (GuideCastKind,string)[] names=[(GuideCastKind.Charge,"aris-charge"),(GuideCastKind.Fire,"aris-fire"),
            (GuideCastKind.Copy,"rio-copy"),(GuideCastKind.HinaOpen,"hina-open"),(GuideCastKind.HinaShot,"hina-shot")];
        return names.Select(item=> {using var image=Load(item.Item2+"-header.png");return (item.Item1,HeaderMask(image));}).ToArray();
    }
    internal static GuideCastKind Classify(Bitmap frame,(GuideCastKind Kind,bool[] Mask)[] templates)
    {
        var matches=templates.Select(item=>(item.Kind,Error:HeaderDistance(frame,item.Mask))).OrderBy(item=>item.Error).ToArray();
        return matches[0].Error<.035 && matches[1].Error-matches[0].Error>.03?matches[0].Kind:GuideCastKind.Unknown;
    }
    internal static CardAppearance ReadCard(Bitmap frame,Rectangle rectangle)
    {
        double saturation=0,brightness=0;int count=0;
        for(int y=rectangle.Top;y<rectangle.Bottom;y+=3)
            for(int x=rectangle.Left;x<rectangle.Right;x+=3)
            {
                var color=frame.GetPixel(x,y);
                saturation+=color.GetSaturation();brightness+=color.GetBrightness();count++;
            }
        return new(saturation/count,brightness/count);
    }
    internal static bool HasSelectionBanner(Bitmap frame)
    {
        int white=0,total=0;
        for(int y=50;y<110;y+=6) for(int x=180;x<280;x+=6)
        {
            var color=frame.GetPixel(x,y);if(color.R>180 && color.G>180 && color.B>180) white++;total++;
        }
        return white>total*.5;
    }
    internal static double HeaderDistance(Bitmap frame,Bitmap template)
        => HeaderDistance(frame,HeaderMask(template));
    private static bool[] HeaderMask(Bitmap template)
    {
        var mask=new List<bool>();
        for(int y=12;y<84;y++) for(int x=8;x<82;x++)
        {
            var color=template.GetPixel(x,y);
            mask.Add(color.R>190 && color.G>190 && color.B>190);
        }
        return mask.ToArray();
    }
    private static double HeaderDistance(Bitmap frame,bool[] template)
    {
        int different=0,total=0;
        for(int y=12;y<84;y++) for(int x=8;x<82;x++)
        {
            var a=frame.GetPixel(x+72,y+42);
            bool whiteA=a.R>190&&a.G>190&&a.B>190,whiteB=template[total];
            if(whiteA!=whiteB) different++;total++;
        }
        return (double)different/total;
    }
    public void Dispose()
    {
        Enabled = false;
        lock (gate) { if (!finished) cancellation.Cancel(); }
    }
}
