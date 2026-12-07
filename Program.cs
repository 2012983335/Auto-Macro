using System.Diagnostics;

namespace BAAxis;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Contains("--window-message-test")) { MainForm.CheckWindowMessages(); return; }
        ApplicationConfiguration.Initialize();
        if (args.Contains("--click-self-test")) { ClickChecks.RunAsync(args.Skip(1).FirstOrDefault()).GetAwaiter().GetResult(); return; }
        if (args.Contains("--click-live-test")) { MainForm.CheckLiveClicks(); return; }
        if (args.Contains("--drag-self-test")) { MainForm.RunDragChecks(); return; }
        if(args.Contains("--esc-self-test")) {Console.WriteLine(GuideStressChecks.RepeatedPauses());return;}
        if(args.Contains("--vision-self-test")) {VisionChecks.Run(args[1]);return;}
        if (args.Contains("--guide-self-test")) { GuideChecks.Run(); return; }
        if (args.Contains("--self-test")) { SelfTest.Run(args.Skip(1).ToArray()); return; }
        if (args.Contains("--ui-self-test")) { MainForm.RunEditorChecks(); return; }
        if (args.Contains("--large-axis-test")) { MainForm.CheckLargeAxis(); return; }
        Application.Run(new MainForm(WorkspacePreferences.DefaultPath));
    }
}

