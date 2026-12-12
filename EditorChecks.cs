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
            Check(!form.axisDirty);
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
            var initialSize = form.Size;
            form.Size = form.MinimumSize;
            for (int i = 0; i < 8; i++) form.guideDisplayMode.SelectedIndex = (i + 1) % 2;
            Application.DoEvents();
            Check(form.guideApply.Height <= 48 && form.guideApply.Height >= 22 &&
                form.ClientRectangle.Contains(form.RectangleToClient(form.guideApply.RectangleToScreen(form.guideApply.ClientRectangle))));
            form.macroNavigation.PerformClick();
            Check(form.grid.Columns[0].Width >= 110 && form.grid.Columns[1].Width >= 92);
            form.Size = initialSize;
            form.guideNavigation.PerformClick();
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
            form.guideText.Text = "10c " + string.Join(" ", Enumerable.Repeat("星野", 80)) + "\r\n\r\n5c 不存在的名字";
            form.StartGuide();
            var originalWindow = form.guideOverlay;
            form.guideDisplayMode.SelectedIndex=1;
            Check(form.guideOverlay == originalWindow && form.guideDisplayMode.SelectedIndex==0 && form.status.Text.Contains("第 3 行"));
            form.StopGuide();
            Pump(form.CheckGuideTextAsync());
            Check(form.guideText.SelectedText=="5c 不存在的名字");
            form.guideText.Text="10c 旧名\r\n2c 星野";
            form.guideText.Select(4,2);
            form.InsertStudentName("摩托");
            Check(form.guideText.Text=="10c 摩托\r\n2c 星野");
            form.guideText.Select(6,0);
            form.InsertStudentName("礼露");
            Check(form.guideText.Text=="10c 摩托 礼露\r\n2c 星野");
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
            var generation = form.guideVision!.Generation;
            var undo = Message.Create(form.Handle, 0x0312, 0x5108, 0);
            form.WndProc(ref undo);
            Check(window.Session.Row == 0 && form.guideVision.Generation > generation);
            form.guideForward.PerformClick();
            Check(window.Session.Row == 1 && window.Session.DisplayRow == 1 && form.guideBack.Enabled);
            form.HandleControlKey(4);
            Check(window.Session.Row == 0 && !form.guideBack.Enabled);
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
            var stopButton = Children(form).OfType<Button>().Single(button => button.Text == "停止  F8");
            var stopPoint = stopButton.PointToScreen(new Point(12, 12));
            foreach (var action in new[] { ActionKind.MouseDown, ActionKind.Move, ActionKind.MouseUp, ActionKind.Wheel })
                form.recorder.Captured!(new() { Action = action, Code = "Left", X = stopPoint.X, Y = stopPoint.Y });
            Check(form.document.Events.Count == 0 && form.recordingDown.Count == 0);
            form.recorder.Captured!(new() { Action = ActionKind.MouseDown, Code = "Left", X = 0, Y = 0 });
            form.recorder.Captured!(new() { Action = ActionKind.MouseUp, Code = "Left", X = stopPoint.X, Y = stopPoint.Y });
            Check(form.document.Events.Count == 2 && form.recordingDown.Count == 0);
            form.document.Events.Clear();
            form.recorder.SkippedKeyboardInput=true;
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
            Check(form.status.Text.Contains("扫描码"));
            Check(!form.recorder.MouseCaptureEnabled);
            Check(!form.overlay.Visible);
            Check(form.grid.RowCount==15 && form.document.Compile().Count==15);
            form.grid.CurrentCell=form.grid.Rows[0].Cells[0];
            Check(!form.grid.BeginEdit(false));
            form.positionNotes.Text="1 星野\r\n2 妃咲";
            Check(form.axisDirty && form.Text.Contains('*'));
            form.cardNotes.Text="起手：A、B、C\r\n预选：C → A → B";
            form.scoreNotes.Text="40,045,201（最佳）";
            form.LoadAliasInputs([new("我的主C", "制服尼禄")]);
            form.guideOutline.Checked=false;
            form.ReadFields();
            var snapshot=form.document.Snapshot();
            Check(snapshot.PositionNotes==form.positionNotes.Text && snapshot.CardNotes==form.cardNotes.Text && snapshot.ScoreNotes==form.scoreNotes.Text && snapshot.Compile().Count==15);
            Check(snapshot.StudentAliases.Single()==new StudentAlias("我的主C","制服尼禄"));
            form.filePath=Path.Combine(directory,"录制操作.json");Pump(form.SaveAsync());
            Check(!form.axisDirty && form.Text.Contains("录制操作.json"));
            string savedText=File.ReadAllText(form.filePath);
            form.total.Text="无效";
            try { Pump(form.SaveAsync()); Check(false); } catch(ArgumentException) { }
            Check(form.axisDirty && File.ReadAllText(form.filePath)==savedText && !form.fileBusy);
            form.total.Text=snapshot.Total;
            var originalPath = form.filePath;
            var originalAxis = form.document;
            foreach (var badJson in new[] { "{}", """{"Plans":[],"Selected":0}""", """{"Total":"03:00.000","Count":3}""",
                """{"Events":[],"GuideDisplay":null}""", """{"Events":[],"StudentAliases":[null]}""", """{"Events":[null]}""",
                """{"ManualGuideText":null}""", """{"Events":[],"GuideDisplay":{"NextKey":-1}}""",
                """{"Events":[],"EndWaitMs":9223372036854775807}""" })
            {
                string badFile = Path.Combine(directory, "损坏.json");
                File.WriteAllText(badFile, badJson);
                try { Pump(form.LoadAsync(badFile)); Check(false); }
                catch (ArgumentException) { }
                Check(form.filePath==originalPath && form.document==originalAxis && !form.fileBusy && form.grid.RowCount==15);
            }
            string externalText = savedText + Environment.NewLine;
            File.WriteAllText(originalPath, externalText);
            try { Pump(form.SaveAsync()); Check(false); } catch(IOException) { }
            Check(form.axisDirty && File.ReadAllText(originalPath)==externalText && Directory.GetFiles(directory,"*.tmp").Length==0);
            File.Delete(originalPath);
            try { Pump(form.SaveAsync()); Check(false); } catch(IOException) { }
            Check(!File.Exists(originalPath) && !form.fileBusy);
            File.WriteAllText(originalPath, savedText);
            form.recordOverwriteUntil=DateTime.UtcNow.AddSeconds(5);
            form.positionNotes.Clear();form.cardNotes.Clear();form.scoreNotes.Clear();
            Pump(form.LoadAsync(form.filePath));
            Check(!form.axisDirty);
            Check(form.recordOverwriteUntil < DateTime.UtcNow);
            form.StartRecording();
            Check(!form.recording && form.status.Text.Contains("再次按 F6"));
            form.HandleControlKey(3);
            Check(form.recordOverwriteUntil < DateTime.UtcNow && !form.status.Text.Contains("再次按 F6"));
            Pump(form.SaveAsync());
            Check(!form.axisDirty);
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
            var originalEvents = form.document.Events;
            var originalEnd = form.end.Text;
            form.recordOverwriteUntil=DateTime.UtcNow.AddSeconds(5);form.StartRecording();form.StopRecording();
            Check(!form.recorder.SkippedKeyboardInput && !form.status.Text.Contains("扫描码"));
            Check(form.positionNotes.Text==snapshot.PositionNotes && form.cardNotes.Text==snapshot.CardNotes && form.scoreNotes.Text==snapshot.ScoreNotes);
            Check(form.restoreRecording.Enabled && originalEvents.Count == 15);
            form.guideText.Text = "仍需保留的改动";
            form.restoreRecording.PerformClick();
            Check(form.document.Events == originalEvents && form.grid.RowCount == 15 && form.end.Text == originalEnd);
            Check(form.guideText.Text == "仍需保留的改动" && !form.restoreRecording.Enabled);
            form.total.Text = "00:00.001";
            form.recordOverwriteUntil=DateTime.UtcNow.AddSeconds(5);
            form.StartRecording();Thread.Sleep(15);
            form.CaptureEvent(new() { Action=ActionKind.KeyDown, Code="16" });
            form.StopRecording();
            Check(form.endMode.SelectedIndex==1 && form.document.Compile().Count==2 && form.document.EndWaitMs==0);
            form.recordOverwriteUntil=DateTime.UtcNow.AddSeconds(5);
            form.StartRecording();
            form.CaptureEvent(new() { Action=ActionKind.MouseDown, Code="Left", X=-1 });
            form.CaptureEvent(new() { Action=ActionKind.MouseUp, Code="Left", X=200 });
            form.CaptureEvent(new() { Action=ActionKind.MouseDown, Code="Left", X=300,Y=100 });
            form.CaptureEvent(new() { Action=ActionKind.Move, X=500,Y=200 });
            form.CaptureEvent(new() { Action=ActionKind.Move, X=2000,Y=201 });
            form.CaptureEvent(new() { Action=ActionKind.MouseUp, Code="Left", X=2200,Y=203 });
            form.StopRecording();
            Check(form.document.Compile().Count==3 && form.document.Events[^1].X==500 && form.document.Events[^1].Y==200);
            Check(form.status.Text.Contains("主屏"));
            form.SetEditorsReadOnly(true);Check(form.positionNotes.ReadOnly && form.cardNotes.ReadOnly && form.scoreNotes.ReadOnly);
            form.SetEditorsReadOnly(false);Check(!form.positionNotes.ReadOnly && !form.cardNotes.ReadOnly && !form.scoreNotes.ReadOnly);
            form.document=new AxisDocument {End="02:57.000",Events=[
                new() {Action=ActionKind.KeyDown,Code="1",Remaining="02:59.000"},
                new() {Action=ActionKind.KeyUp,Code="1",Remaining="02:58.960"},
                new() {Action=ActionKind.KeyDown,Code="57",Remaining="02:58.000"},
                new() {Action=ActionKind.KeyUp,Code="57",Remaining="02:57.960"}]};
            form.Bind();form.grid.CurrentCell=form.grid.Rows[2].Cells[0];
            form.end.Text="无效";
            try { form.MarkBattleStart(); Check(false); } catch(ArgumentException) { }
            Check(form.document.Events[0].Remaining=="02:59.000" && !form.document.Events[2].IsBattleStart);
            form.end.Text="02:57.000";form.MarkBattleStart();
            Check(form.document.BattleStartOffsetMs==2000 && form.document.Events[2].IsBattleStart);
            Check(form.axisDirty);
            form.document.Events.Insert(0,new() { Action=ActionKind.Move, Remaining="03:02.000" });
            form.BindRecordedEvents();
            form.grid.CurrentCell = form.grid.Rows[4].Cells[1];
            form.hideMoves.Checked=true;
            Check(form.grid.RowCount==4 && form.EventAt(2)==form.document.Events[3]);
            Check(form.grid.CurrentCell?.RowIndex==3 && form.grid.CurrentCell.ColumnIndex==1);
            var jump = Children(form).OfType<TextBox>().SingleOrDefault(input => input.AccessibleName == "定位剩余时间");
            Check(jump is { Visible: true });
            var locate = Children(form).OfType<Button>().Single(b => b.Text == "按时间定位");
            jump!.Text="03:02"; locate.PerformClick();
            Check(form.grid.CurrentCell?.RowIndex==0 && form.hideMoves.Checked && form.status.Text.Contains("03:01.000"));
            jump.Text="03:00.978"; locate.PerformClick();
            Check(form.grid.CurrentCell?.RowIndex==1 && form.status.Text.Contains("03:00.960"));
            jump.Text="错误"; locate.PerformClick();
            Check(form.grid.CurrentCell?.RowIndex==1 && form.status.Text.Contains("时间格式"));
            var message = new Message();
            Check(form.ProcessCmdKey(ref message, Keys.Control | Keys.G) && jump.Focused && jump.SelectedText == jump.Text);
            form.LocateBattleStart();
            Check(form.grid.CurrentCell?.RowIndex==2);
            form.CheckPlayback();
            Check(form.status.Text.Contains("检查通过") && form.runner==null && form.document.Events.Count==5);
            form.hideMoves.Checked=false;
            Check(form.grid.RowCount==5 && form.grid.CurrentCell?.RowIndex==3);
            form.grid.CurrentCell=form.grid.Rows[0].Cells[0];
            form.hideMoves.Checked=true;
            Check(form.grid.CurrentCell?.RowIndex==0 && form.EventAt(0)==form.document.Events[1]);
            form.hideMoves.Checked=false;
            form.document.Events.RemoveAt(0);
            form.endMode.SelectedIndex=1;form.endWait.Text="00:00.500";form.ReadFields();
            Check(form.document.CheckAt(form.document.Compile())==2540);
            form.ShiftBattleOrigin(0,null);
            Check(form.document.Events[2].Remaining=="02:58.000");
            form.document.Events.InsertRange(0, [
                new() { Action=ActionKind.Move, Remaining="-00:00.032" },
                new() { Action=ActionKind.Move, Remaining="-00:00.032" }]);
            form.BindRecordedEvents();
            jump.Text="-00:00.032"; locate.PerformClick();
            Check(form.grid.CurrentCell?.RowIndex==0);
            form.document.Events.Reverse();
            form.BindRecordedEvents();
            jump.Text="-00:00.030"; locate.PerformClick();
            Check(form.grid.CurrentCell?.RowIndex==4);
            form.document=new AxisDocument();form.Bind();
            Check(jump.TextLength == 0);
            Check(form.grid.RowCount==0 && form.grid.ReadOnly);
            Check(form.positionNotes.Text=="" && form.cardNotes.Text=="" && form.scoreNotes.Text=="");
            string legacy = Path.Combine(directory, "旧轴.json");
            foreach (var json in new[] { """{"Version":1,"Events":[]}""", """{"Version":2,"Skills":[]}""", """{"ManualGuideText":"10c A"}""" })
            {
                File.WriteAllText(legacy, json);
                Pump(form.LoadAsync(legacy));
                Check(form.document.Version == 4 && form.filePath == legacy && !form.axisDirty);
            }
            form.StartGuide();
            form.StopGuide();
            Check(!form.axisDirty);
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
        finally {form.CloseAfterCheck();}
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
            first.gameOnly.Checked = true;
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
            first.CloseAfterCheck();
        }
        using var restored = new MainForm(preferences);
        restored.Show(); Application.DoEvents();
        check(restored.guideWorkspaceSelected && restored.positionNotes.Visible && !restored.grid.Visible && !restored.overlay.Visible, 1);
        check(restored.recordingTabs.SelectedIndex == 1 && restored.guideTabs.SelectedIndex == 1 && restored.Bounds == bounds, 2);
        check(restored.guideDisplayMode.SelectedIndex == 1 && restored.guideFontSize.Value == 13 && restored.guideOpacity.Value == 76, 3);
        check(!restored.guideBackground.Checked && !restored.guideOutline.Checked && restored.guideHandSize.SelectedIndex == 1, 4);
        check((int)restored.guideBindings[7].Tag! == (int)customReset && restored.ReadStudentAliases().Single().To == "摩托", 5);
        check(restored.total.Text == "04:15.000" && restored.end.Text == "00:03.000" && restored.endWait.Text == "00:01.500" && restored.endMode.SelectedIndex == 1 && restored.count.Value == 8 && restored.gameOnly.Checked, 6);
        check(restored.guideText.Text.Length == 0 && restored.positionNotes.Text.Length == 0 && restored.document.Events.Count == 0 && restored.filePath == null, 7);
        var guide = restored.document.GuideDisplay;
        check(guide.Locked && guide.X == 350 && guide.Y == 170 && guide.Width == 465 && guide.Height == 420 && restored.guideOverlay == null, 8);
        restored.Close();
        check(Directory.GetFiles(directory, "workspace.json.*.bak").Length == 0, 11);
        foreach (var damaged in new[] { "{broken", """{"Total":null,"Aliases":[null],"Guide":{"HandSize":4}}""" })
        {
            File.WriteAllText(preferences, damaged);
            using var recovery = new MainForm(preferences);
            _ = recovery.Handle;
            check(recovery.total.Text == "03:00.000" && recovery.guideHandSize.SelectedIndex == 0, 12);
            recovery.Close();
            check(Directory.GetFiles(directory, "workspace.json.*.bak").Any(path => File.ReadAllText(path) == damaged), 13);
        }
    }

    private void CloseAfterCheck()
    {
        if(recording) StopRecording();
        StopGuide();
        axisDirty = false;
        Close();
    }
}

