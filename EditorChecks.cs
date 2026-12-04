namespace BAAxis;

internal sealed partial class MainForm
{
    internal static void CheckEditor()
    {
        using var form=new MainForm();
        string directory=Path.Combine(Path.GetTempPath(),"BAAxis-recording-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        void Check(bool ok) {if(!ok) throw new Exception("Recording editor acceptance failed");}
        void Pump(Task task) {while(!task.IsCompleted) {Application.DoEvents();Thread.Sleep(1);} task.GetAwaiter().GetResult();}
        IEnumerable<Control> Children(Control parent) => parent.Controls.Cast<Control>().SelectMany(c=>new[]{c}.Concat(Children(c)));
        try
        {
            form.Show();Application.DoEvents();
            Check(!Children(form).Any(c=>c.Text is "队伍学生" or "添加键鼠动作" or "添加鼠标点击" or "检查卡序与牌位"));
            Check(form.grid.ReadOnly && !form.grid.AllowUserToAddRows && !form.grid.AllowUserToDeleteRows);
            form.guideText.Text="A\r\nB";form.guideText.SelectionStart=3;
            form.InsertGuidePageBreak();
            Check(form.guidePagingMode.SelectedIndex==1 && GuideOverlay.SplitManualPages(form.guideText.Text).SequenceEqual(new[]{"A","B"}));
            form.guidePagingMode.SelectedIndex=0;
            form.guideText.Text="6c 礼奈*2\n4c A\n4c 礼奈";
            form.document.GuideDisplay=new GuideDisplayOptions {Pages=3,NextKey=0,PreviousKey=0,Page1Key=0,Page2Key=0,Page3Key=0,Page4Key=0,LockKey=0};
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
            form.BeginInvoke(()=>
            {
                var dialog=Application.OpenForms.Cast<Form>().Single(f=>f.Text=="轴文本显示设置");
                using var preview=new Bitmap(dialog.Width,dialog.Height);
                dialog.DrawToBitmap(preview,new Rectangle(Point.Empty,preview.Size));
                preview.Save(Path.Combine(AppContext.BaseDirectory,"guide-settings-ui.png"));
                Children(dialog).OfType<Button>().Single(b=>b.Text=="取消").PerformClick();
            });
            form.EditGuideSettings();
            form.StartRecording();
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
            Check(form.grid.RowCount==15 && form.document.Compile().Count==15);
            form.grid.CurrentCell=form.grid.Rows[0].Cells[0];
            Check(!form.grid.BeginEdit(false));
            form.positionNotes.Text="1 星野\r\n2 妃咲";
            form.cardNotes.Text="起手：A、B、C\r\n预选：C → A → B";
            form.scoreNotes.Text="40,045,201（最佳）";
            form.ReadFields();
            var snapshot=form.document.Snapshot();
            Check(snapshot.PositionNotes==form.positionNotes.Text && snapshot.CardNotes==form.cardNotes.Text && snapshot.ScoreNotes==form.scoreNotes.Text && snapshot.Compile().Count==15);
            form.filePath=Path.Combine(directory,"录制操作.json");Pump(form.SaveAsync());
            form.positionNotes.Clear();form.cardNotes.Clear();form.scoreNotes.Clear();
            Pump(form.LoadAsync(form.filePath));
            Check(form.document.GuideDisplay.Pages==3 && form.guideText.Text=="6c 礼奈*2\n4c A\n4c 礼奈");
            Check(form.grid.RowCount==15 && form.document.Events[2].X==700 && form.grid.ReadOnly);
            Check(form.positionNotes.Text==snapshot.PositionNotes && form.cardNotes.Text==snapshot.CardNotes && form.scoreNotes.Text==snapshot.ScoreNotes);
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
            for(int i=0;i<200;i++) {form.status.Text="已录制 "+i;form.status.Update();}
            Check(paints==0);
            form.positionNotes.Text=snapshot.PositionNotes;form.cardNotes.Text=snapshot.CardNotes;form.scoreNotes.Text=snapshot.ScoreNotes;
            var notesTabs=Children(form).OfType<TabControl>().Single();notesTabs.SelectedIndex=1;
            Application.DoEvents();
            using var screenshot=new Bitmap(form.Width,form.Height);form.DrawToBitmap(screenshot,new Rectangle(Point.Empty,screenshot.Size));
            screenshot.Save(Path.Combine(AppContext.BaseDirectory,"recording-ui.png"));
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory,"editor-test-result.txt"),"PASS: multiline Unicode position/card/score notes survive save/load and rerecording; snapshot notes retained without changing compiled events; notes locked while busy; new document clears notes; recording-only controls, readonly rows, 10,000 idle moves discarded, Z/X/C movement and clicks retained, battle origin, two end modes, status refresh without parent repaint.");
        }
        finally {form.Close();}
    }
}