internal sealed partial class MainForm : Form
{
    private AxisDocument document = new() { GuideDisplay = new() { Locked = false } };
    private readonly TextBox total = new() { Text = "03:00.000", Width = 95 };
    private readonly TextBox end = new() { Text = "00:00.000", Width = 95 };
    private readonly NumericUpDown count = new() { Minimum = 1, Maximum = 100000, Value = 1, Width = 75 };
    private readonly DataGridView grid = new AxisGrid { Dock = DockStyle.Fill, AutoGenerateColumns = false, AllowUserToAddRows = true, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None };
    private readonly Label status = new BufferedLabel { Visible = false };
    private readonly Recorder recorder;
    private readonly Stopwatch recordingClock = new();
    private readonly HashSet<string> recordingHeld = [];
    private readonly Dictionary<string, AxisEvent> recordingDown = [];
    private readonly System.Windows.Forms.Timer displayTimer = new() { Interval = 100 };
    private Runner? runner;
    private Thread? worker;
    private bool recording;
    private bool cancelPendingPlayback;
    private long recordingHintUntil;
    private long recordingTotal;
    private bool guideWasObscured;
    private DateTime recordOverwriteUntil;
    private string? filePath;
    private readonly StatusOverlay overlay = new();
    public MainForm(string? preferencesPath = null)
    {
        this.preferencesPath = preferencesPath;
        InitializeThemeLayout();
        grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "Remaining", HeaderText = "剩余时间" });
        grid.Columns.Add(new DataGridViewComboBoxColumn { DataPropertyName = "Action", HeaderText = "动作", DataSource = Enum.GetValues<ActionKind>().Select(a => new { Value=a, Text=a switch { ActionKind.SelectStudent=>"选学生", ActionKind.MouseClick=>"鼠标点击", ActionKind.KeyDown=>"按键按下", ActionKind.KeyUp=>"按键松开", ActionKind.MouseDown=>"鼠标按下", ActionKind.MouseUp=>"鼠标松开", ActionKind.Move=>"鼠标移动", _=>"滚轮" } }).ToList(), DisplayMember="Text", ValueMember="Value" });
        foreach (var name in new[] { "Code", "X", "Y", "Delta" }) grid.Columns.Add(new DataGridViewTextBoxColumn { Name=name, DataPropertyName = name, HeaderText = name is "X" or "Y" ? "鼠标 "+name : name });
        grid.Columns.Add(new DataGridViewCheckBoxColumn { DataPropertyName = "Extended", HeaderText = "扩展键" });
        grid.DataError += (_, e) => { e.ThrowException = false; status.Text = "单元格格式错误，请修正后继续。"; };
        grid.Columns.Add(new DataGridViewCheckBoxColumn { DataPropertyName="IsBattleStart",HeaderText="开战零点",ReadOnly=true });
        InitializeVirtualGrid();
        recorder = new Recorder(captureMouse: false); recorder.Captured = CaptureEvent;
        recorder.ControlKey = key => { if (IsHandleCreated && !IsDisposed) BeginInvoke(() => HandleControlKey(key)); };
        status.TextChanged += (_, _) =>
        {
            bool show = status.Text.Length > 0;
            statusUntil = Environment.TickCount64 + 6000;
            if (statusHost.Visible != show) statusHost.Visible = show;
            if (status.Visible != show) status.Visible = show;
            UpdateRecordingOverlay();
        };
        Bind();
        RestoreWorkspacePreferences();
        InitializeClickModule();
        displayTimer.Tick+=(_,_)=>
        {
            if (recording && Environment.TickCount64 >= recordingHintUntil)
                status.Text = "已录制 " + AxisDocument.Format(recordingClock.ElapsedMilliseconds);
            else if (runner == null && !fileBusy && status.Text.Length > 0 && Environment.TickCount64 >= statusUntil)
            {
                showMacroNotification = false;
                status.Text = "";
            }
            if (runner != null) UpdateRecordingOverlay();
            if(guideVision!=null && guideOverlay!=null)
            {
                bool obscured=guideOverlay.Options.Locked && guideOverlay.RecognitionOccluded;
                bool shouldObserve = guideOverlay.Options.Locked && !obscured && !resizing;
                if (shouldObserve != guideVision.Enabled)
                {
                    try { recorder.SetMouseCapture(shouldObserve || clickEngine.Enabled); guideVision.Enabled = shouldObserve; }
                    catch (System.ComponentModel.Win32Exception ex) { status.Text = ex.Message; }
                }
                const string warning="已锁定穿透 · 识别暂停，请移开技能提示、手牌或暂停按钮区域";
                if (obscured && !guideWasObscured) status.Text = warning;
                else if (!obscured && status.Text == warning) status.Text = "";
                guideWasObscured = obscured;
            }
            if(guideOverlay?.Session?.Tick(Environment.TickCount64)==true) guideOverlay.Invalidate();
        };
        displayTimer.Start();
        FormClosing += async (_, e) =>
        {
            if(fileBusy) {e.Cancel=true;status.Text="正在读写轴文件，请等待完成后关闭。";return;}
            if (runner != null) { e.Cancel = true; Guard(() => runner.Stop()); status.Text = "停止后可关闭窗口"; return; }
            if (clickTransition) { e.Cancel = true; return; }
            if (ClickEnabled)
            {
                e.Cancel = true;
                if (await StopClicksAsync()) BeginInvoke(Close);
                return;
            }
            if (recording) StopRecording();
            StopGuide();
            try
            {
                RememberClickDraft();
                if (clickLibraryDirty) SaveClickLibrary();
            }
            catch (Exception ex)
            {
                e.Cancel = true;
                status.Text = "连点方案保存失败：" + ex.Message;
                return;
            }
            SaveWorkspacePreferences();
            recorder.Dispose(); displayTimer.Dispose(); clickTimer.Dispose(); overlay.Close(); overlay.Dispose();

        };
    }
    private void HandleControlKey(int key)
    {
        Guard(() =>
        {
            if(guideWorkspaceSelected)
            {
                if(key==3) StopGuide();
                else if(key==4 && guideOverlay?.Options.ResetKey == (int)Keys.F9) ResetGuideProgress();
                return;
            }
            if(guideOverlay!=null) {if(key==3) StopGuide();return;}
            switch(key)
            {
                case 1: if(recording) StopRecording(); else StartRecording(); break;
                case 2:
                    if (runner != null) runner.Pause();
                    else if (recording)
                    {
                        recordingHintUntil = Environment.TickCount64 + 2000;
                        status.Text = "请先按 F6 结束录制。";
                    }
                    else if (!clickTransition) StartPlayback();
                    break;
                case 3:
                    if (clickTransition) cancelPendingPlayback = true;
                    if (recording) StopRecording();
                    runner?.Stop();
                    break;
                case 4: runner?.Restart(); break;
            }
            showMacroNotification = status.Text.Length > 0;
            UpdateRecordingOverlay();
        });
    }
    private void Guard(Action action) { try { action(); } catch (Exception ex) { status.Text = ex.Message; } }
    private void Idle() { if (runner != null || recording || fileBusy || guideStarting || guideOverlay!=null || clickTransition) throw new InvalidOperationException("请先结束当前操作。"); }
    private void ReadFields()
    {
        ReadAxisTiming();
        ReadNotes();
        ReadGuideAxisFields(requireCompleteAliases: false);
    }

    private void ReadAxisTiming()
    {
        document.Total = total.Text;
        document.End = end.Text;
        document.Version = 4;
        ReadEndControls();
    }
    private void ReadGuideAxisFields(bool requireCompleteAliases = true)
    {
        document.ManualGuideText=guideText.Text;
        document.StudentAliases=ReadStudentAliases(requireCompleteAliases);
        document.GuideDisplay=document.GuideDisplay with {ManualPageBreaks=guidePagingMode.SelectedIndex==1,AutoAdvance=guideDisplayMode.SelectedIndex==1};
    }
    private void Bind()
    {
        total.Text = document.Total; end.Text = document.End;

        document.MigrateSkills();
        BindRecordedEvents();

        BindEndControls(); BindNotes();
        LoadAliasInputs(document.StudentAliases ?? []);
        guideText.Text=document.ManualGuideText;
        guidePagingMode.SelectedIndex=document.GuideDisplay.ManualPageBreaks?1:0;
        bindingGuideMode=true;
        try {guideDisplayMode.SelectedIndex=document.GuideDisplay.AutoAdvance?1:0;}
        finally {bindingGuideMode=false;}
        guidePagingMode.Enabled=!document.GuideDisplay.AutoAdvance;
        BindGuideSettings();
        
    }

    private void BindRecordedEvents()
    {
        grid.CurrentCell = null;
        grid.RowCount = document.Events.Count;
        grid.Invalidate();
    }
    private async void Open()
    {
        try
        {
            Idle();
            using var dialog=new OpenFileDialog { Filter="动作轴 (*.json)|*.json" };
            if(dialog.ShowDialog()!=DialogResult.OK) return;
            await LoadAsync(dialog.FileName);
        }
        catch(Exception ex) {status.Text=ex.Message;}
    }
    private async void Save()
    {
        try {await SaveAsync();}
        catch(Exception ex) {status.Text=ex.Message;}
    }
    private static void CheckScreen()
    {
        if (Screen.PrimaryScreen?.Bounds != new Rectangle(0, 0, 1920, 1080)) throw new InvalidOperationException("请将主显示器设为 1920×1080，并让游戏全屏运行。");
    }
    private void StartRecording()
    {
        Idle(); CheckScreen(); ReadAxisTiming(); recordingTotal = AxisDocument.Parse(document.Total);
        if (recordingTotal <= 0) throw new ArgumentException("总时长应大于零。");
        if ((document.Events.Count > 0 || document.Skills.Count > 0) && DateTime.UtcNow > recordOverwriteUntil)
        {
            recordOverwriteUntil=DateTime.UtcNow.AddSeconds(5);
            status.Text="当前轴已有操作，5 秒内再次按 F6 确认覆盖录制，或先保存当前轴。";
            showMacroNotification = true;
            UpdateRecordingOverlay();
            return;
        }
        recordOverwriteUntil=DateTime.MinValue;
        recorder.SetMouseCapture(true);
        grid.CurrentCell=null; grid.RowCount=0; document.Events.Clear(); document.Skills.Clear(); document.BattleStartOffsetMs=0; recordingHeld.Clear(); recordingDown.Clear(); SetEditorsReadOnly(true); 
        recordingHintUntil = 0;
        recordingClock.Restart(); recording = true; status.Text="正在录制，F6 结束录制，F8 停止。";
    }
    private void CaptureEvent(AxisEvent e)
    {
        guideVision?.Input(e);
        if (!recording) return;
        if (e.Action == ActionKind.Move && !clickEngine.Aiming && !recordingDown.Values.Any(d => d.Action == ActionKind.MouseDown ||
            (d.Action == ActionKind.KeyDown && !d.Extended && d.Code is "44" or "45" or "46"))) return;
        long elapsed = recordingClock.ElapsedMilliseconds;
        
        string identity = AxisDocument.Identity(e);
        if (e.Action is ActionKind.KeyDown or ActionKind.MouseDown)
        { if (!recordingHeld.Add(identity)) return; recordingDown[identity] = e; }
        if (e.Action is ActionKind.KeyUp or ActionKind.MouseUp)
        { if (!recordingHeld.Remove(identity)) return; recordingDown.Remove(identity); }
        e.Remaining = AxisDocument.Format(recordingTotal - elapsed); document.Events.Add(e);
    }
    private void StopRecording()
    {
        StopClickWake();
        clickEngine.Stop(false);
        recording = false; recordingClock.Stop();
        recorder.SetMouseCapture(clickEngine.Enabled);
        document.End = AxisDocument.Format(recordingTotal - recordingClock.ElapsedMilliseconds);
        foreach (var down in recordingDown.Values)
            document.Events.Add(new() { Remaining = document.End, Action = down.Action == ActionKind.KeyDown ? ActionKind.KeyUp : ActionKind.MouseUp, Code = down.Code, Extended = down.Extended, X = Cursor.Position.X, Y = Cursor.Position.Y });
        recordingDown.Clear();
        recordingHeld.Clear();
        end.Text = document.End;
        BindRecordedEvents();
        SetEditorsReadOnly(false);
        status.Text = $"已录制 {document.Events.Count} 个事件";
    }
    private async void StartPlayback(Action<AxisEvent>? sender = null)
    {
        try
        {
            Idle(); CheckScreen(); ReadAxisTiming();
            var snapshot = document.Snapshot();
            int rounds = (int)count.Value;
            snapshot.Compile();
            if (rounds > 1 && snapshot.BattleStartOffsetMs <= 0)
                throw new ArgumentException("循环前请录下开头重开操作，并标记开战零点。旧轴可单次执行。");
            cancelPendingPlayback = false;
            if (!await StopClicksAsync() || cancelPendingPlayback) return;
            runner = new(snapshot, rounds, sender);
            runner.Status = message => { if (!IsDisposed) BeginInvoke(() => status.Text = message); };
            runner.Finished = () => { if (!IsDisposed) BeginInvoke(() => { runner = null; SetEditorsReadOnly(false); RefreshClickControls(); UpdateRecordingOverlay(); }); };
            SetEditorsReadOnly(true);
            RefreshClickControls();
            worker = new Thread(runner.Run) { IsBackground = true, Name = "Axis playback" };
            worker.Start();
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }
}










