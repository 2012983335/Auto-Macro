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
        if(args.Contains("--vision-self-test")) {VisionChecks.Run(args.Skip(1).FirstOrDefault());return;}
        if (args.Contains("--guide-self-test")) { GuideChecks.Run(); return; }
        if (args.Contains("--self-test")) { SelfTest.Run(args.Skip(1).ToArray()); return; }
        if (args.Contains("--ui-self-test")) { MainForm.RunEditorChecks(); return; }
        if (args.Contains("--large-axis-test")) { MainForm.CheckLargeAxis(); return; }
        Application.Run(new MainForm(WorkspacePreferences.DefaultPath));
    }
}

internal sealed partial class MainForm : Form
{
    private AxisDocument document = new() { GuideDisplay = new() { Locked = false, Y = 150 } };
    private readonly TextBox total = new() { Text = "03:00.000", Width = 95 };
    private readonly TextBox end = new() { Text = "00:00.000", Width = 95 };
    private readonly NumericUpDown count = new() { Minimum = 1, Maximum = 100000, Value = 1, Width = 75 };
    private readonly DataGridView grid = new AxisGrid { Dock = DockStyle.Fill, AutoGenerateColumns = false, AllowUserToAddRows = true, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None };
    private readonly Label status = new BufferedLabel { Visible = false };
    private readonly Recorder recorder;
    private readonly Stopwatch recordingClock = new();
    private readonly Dictionary<string, AxisEvent> recordingDown = [];
    private readonly System.Windows.Forms.Timer displayTimer = new() { Interval = 100 };
    private Runner? runner;
    private Runner? pendingPlaybackRelease;
    private Thread? worker;
    private bool recording;
    private bool cancelPendingPlayback;
    private long recordingHintUntil;
    private long recordingTotal;
    private Point lastRecordedPoint;
    private bool leftPrimaryScreen;
    private int trackingButtons;
    private bool guideWasObscured;
    private DateTime recordOverwriteUntil;
    private string? filePath;
    private readonly StatusOverlay overlay = new();
    public MainForm(string? preferencesPath = null)
    {
        this.preferencesPath = preferencesPath;
        InitializeThemeLayout();
        grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "Remaining", HeaderText = "剩余时间", MinimumWidth = 115, FillWeight = 150 });
        grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "Action", HeaderText = "动作", MinimumWidth = 92, FillWeight = 125 });
        foreach (var name in new[] { "Code", "X", "Y", "Delta" }) grid.Columns.Add(new DataGridViewTextBoxColumn { Name=name, DataPropertyName = name, HeaderText = name switch { "X" or "Y" => "鼠标 "+name, "Delta" => "滚轮", _ => "键码" } });
        grid.Columns.Add(new DataGridViewCheckBoxColumn { DataPropertyName = "Extended", HeaderText = "扩展键" });
        grid.DataError += (_, e) => { e.ThrowException = false; status.Text = "单元格格式错误，请修正后继续。"; };
        grid.Columns.Add(new DataGridViewCheckBoxColumn { DataPropertyName="IsBattleStart",HeaderText="开战零点",ReadOnly=true,MinimumWidth=88,FillWeight=116 });
        InitializeVirtualGrid();
        recorder = new Recorder(captureMouse: false);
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
        TrackAxisEdits();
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
                bool shouldObserve = !guideVision.Finished && guideOverlay.Options.Locked && !obscured && !resizing && guideOverlay.Session?.Complete == false;
                if (shouldObserve != guideVision.Enabled)
                {
                    try
                    {
                        recorder.SetMouseCapture(shouldObserve || clickEngine.Enabled);
                        guideVision.Enabled = shouldObserve;
                        recorder.Captured = shouldObserve ? guideVision.Input : null;
                    }
                    catch (System.ComponentModel.Win32Exception ex) { status.Text = ex.Message; }
                }
                const string warning="已锁定穿透 · 识别暂停，请移开技能提示、手牌或暂停按钮区域";
                if (obscured && !guideWasObscured) status.Text = warning;
                else if (!obscured && status.Text == warning) status.Text = "";
                guideWasObscured = obscured;
                UpdateGuideProgress();
            }
            if(guideOverlay?.Session?.Tick(Environment.TickCount64)==true) guideOverlay.Invalidate();
        };
        displayTimer.Start();
        FormClosing += async (_, e) =>
        {
            if(fileBusy) {e.Cancel=true;status.Text="正在读写轴文件，请等待完成后关闭。";return;}
            if (runner != null) { e.Cancel = true; Guard(() => runner.Stop()); status.Text = "停止后可关闭窗口"; return; }
            if (pendingPlaybackRelease != null)
            {
                Guard(RetryPlaybackRelease);
                if (pendingPlaybackRelease != null && MessageBox.Show(this, "回放仍有键鼠未能松开，请手动松开。是否继续退出？",
                    "Auto-宏", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                { e.Cancel = true; return; }
            }
            if (clickTransition) { e.Cancel = true; return; }
            if (ClickEnabled)
            {
                e.Cancel = true;
                if (await StopClicksAsync()) BeginInvoke(Close);
                return;
            }
            if (recording) StopRecording();
            StopGuide();
            var answer = AskSaveChanges();
            if (answer != DialogResult.No)
            {
                e.Cancel = true;
                if (answer == DialogResult.Yes)
                {
                    try { if (await SaveAsync()) BeginInvoke(Close); }
                    catch (Exception ex) { status.Text = ex.Message; }
                }
                return;
            }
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
        if (key == 3) { StopAll(); return; }
        if (!Enabled) return;
        Guard(() =>
        {
            if(guideWorkspaceSelected)
            {
                if(key==4 && guideOverlay?.Options.ResetKey == (int)Keys.F9) ResetGuideProgress();
                return;
            }
            if(guideOverlay!=null) return;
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
                case 4: runner?.Restart(); break;
            }
            showMacroNotification = status.Text.Length > 0;
            UpdateRecordingOverlay();
        });
    }
    private async void StopAll()
    {
        cancelPendingPlayback = true;
        if (recordOverwriteUntil >= DateTime.UtcNow) status.Text = "已取消覆盖录制";
        recordOverwriteUntil = DateTime.MinValue;
        Guard(() => runner?.Stop());
        Guard(RetryPlaybackRelease);
        if (guideStarting || guideOverlay != null) Guard(StopGuide);
        bool wasRecording = recording;
        if (recording) Guard(StopRecording);
        if (ClickEnabled && !clickTransition && await StopClicksAsync() && !wasRecording)
            status.Text = "已关闭连点与脚本";
        showMacroNotification = status.Text.Length > 0;
        UpdateRecordingOverlay();
    }
    private void RetryPlaybackRelease()
    {
        if (pendingPlaybackRelease == null) return;
        pendingPlaybackRelease.Stop();
        pendingPlaybackRelease = null;
        status.Text = "已松开上次回放未释放的键鼠";
    }
    private void CheckPlaybackRelease()
    {
        if (pendingPlaybackRelease != null) throw new InvalidOperationException("上次回放仍有键鼠未松开，请按 F8 重试。");
    }
    private void Guard(Action action) { try { action(); } catch (Exception ex) { status.Text = ex.Message; } }
    private void Idle() { if (runner != null || recording || fileBusy || guideStarting || guideOverlay!=null || clickTransition) throw new InvalidOperationException("请先结束当前操作。"); }
    private void ReadFields()
    {
        ReadAxisTiming();
        ReadNotes();
        ReadGuideAxisFields(requireCompleteAliases: false);
        document.GuideDisplay = ReadGuideSettings(document.GuideDisplay);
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
        jumpTime.Clear();
        previousRecording = null;
        restoreRecording.Enabled = false;
        recordOverwriteUntil = DateTime.MinValue;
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

    private async void Open()
    {
        try
        {
            Idle();
            using var dialog=new OpenFileDialog { Filter="动作轴 (*.json)|*.json" };
            if(dialog.ShowDialog(this)!=DialogResult.OK || !await CanReplaceAxisAsync()) return;
            await LoadAsync(dialog.FileName);
        }
        catch(Exception ex) {status.Text=ex.Message;}
    }
    private async void Save(bool saveAs = false)
    {
        try {await SaveAsync(saveAs);}
        catch(Exception ex) {status.Text=ex.Message;}
    }
    private static void CheckScreen()
    {
        if (Screen.PrimaryScreen?.Bounds != new Rectangle(0, 0, 1920, 1080)) throw new InvalidOperationException("请将主显示器设为 1920×1080，并让游戏全屏运行。");
    }
    private void StartRecording()
    {
        Idle(); CheckPlaybackRelease(); CheckScreen(); ReadAxisTiming(); recordingTotal = AxisDocument.Parse(document.Total);
        if (clickEngine.NeedsRelease && !clickEngine.Enabled) throw new InvalidOperationException("连点尚有按键未松开，请按 F8 重试。");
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
        MarkAxisChanged();
        if (document.Events.Count > 0)
            previousRecording = (document.Events, document.BattleStartOffsetMs, document.Total, document.End, document.EndMode, document.EndWaitMs);
        document.Events = []; document.Skills.Clear(); document.BattleStartOffsetMs=0; recordingDown.Clear();
        BindRecordedEvents();
        trackingButtons = 0;
        leftPrimaryScreen = false;
        recorder.SkippedKeyboardInput = false;
        recorder.Captured = e =>
        {
            // Do not replay clicks on our toolbar. A drag started outside must still get its release.
            if (e.Action is ActionKind.MouseDown or ActionKind.Wheel && Bounds.Contains(e.X, e.Y) &&
                Native.RootWindowAt(new Point(e.X, e.Y)) == Handle) return;
            CaptureEvent(e);
        };
        recordingHintUntil = 0;
        recordingClock.Restart(); recording = true; SetEditorsReadOnly(true); status.Text="正在录制，F6 结束录制，F8 停止。";
    }
    private void CaptureEvent(AxisEvent e)
    {
        guideVision?.Input(e);
        if (!recording) return;
        if (e.Action == ActionKind.Move && trackingButtons == 0 && !clickEngine.Aiming) return;
        if (e.Action is ActionKind.Move or ActionKind.MouseDown or ActionKind.MouseUp or ActionKind.Wheel)
        {
            if (OnPrimaryScreen(e.X, e.Y)) lastRecordedPoint = new Point(e.X, e.Y);
            else
            {
                leftPrimaryScreen = true;
                if (e.Action != ActionKind.MouseUp) return;
                (e.X, e.Y) = (lastRecordedPoint.X, lastRecordedPoint.Y);
            }
        }
        long elapsed = recordingClock.ElapsedMilliseconds;
        
        if (e.Action is ActionKind.KeyDown or ActionKind.MouseDown && !recordingDown.TryAdd(AxisDocument.Identity(e), e)) return;
        if (e.Action is ActionKind.KeyUp or ActionKind.MouseUp && !recordingDown.Remove(AxisDocument.Identity(e))) return;
        if (e.Action is ActionKind.MouseDown or ActionKind.MouseUp ||
            e.Action is ActionKind.KeyDown or ActionKind.KeyUp && !e.Extended && e.Code is "44" or "45" or "46")
            trackingButtons += e.Action is ActionKind.KeyDown or ActionKind.MouseDown ? 1 : -1;
        e.Remaining = AxisDocument.Format(recordingTotal - elapsed); document.Events.Add(e);
    }
    private static bool OnPrimaryScreen(int x, int y) => x is >= 0 and < 1920 && y is >= 0 and < 1080;
    private void StopRecording()
    {
        StopClickWake();
        string? releaseError = null;
        try { clickEngine.Stop(false); }
        catch (Exception ex) { releaseError = ex.Message; RefreshClickControls(); }
        recording = false; recordingClock.Stop();
        recorder.Captured = null;
        recorder.SetMouseCapture(clickEngine.Enabled);
        long remaining = recordingTotal - recordingClock.ElapsedMilliseconds;
        document.End = AxisDocument.Format(remaining);
        var cursor = Cursor.Position;
        if (!OnPrimaryScreen(cursor.X, cursor.Y)) cursor = lastRecordedPoint;
        foreach (var down in recordingDown.Values)
        {
            var point = down.Action == ActionKind.KeyDown ? Point.Empty : cursor;
            document.Events.Add(new() { Remaining = document.End, Action = down.Action == ActionKind.KeyDown ? ActionKind.KeyUp : ActionKind.MouseUp, Code = down.Code, Extended = down.Extended, X = point.X, Y = point.Y });
        }
        recordingDown.Clear();
        end.Text = document.End;
        bool overrun = remaining < 0 && document.EndMode == EndCheckMode.Remaining;
        if (overrun)
        {
            document.EndMode = EndCheckMode.AfterLastAction;
            document.EndWaitMs = document.Events.Count == 0 ? 0 : AxisDocument.Parse(document.Events[^1].Remaining) - remaining;
            BindEndControls();
        }
        BindRecordedEvents();
        SetEditorsReadOnly(false);
        status.Text = releaseError != null ? $"录制已结束，按键松开失败，请按 F8 重试或手动松开。{releaseError}" :
            $"已录制 {document.Events.Count} 个事件" + (overrun ? "，超出总时长，已改为按末次操作后等待收轴。" : "") +
            (recorder.SkippedKeyboardInput ? " 已略过文本输入或无效扫描码。" : "") +
            (leftPrimaryScreen ? " 已略过主屏外鼠标输入，拖动在最后一个有效坐标结束。" : "");
    }
    private async void StartPlayback(Action<AxisEvent>? sender = null)
    {
        try
        {
            Idle(); CheckPlaybackRelease(); CheckScreen(); ReadAxisTiming();
            var snapshot = document.Snapshot();
            int rounds = (int)count.Value;
            Func<bool>? targetActive = null;
            if (gameOnly.Checked)
            {
                nint target = Native.GetForegroundWindow();
                if (!Native.IsGameWindow(target)) throw new InvalidOperationException("已开启前台保护，请切到 BlueArchive 游戏窗口后按 F7。");
                targetActive = () => Native.GetForegroundWindow() == target;
            }
            var playback = new Runner(snapshot, rounds, sender, targetActive: targetActive);
            playback.Prepare();
            cancelPendingPlayback = false;
            if (!await StopClicksAsync() || cancelPendingPlayback) return;
            runner = playback;
            runner.Status = message => { if (!IsDisposed) BeginInvoke(() => status.Text = message); };
            runner.Finished = () =>
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke(() =>
                {
                    if (playback.NeedsRelease) pendingPlaybackRelease = playback;
                    runner = null;
                    SetEditorsReadOnly(false);
                    RefreshClickControls();
                    if (playback.SentCount > 0)
                        status.Text += $" · 已发送 {playback.SentCount:N0} 个事件，最大调度延迟 {playback.MaxDelay:F2} ms，超过一帧 {playback.LateCount:N0} 次";
                    UpdateRecordingOverlay();
                });
            };
            SetEditorsReadOnly(true);
            RefreshClickControls();
            worker = new Thread(runner.Run) { IsBackground = true, Name = "Axis playback" };
            worker.Start();
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }
}










