namespace BAAxis;

internal sealed partial class MainForm
{
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendEditorMessage(nint window, uint message, nint wParam, nint lParam);

    internal static void RunEditorChecks()
    {
        using var context = new ApplicationContext();
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure = null;
        void Run(object? sender, EventArgs args)
        {
            Application.Idle -= Run;
            try { CheckEditor(); }
            catch (Exception ex) { failure = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex); }
            finally { context.ExitThread(); }
        }
        Application.Idle += Run;
        Application.Run(context);
        failure?.Throw();
    }

    internal static void CheckEditor()
    {
        using var form=new MainForm();
        string directory=Path.Combine(Path.GetTempPath(),"BAAxis-recording-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        void Check(bool ok, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
        { if(!ok) throw new Exception($"Recording editor acceptance failed at line {line}"); }
        void Pump(Task task) {while(!task.IsCompleted) {Application.DoEvents();Thread.Sleep(1);} task.GetAwaiter().GetResult();}
        IEnumerable<Control> Children(Control parent) => parent.Controls.Cast<Control>().SelectMany(c=>new[]{c}.Concat(Children(c)));
        try
        {
            form.Show();Application.DoEvents();
            Check(!form.recorder.MouseCaptureEnabled);
            Check(!Children(form).Any(c=>c.Text is "队伍学生" or "添加键鼠动作" or "添加鼠标点击" or "检查卡序与牌位"));
            Check(form.grid.ReadOnly && !form.grid.AllowUserToAddRows && !form.grid.AllowUserToDeleteRows);
            Check(form.grid.Visible && !form.guideText.Visible && !form.overlay.Visible && !form.status.Visible);
            form.clickNavigation.PerformClick();
            Check(form.clickWorkspace.Visible && form.rulePane.Visible && form.clickRules.Items.Count == 3 &&
                form.clickSwitch.Enabled && !form.ClickEnabled && !form.grid.Visible && !form.guideText.Visible);
            form.macroNavigation.PerformClick();
            Check(form.grid.Visible && !form.clickWorkspace.Visible);
            form.guideNavigation.PerformClick();
            Check(!form.grid.Visible && form.guideText.Visible && form.aliasTable.Visible && form.guideApply.Visible && !form.overlay.Visible);
            var alias = form.aliasInputs.Single();
            Check(alias.From.Cursor == Cursors.IBeam && alias.To.Cursor == Cursors.IBeam);
            alias.From.Focus();
            int aliasLayouts = 0;
            form.aliasTable.Layout += (_, _) => aliasLayouts++;
            var typing = System.Diagnostics.Stopwatch.StartNew();
            foreach (char character in new string('名', 80))
                SendEditorMessage(alias.From.Handle, 0x0102, character, 1);
            alias.From.Update();
            typing.Stop();
            Check(alias.From.Text == new string('名', 80) && alias.From.SelectionLength == 0 && aliasLayouts == 0 && typing.ElapsedMilliseconds < 500);
            alias.From.Text = "主C";
            alias.To.Focus();
            alias.To.Text = "摩托";
            Check(form.aliasInputs.Count == 1);
            form.guideText.Focus();
            Application.DoEvents();
            Check(form.aliasInputs.Count == 2 && form.ReadStudentAliases().Single().To == "摩托");
            form.LoadAliasInputs([]);
            form.HandleControlKey(1);
            Check(!form.recording);
            form.guideText.Text="A\r\nB";form.guideText.SelectionStart=3;
            form.InsertGuidePageBreak();
            Check(form.guidePagingMode.SelectedIndex==1 && GuideOverlay.SplitManualPages(form.guideText.Text).SequenceEqual(new[]{"A","B"}));
            form.guidePagingMode.SelectedIndex=0;
            form.guideText.Text="6c 礼奈*2\n4c A\n4c 礼奈";
            form.document.GuideDisplay=new GuideDisplayOptions {Pages=3,Locked=false,NextKey=0,PreviousKey=0,Page1Key=0,Page2Key=0,Page3Key=0,Page4Key=0,LockKey=0};
            form.BindGuideSettings();
            form.StartGuide();
            Check(form.guideOverlay!.Visible && form.guideText.ReadOnly);
            var next=Message.Create(form.Handle,0x0312,0x5100,0);form.WndProc(ref next);
            Check(form.guideOverlay.CurrentPage==1);
            var direct=Message.Create(form.Handle,0x0312,0x5104,0);form.WndProc(ref direct);
            Check(form.guideOverlay.CurrentPage==2);
            var previous=Message.Create(form.Handle,0x0312,0x5101,0);form.WndProc(ref previous);
            Check(form.guideOverlay.CurrentPage==1);
            var toggle=Message.Create(form.Handle,0x0312,0x5106,0);form.WndProc(ref toggle);
            Check(form.guideOverlay.Options.Locked);
            form.HandleControlKey(3);Check(form.guideOverlay==null && !form.guideText.ReadOnly);
            Check(form.guideHotkeyIds.Count==0 && form.document.GuideDisplay.Locked);
            form.guideFontSize.Value = 14;
            form.guideApply.PerformClick();
            Check(form.document.GuideDisplay.FontSize == 14 && form.status.Visible && !form.overlay.Visible);
            form.status.Text = "";
            form.guideText.Text = "6c 礼奈*2\r\n4c A\r\n4c 礼奈";
            Application.DoEvents();
            using (var preview = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(preview, new Rectangle(Point.Empty, preview.Size));
                preview.Save(Path.Combine(AppContext.BaseDirectory, "guide-workspace-ui.png"));
            }
            form.guideText.Text = "6c 礼奈*2\n4c A\n4c 礼奈";
            form.guideDisplayMode.SelectedIndex = 1;
            Check(form.guideBindings[7].Visible && !form.guideBindings[0].Visible && !form.guideBindings[1].Visible);
            form.guideText.Text = "10c 摩托\r\n9c 礼露";
            form.guideText.SelectionStart = 5;
            Check(Children(form).OfType<Button>().Any(button => button.Visible && button.Text == "插入转场"));
            form.InsertGuidePageBreak();
            Check(form.guideText.Text == $"10c 摩托\r\n{GuideOverlay.TransitionSeparator}\r\n9c 礼露");
            form.document.GuideDisplay = form.document.GuideDisplay with { Locked = false };
            form.BindGuideSettings();
            Pump(Task.WhenAll(form.ShowGuideAsync(), form.ShowGuideAsync(), form.ShowGuideAsync()));
            var window = form.guideOverlay!;
            Check(window.Visible && window.Session!.Steps.Length == 2 && window.TransitionBeforeLine(2));
            window.Session!.Confirm(0);
            form.HandleControlKey(4);
            Check(window.Session.Row == 0);
            nint handle = window.Handle;
            form.guideFontSize.Value = 15;
            form.ApplyGuideSettings();
            Check(form.guideOverlay == window && window.Handle == handle && window.Options.FontSize == 15);
            window.ToggleLock();Check(window.Handle == handle && window.Options.Locked);
            window.ToggleLock();Check(window.Handle == handle && !window.Options.Locked);
            using (var preview = new Bitmap(window.Width, window.Height))
            {
                window.DrawToBitmap(preview, window.ClientRectangle);
                preview.Save(Path.Combine(AppContext.BaseDirectory, "guide-transition-preview.png"));
            }
            form.StopGuide();
            form.guideDisplayMode.SelectedIndex = 0;
            form.guideText.Text = "6c 礼奈*2\n4c A\n4c 礼奈";
            form.macroNavigation.PerformClick();
            Check(form.grid.Visible && !form.aliasTable.Visible && !form.guideApply.Visible && !form.status.Visible);
            form.Refresh();
            var cachedBackdrop = form.backdrop;
            var sizeAtRest = form.Size;
            form.resizing = true;
            for (int i = 1; i <= 12; i++)
            {
                form.Size = new Size(sizeAtRest.Width + i * 4, sizeAtRest.Height - i * 3);
                form.Update();
                Check(cachedBackdrop != null && ReferenceEquals(cachedBackdrop, form.backdrop));
            }
            form.resizing = false;
            form.Size = sizeAtRest;
            form.RefreshBackdrop();
            form.StartRecording();
            Check(form.recorder.MouseCaptureEnabled);
            Check(form.overlay.Visible);
            for(int i=0;i<10000;i++) form.CaptureEvent(new() {Action=ActionKind.Move,X=i%1920,Y=i%1080});
            Check(form.document.Events.Count==0);
            foreach(string scan in new[]{"44","45","46"})
            {
                form.CaptureEvent(new() {Action=ActionKind.KeyDown,Code=scan});
                form.CaptureEvent(new() {Action=ActionKind.Move,X=700,Y=500});
                form.CaptureEvent(new() {Action=ActionKind.MouseDown,Code="Left",X=700,Y=500});
                form.CaptureEvent(new() {Action=ActionKind.MouseUp,Code="Left",X=700,Y=500});
                form.CaptureEvent(new() {Action=ActionKind.KeyUp,Code=scan});
                form.CaptureEvent(new() {Action=ActionKind.Move,X=999,Y=999});
            }
            form.StopRecording();
            Check(!form.recorder.MouseCaptureEnabled);
            Check(!form.overlay.Visible);
            Check(form.grid.RowCount==15 && form.document.Compile().Count==15);
            form.grid.CurrentCell=form.grid.Rows[0].Cells[0];
            Check(!form.grid.BeginEdit(false));
            form.positionNotes.Text="1 星野\r\n2 妃咲";
            form.cardNotes.Text="起手：A、B、C\r\n预选：C → A → B";
            form.scoreNotes.Text="40,045,201（最佳）";
            form.LoadAliasInputs([new("我的主C", "制服尼禄")]);
            form.document.GuideDisplay=form.document.GuideDisplay with {TextOutline=false};
            form.ReadFields();
            var snapshot=form.document.Snapshot();
            Check(snapshot.PositionNotes==form.positionNotes.Text && snapshot.CardNotes==form.cardNotes.Text && snapshot.ScoreNotes==form.scoreNotes.Text && snapshot.Compile().Count==15);
            Check(snapshot.StudentAliases.Single()==new StudentAlias("我的主C","制服尼禄"));
            form.filePath=Path.Combine(directory,"录制操作.json");Pump(form.SaveAsync());
            form.positionNotes.Clear();form.cardNotes.Clear();form.scoreNotes.Clear();
            Pump(form.LoadAsync(form.filePath));
            Check(form.document.GuideDisplay.Pages==3 && form.guideText.Text=="6c 礼奈*2\n4c A\n4c 礼奈");
            Check(!form.document.GuideDisplay.TextOutline && form.ReadStudentAliases().Single().From=="我的主C");
            var savedGuideOptions=form.document.GuideDisplay;
            form.document.GuideDisplay=savedGuideOptions with {AutoAdvance=true};
            form.guideDisplayMode.SelectedIndex=1;
            form.guideText.Text="10c 我的主C";
            form.StartGuide();
            Check(form.guideOverlay!.Session!.Steps.Single().StudentId==10111 && form.guideOverlay.Session.Steps[0].Text=="10c 我的主C");
            form.StopGuide();
            form.document.GuideDisplay=savedGuideOptions;form.guideDisplayMode.SelectedIndex=0;
            form.guideText.Text="6c 礼奈*2\n4c A\n4c 礼奈";
            Check(form.grid.RowCount==15 && form.document.Events[2].X==700 && form.grid.ReadOnly);
            Check(form.positionNotes.Text==snapshot.PositionNotes && form.cardNotes.Text==snapshot.CardNotes && form.scoreNotes.Text==snapshot.ScoreNotes);
            form.SelectWorkspace(true);
            form.guideTabs.SelectedIndex = 1;
            Check(form.positionNotes.Visible && form.sharedNotes.Parent == form.guideNotesPage);
            form.scoreNotes.Text = "轴文本页更新";
            form.SelectWorkspace(false);
            form.recordingTabs.SelectedIndex = 1;
            Check(form.scoreNotes.Visible && form.scoreNotes.Text == "轴文本页更新" && form.sharedNotes.Parent == form.recordingNotesPage);
            form.scoreNotes.Text = snapshot.ScoreNotes;
            form.recordingTabs.SelectedIndex = 0;
            form.recordOverwriteUntil=DateTime.UtcNow.AddSeconds(5);form.StartRecording();form.StopRecording();
            Check(form.positionNotes.Text==snapshot.PositionNotes && form.cardNotes.Text==snapshot.CardNotes && form.scoreNotes.Text==snapshot.ScoreNotes);
            form.SetEditorsReadOnly(true);Check(form.positionNotes.ReadOnly && form.cardNotes.ReadOnly && form.scoreNotes.ReadOnly);
            form.SetEditorsReadOnly(false);Check(!form.positionNotes.ReadOnly && !form.cardNotes.ReadOnly && !form.scoreNotes.ReadOnly);
            form.document=new AxisDocument {End="02:57.000",Events=[
                new() {Action=ActionKind.KeyDown,Code="1",Remaining="02:59.000"},
                new() {Action=ActionKind.KeyUp,Code="1",Remaining="02:58.960"},
                new() {Action=ActionKind.KeyDown,Code="57",Remaining="02:58.000"},
                new() {Action=ActionKind.KeyUp,Code="57",Remaining="02:57.960"}]};
            form.Bind();form.grid.CurrentCell=form.grid.Rows[2].Cells[0];form.MarkBattleStart();
            Check(form.document.BattleStartOffsetMs==2000 && form.document.Events[2].IsBattleStart);
            form.endMode.SelectedIndex=1;form.endWait.Text="00:00.500";form.ReadFields();
            Check(form.document.CheckAt(form.document.Compile())==2540);
            form.ShiftBattleOrigin(0,null);
            Check(form.document.Events[2].Remaining=="02:58.000");
            form.document=new AxisDocument();form.Bind();
            Check(form.grid.RowCount==0 && form.grid.ReadOnly);
            Check(form.positionNotes.Text=="" && form.cardNotes.Text=="" && form.scoreNotes.Text=="");
            int paints=0;form.Paint+=(_,_)=>paints++;
            form.status.Text="状态刷新检查";Application.DoEvents();paints=0;
            for(int i=0;i<200;i++) {form.status.Text="已录制 "+i;form.status.Update();}
            Check(paints==0);
            form.positionNotes.Text=snapshot.PositionNotes;form.cardNotes.Text=snapshot.CardNotes;form.scoreNotes.Text=snapshot.ScoreNotes;
            form.recordingTabs.SelectedIndex=1;
            Application.DoEvents();
            using var screenshot=new Bitmap(form.Width,form.Height);form.DrawToBitmap(screenshot,new Rectangle(Point.Empty,screenshot.Size));
            screenshot.Save(Path.Combine(AppContext.BaseDirectory,"recording-ui.png"));
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"editor-test-result.txt"),"PASS: multiline Unicode position/card/score notes survive save/load and rerecording; snapshot notes retained without changing compiled events; notes locked while busy; new document clears notes; recording-only controls, readonly rows, 10,000 idle moves discarded, Z/X/C movement and clicks retained, battle origin, two end modes, status refresh without parent repaint.");
        }
        finally {form.Close();}
        CheckWorkspacePersistence(directory, Check);
    }

    private static void CheckWorkspacePersistence(string directory, Action<bool, int> check)
    {
        string preferences = Path.Combine(directory, "workspace.json");
        const Keys customReset = Keys.Control | Keys.Alt | Keys.F10;
        Rectangle bounds;
        using (var first = new MainForm(preferences))
        {
            first.Show(); Application.DoEvents();
            first.Bounds = new Rectangle(60, 80, 1180, 760);
            bounds = first.Bounds;
            first.recordingTabs.SelectedIndex = 1;
            first.guideNavigation.PerformClick();
            first.guideDisplayMode.SelectedIndex = 1;
            first.guideFontSize.Value = 13;
            first.guideBackground.Checked = false;
            first.guideOutline.Checked = false;
            first.guideOpacity.Value = 76;
            first.guideHandSize.SelectedIndex = 1;
            SetGuideBinding(first.guideBindings[7], (int)customReset);
            first.total.Text = "04:15.000";
            first.end.Text = "00:03.000";
            first.endMode.SelectedIndex = 1;
            first.endWait.Text = "00:01.500";
            first.count.Value = 8;
            first.LoadAliasInputs([new("主C", "摩托")]);
            first.guideText.Text = "10c 主C";
            first.ApplyGuideSettings();
            first.StartGuide();
            var session = first.guideOverlay!.Session!;
            session.Confirm(0);
            first.HandleControlKey(4);
            check(session.Complete && first.guideHotkeyIds.Contains(0x5107), 9);
            var reset = Message.Create(first.Handle, 0x0312, 0x5107, 0);
            first.WndProc(ref reset);
            check(session.Row == 0, 10);
            first.guideOverlay!.Bounds = new Rectangle(350, 170, 465, 420);
            first.guideOverlay.ToggleLock();
            first.positionNotes.Text = "不保存的随轴记录";
            first.guideTabs.SelectedIndex = 1;
            first.filePath = Path.Combine(directory, "axis.json");
            first.document.Events.Add(new AxisEvent { Action = ActionKind.KeyDown, Code = "1" });
            first.Close();
        }
        using var restored = new MainForm(preferences);
        restored.Show(); Application.DoEvents();
        check(restored.guideWorkspaceSelected && restored.positionNotes.Visible && !restored.grid.Visible && !restored.overlay.Visible, 1);
        check(restored.recordingTabs.SelectedIndex == 1 && restored.guideTabs.SelectedIndex == 1 && restored.Bounds == bounds, 2);
        check(restored.guideDisplayMode.SelectedIndex == 1 && restored.guideFontSize.Value == 13 && restored.guideOpacity.Value == 76, 3);
        check(!restored.guideBackground.Checked && !restored.guideOutline.Checked && restored.guideHandSize.SelectedIndex == 1, 4);
        check((int)restored.guideBindings[7].Tag! == (int)customReset && restored.ReadStudentAliases().Single().To == "摩托", 5);
        check(restored.total.Text == "04:15.000" && restored.end.Text == "00:03.000" && restored.endWait.Text == "00:01.500" && restored.endMode.SelectedIndex == 1 && restored.count.Value == 8, 6);
        check(restored.guideText.Text.Length == 0 && restored.positionNotes.Text.Length == 0 && restored.document.Events.Count == 0 && restored.filePath == null, 7);
        var guide = restored.document.GuideDisplay;
        check(guide.Locked && guide.X == 350 && guide.Y == 170 && guide.Width == 465 && guide.Height == 420 && restored.guideOverlay == null, 8);
        restored.Close();
    }
}

