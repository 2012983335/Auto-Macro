namespace BAAxis;

internal static class GuideChecks
{
    public static void Run()
    {
        // Keep a host handle alive as in the full app when repeatedly opening and closing overlays.
        using var host = new Form { ShowInTaskbar = false };
        _ = host.Handle;
        static void Check(bool condition,[System.Runtime.CompilerServices.CallerLineNumber]int line=0)
        { if (!condition) throw new Exception($"Guide display acceptance failed at line {line}"); }
        foreach (bool automatic in new[] { false, true })
        {
            var saved = new GuideDisplayOptions { AutoAdvance = automatic, X = 24, Y = 160, Width = 420, Height = 310, FontSize = 15, Locked = false };
            for (int i = 0; i < 3; i++)
            {
                using var preview = new GuideOverlay("10c 摩托 礼露\n7c 水圣娅", saved);
                preview.Show();
                preview.ToggleLock();
                preview.ToggleLock();
                Check(preview.SnapshotOptions() == saved);
                preview.Close();
            }
        }
        for (int pages = 1; pages <= 4; pages++)
        {
            var split = GuideOverlay.Paginate("10c A\n\n5c 礼奈*2\n4c B\n机甲爱", pages);
            Check(split.Length == pages && string.Join("\n", split) == "10c A\n\n5c 礼奈*2\n4c B\n机甲爱");
        }
        Check(GuideOverlay.Paginate("A", 4).SequenceEqual(new[] { "A", "", "", "" }));
        VisionChecks.CheckBuiltInFrames();
        bool conflict = false;
        try { StudentNames.ResolveAliases([new("主 C","摩托"), new("主ｃ","星野")]); }
        catch (ArgumentException ex) { conflict = ex.Message.Contains("第 2 行"); }
        Check(conflict);
        var annotatedLines = new AutoGuideSession("10c 摩托 礼露\n（等动画）\n7c 星野");
        Check(annotatedLines.DisplayLines.SequenceEqual(new[] { "10c 摩托 礼露 （等动画）", "7c 星野" }));
        try { _ = new AutoGuideSession("礼奈*2 星野\n\n---分页---\n礼奈*2"); Check(false); }
        catch (ArgumentException ex) { Check(ex.Message.Contains("第 4 行")); }
        var correction = new AutoGuideSession("礼奈*1 星野\n礼奈*2");
        Check(!correction.Adjust(false));
        correction.Confirm(50, 2);
        correction.Confirm(100, 2);
        Check(correction.Adjust(false) && correction.Row == 0 && correction.Part == 1);
        Check(correction.Accepts(GuideCastKind.HinaShot, 2) && !correction.Accepts(GuideCastKind.HinaShot, 1));
        Check(correction.Adjust(true) && correction.Row == 1 && correction.DisplayRow == 0);
        Check(correction.Adjust(true) && correction.Row == 2 && correction.DisplayRow == 1);
        Check(correction.Adjust(true) && correction.Adjust(true) && correction.Complete && !correction.Adjust(true));
        Check(correction.Adjust(false) && correction.Part == 1 && !correction.Tick(3000));
        correction.Reset();
        Check(!correction.CanUndo && correction.Part == 0 && correction.Row == 0);
        var correctionKeys = new GuideDisplayOptions { AutoAdvance = true, StepBackKey = (int)Keys.F10, StepForwardKey = (int)Keys.F11 };
        correctionKeys.Validate();
        try { (correctionKeys with { StepBackKey = (int)Keys.F9 }).Validate(); Check(false); }
        catch (ArgumentException) { }
        try { (correctionKeys with { StepForwardKey = (int)Keys.F10 }).Validate(); Check(false); }
        catch (ArgumentException) { }
        foreach(int invalid in new[] { -1, (int)Keys.LControlKey, (int)Keys.RMenu, 0x100000 | (int)Keys.A })
        {
            try { (correctionKeys with { StepForwardKey = invalid }).Validate(); Check(false); }
            catch (ArgumentException) { }
        }
        CheckCompactText(Check);
        using(var preview=new Bitmap(640,220))
        using(var graphics=Graphics.FromImage(preview))
        using(var font=new Font("Microsoft YaHei UI",22))
        {
            graphics.Clear(Color.White);
            GuideOverlay.DrawOutlinedText(graphics,"10c 日鞠（临战）\n9c C尼露（制服）",font,new Rectangle(16,16,600,190),Color.White);
            int black=0;
            for(int y=0;y<preview.Height;y++) for(int x=0;x<preview.Width;x++)
            {
                var pixel=preview.GetPixel(x,y);
                if(pixel.R<30 && pixel.G<30 && pixel.B<30) black++;
                Check(pixel.R==pixel.G && pixel.G==pixel.B);
            }
            Check(black>100);
            preview.Save(Path.Combine(AppContext.BaseDirectory,"guide-outline-preview.png"));
        }
        foreach(bool outlined in new[]{false,true})
        using(var preview=new Bitmap(640,160))
        using(var graphics=Graphics.FromImage(preview))
        using(var font=new Font("Microsoft YaHei UI",12))
        {
            graphics.Clear(Color.FromArgb(200,200,200));
            GuideOverlay.DrawOutlinedText(graphics,"摩托 礼露 Cjk尼禄（ns后）",font,new Rectangle(12,12,610,130),Color.White,outlined);
            int black=0,white=0;
            for(int y=0;y<preview.Height;y++) for(int x=0;x<preview.Width;x++)
            {
                int value=preview.GetPixel(x,y).R;
                if(value==0) black++;if(value==255) white++;
                Check(value is 0 or 200 or 255);
            }
            Check(white>100 && (outlined?black>0:black==0));
            preview.Save(Path.Combine(AppContext.BaseDirectory,outlined?"guide-small-outline.png":"guide-small-plain.png"));
        }
        Check(GuideOverlay.SplitManualPages("A\r\nB\r\n---分页---\r\nC\n---分页---\nD\nE").SequenceEqual(new[]{"A\nB","C","D\nE"}));
        Check(GuideOverlay.Paginate("A\n---分页---\nB",1)[0]=="A\nB");
        string transitionScript = $"10c 摩托\n{GuideOverlay.TransitionSeparator}\n9c 礼露\n{GuideOverlay.TransitionSeparator}\n7c 水圣娅";
        foreach (int size in new[] { 13, 18 })
        using (var transition = new GuideOverlay(transitionScript, new GuideDisplayOptions { AutoAdvance = true, FontSize = size }))
        {
            Check(transition.Session!.Steps.Length == 3);
            Check(transition.TransitionBeforeLine(2) && transition.TransitionBeforeLine(3));
            transition.Session.Confirm(0);
            transition.Session.Tick(500);
            Check(transition.GuideLine(1) == "9c 礼露" && transition.TransitionBeforeLine(1));
            transition.Session.Confirm(1000);
            transition.Session.Tick(1500);
            Check(transition.GuideLine(1) == "7c 水圣娅" && transition.TransitionBeforeLine(1));
        }
        foreach(string invalid in new[]{"---分页---\nA","A\n---分页---","A\n---分页---\n---分页---\nB","A\n---分页---\nB\n---分页---\nC\n---分页---\nD\n---分页---\nE"})
        {
            bool rejected=false;
            try {GuideOverlay.SplitManualPages(invalid);} catch(ArgumentException) {rejected=true;}
            Check(rejected);
        }
        using(var manual=new GuideOverlay("A\n---分页---\nB",new GuideDisplayOptions{ManualPageBreaks=true,Pages=4}))
            Check(manual.Pages.Length==2 && manual.Pages[1]=="B");
        var options = new GuideDisplayOptions { Pages = 4, Background = false, TextColor = Color.Yellow.ToArgb(), FontSize = 22, Locked = true };
        options.Validate();
        using var window = new GuideOverlay("A\nB\nC\nD", options);
        window.Show(); Application.DoEvents();
        Check(window.FormBorderStyle == FormBorderStyle.None && !window.TransparencyKey.IsEmpty);
        var getStyle = typeof(GuideOverlay).GetProperty("CreateParams", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        Check((((CreateParams)getStyle.GetValue(window)!).ExStyle & 0x20) != 0);
        window.GoToPage(2); Check(window.CurrentPage == 2 && window.Pages[2] == "C");
        window.ToggleLock(); Check(window.FormBorderStyle == FormBorderStyle.None && !window.Options.Locked);
        Check(window.HitTest(new Point(50,50))==2 && window.HitTest(new Point(1,1))==13 && window.HitTest(new Point(window.ClientSize.Width-1,window.ClientSize.Height-1))==17);
        Check((((CreateParams)getStyle.GetValue(window)!).ExStyle & 0x20) == 0);
        window.Bounds = new Rectangle(50, 150, 600, 700);
        var stored = window.SnapshotOptions(); Check(stored.Width == 600 && stored.Height == 700 && stored.X == 50);
        window.ToggleLock(); Check(window.Options.Locked);
        Check(window.HitTest(new Point(50,50))==-1);
        window.Close();
        bool duplicate = false;
        try { (options with { NextKey = (int)Keys.F11 }).Validate(); } catch (ArgumentException) { duplicate = true; }
        Check(duplicate);
        var original = new AxisDocument { ManualGuideText = "10c A\n5c B", GuideDisplay = stored with {ManualPageBreaks=true} };
        var loaded = System.Text.Json.JsonSerializer.Deserialize<AxisDocument>(System.Text.Json.JsonSerializer.Serialize(original))!;
        Check(loaded.ManualGuideText == original.ManualGuideText && loaded.GuideDisplay == original.GuideDisplay);
        Check(System.Text.Json.JsonSerializer.Deserialize<AxisDocument>("{\"Version\":4}")!.GuideDisplay.Pages == 1);
        Check(!System.Text.Json.JsonSerializer.Deserialize<AxisDocument>("{\"Version\":4}")!.GuideDisplay.AutoAdvance);
        Check(System.Text.Json.JsonSerializer.Deserialize<AxisDocument>("{\"Version\":4}")!.StudentAliases.Count==0);
        StudentAlias[] mappings=[new("我的主C","jk尼禄"),new("摩托","星野"),new("my pick","礼奈"),new("别名2","我的主C"),new("😺","莉音")];
        var custom=StudentNames.Parse("10c 我的主C（按原样显示 ns后） 9c C我的主C\n７Ｃ 摩托\n6c my pick*2 别名2\n4c 😺",mappings);
        Check(custom.Length==6 && custom[0].StudentId==10111 && custom[0].Text=="10c 我的主C（按原样显示 ns后）");
        Check(custom[1].Copied && custom[1].Text=="9c C我的主C" && custom[1].StudentId==10111);
        Check(custom[2].StudentId==10005 && custom[2].Text=="７Ｃ 摩托");
        Check(custom[3].Hina && custom[3].Text=="6c my pick*2" && custom[4].StudentId==10111 && custom[5].StudentId==20041);
        Check(StudentNames.Parse("10c 摩托")[0].StudentId==20054);
        foreach(var invalidMapping in new[]{new[]{new StudentAlias("循环A","循环B"),new StudentAlias("循环B","循环A")},new[]{new StudentAlias("主C","不存在的目标")}})
        {
            bool rejected=false;try{StudentNames.Parse("10c 星野",invalidMapping);}catch(ArgumentException){rejected=true;}Check(rejected);
        }
        foreach(var student in StudentNames.Students)
        {
            var parsed=StudentNames.Parse("10c "+student.Name);
            Check(parsed.Length==1 && parsed[0].StudentId==student.Id);
        }
        var combined=new AutoGuideSession("１０Ｃ 礼服日奈*２ 星野 ４c 礼奈\n6c 临战爱丽丝*2 爱丽丝（临战）");
        Check(combined.Steps.Length==5 && combined.Steps[0].StudentId==10086 && combined.Steps[1].StudentId==10005);
        Check(combined.Steps[3].Charge && !combined.Steps[4].Charge);
        Check(StudentNames.Parse("10c 水白子水伊吹").Select(step=>step.StudentId).SequenceEqual(new[]{20027,20060}));
        Check(StudentNames.Parse("6c 空崎日奈（礼服）")[0].Hina);
        var copied=StudentNames.Parse("10c 莉音 9c C星野（等动画结束）");
        Check(copied.Length==2 && copied[0].StudentId==20041 && copied[1].StudentId==10005 && copied[1].Copied);
        Check(copied[1].Text.Contains("C星野") && copied[1].Text.Contains("等动画结束"));
        var annotated=StudentNames.Parse("6c 礼奈*2（星野 机甲爱*99 复制（仅提示））4c C礼奈");
        Check(annotated.Length==2 && annotated[0].Count==2 && annotated[1].Hina && annotated[1].Copied);
        Check(StudentNames.Parse("9c c水白子(备注) 水伊吹（）").Length==2);
        Check(StudentNames.Parse("5c Cherino")[0].StudentId!=0);
        Check(new AutoGuideSession("10c 莉音（只是备注）").Accepts(GuideCastKind.Copy));
        const string reportedAxis="10c 摩托 礼露\n7c 水圣娅\n4.5c 莉音\n3.5c jk尼禄 水局\n4c Cjk尼禄 jk尼禄\n8c 礼露\n7c 摩托 莉音（4.5c）\n（ns后）jk尼禄 水局 圣娅 jk尼禄 莉音 jk尼禄";
        var reported=new AutoGuideSession(reportedAxis);
        Check(reported.Steps.Select(step=>step.StudentId).SequenceEqual(new[]{20054,10089,10123,20041,10111,10096,10111,10111,10089,20054,20041,10111,10096,10110,10111,20041,10111}));
        Check(reported.Steps[6].Copied && reported.Steps[11].Text.Contains("ns后"));
        Check(StudentNames.Parse("10c（等动画）摩托（备注）\n（补充说明）\n7c 礼露").Length==2);
        Check(StudentNames.Students.All(student=>!student.Aliases.Contains("水") && !student.Aliases.Contains("礼")));
        foreach(string invalid in new[]{"10c 不存在的名字","10c","5c 礼奈*","5c 礼奈*0","10c 星野（未闭合","9c C不存在"})
        {
            bool rejected=false;try{StudentNames.Parse(invalid);}catch(ArgumentException){rejected=true;}
            Check(rejected);
        }
        var sequence=new AutoGuideSession("5c 礼奈*2\n4c A\n4c 礼奈\n机甲爱*2\n机甲爱");
        sequence.Confirm(0); Check(sequence.Row==0 && sequence.Part==1);
        sequence.Confirm(100); sequence.Confirm(200); Check(sequence.Row==1 && sequence.DisplayRow==0);
        Check(!sequence.Tick(699)); Check(sequence.Tick(700) && sequence.DisplayRow==1);
        sequence.Confirm(800); sequence.Confirm(900); Check(sequence.Row==3);
        sequence.Confirm(1100); Check(sequence.Row==3 && sequence.Part==1);
        sequence.Confirm(1200); sequence.Confirm(1300); Check(sequence.Complete);
        sequence.Reset(); Check(sequence.Row==0 && sequence.Part==0 && sequence.DisplayRow==0);
        var fast=new AutoGuideSession("10c A\n5c B\n最速 C");
        using(var layout=new GuideOverlay("10c 摩托\n9c 礼露\n7c 水圣娅\n4.5c 莉音",new GuideDisplayOptions{AutoAdvance=true,X=350,Y=150}))
        {
            Check(layout.GuideLine(0)=="" && layout.GuideLine(1)=="10c 摩托" && layout.GuideLine(4).Contains("莉音"));
            layout.Session!.Confirm(0);
            Check(layout.GuideLine(0)=="");
            layout.Session.Tick(500);
            Check(layout.GuideLine(0)=="10c 摩托" && layout.GuideLine(1)=="9c 礼露");
            using(var preview=new Bitmap(layout.Width,layout.Height))
            {
                layout.DrawToBitmap(preview,layout.ClientRectangle);
                preview.Save(Path.Combine(AppContext.BaseDirectory,"guide-layout-preview.png"));
            }
            layout.Session.Reset();Check(layout.GuideLine(0)=="" && layout.GuideLine(1)=="10c 摩托");
            for(int i=0;i<4;i++) layout.Session.Confirm(i*1000);
            layout.Session.Tick(5000);
            Check(layout.GuideLine(0).Contains("莉音") && layout.GuideLine(1)=="本轴完成");
            layout.Session.Reset();Check(layout.GuideLine(0)=="");
        }
        fast.Confirm(0); fast.Confirm(100); Check(fast.Row==2 && fast.DisplayRow==0);
        Check(fast.Tick(500) && fast.DisplayRow==2);
        using(var resumed=new GuideOverlay("10c A\n5c B\n最速 C",new GuideDisplayOptions{AutoAdvance=true,X=350,Y=110,ResetKey=(int)Keys.F12},fast))
        {
            Check(ReferenceEquals(resumed.Session,fast) && resumed.Session.Row==2);
            Check(resumed.Options.ResetKey == (int)Keys.F12 && !resumed.Options.UsesHotkey(0));
            resumed.Session!.Reset();Check(resumed.Session.Row==0);
        }
        const string instant = "（ns后）jk尼禄 水局 圣娅 jk尼禄 莉音 jk尼禄";
        using (var grouped = new GuideOverlay($"10c 摩托 礼露\n{GuideOverlay.TransitionSeparator}\n{instant}\n9c 星野",
            new GuideDisplayOptions { AutoAdvance = true, FontSize = 12, TextOutline = false, Width = 160, Height = 100 }))
        {
            grouped.Size = new Size(1, 1);
            Check(grouped.Size == grouped.MinimumSize && grouped.Width > 160 && grouped.Height > 100);
            Check(grouped.GuideLine(1) == "10c 摩托 礼露" && grouped.GuideLine(2) == instant && grouped.TransitionBeforeLine(2));
            grouped.Session!.Confirm(0);
            Check(!grouped.Session.Tick(800) && grouped.GuideLine(1) == "10c 摩托 礼露");
            grouped.Session.Confirm(1000);
            Check(!grouped.Session.Tick(1499) && grouped.Session.Tick(1500));
            Check(grouped.GuideLine(0) == "10c 摩托 礼露" && grouped.GuideLine(1) == instant && grouped.TransitionBeforeLine(1));
            using var preview = new Bitmap(grouped.Width, grouped.Height);
            grouped.DrawToBitmap(preview, grouped.ClientRectangle);
            preview.Save(Path.Combine(AppContext.BaseDirectory, "guide-minimum-preview.png"));
        }
        var longGuide=StudentNames.Parse(string.Join("\n",Enumerable.Repeat("10c 星野 水白子 水伊吹（备注礼奈*99）",1000)));
        Check(longGuide.Length==3000 && longGuide.All(step=>step.Count==0));
        foreach(string invalid in new[]{"礼奈*4","礼奈*2\n礼奈*2","机甲爱*0"})
        {
            bool rejected=false;try{_ = new AutoGuideSession(invalid);}catch(ArgumentException){rejected=true;}
            Check(rejected);
        }
        using(var auto=new GuideOverlay("6c 礼奈*3\n机甲爱",new GuideDisplayOptions{AutoAdvance=true,X=350,Y=110}))
        {
            Check(auto.Session!=null);auto.ToggleLock();Check(!auto.Options.Locked);
            auto.ToggleLock();Check(auto.Options.Locked);
        }
        using(var defaultPosition=new GuideOverlay("10c 摩托 礼露",new GuideDisplayOptions{AutoAdvance=true,Locked=false}))
        {
            defaultPosition.Show();Application.DoEvents();
            Check(defaultPosition.RecognitionOccluded);
            defaultPosition.ToggleLock();
            Check(defaultPosition.Options.Locked && defaultPosition.HitTest(new Point(50,50))==-1);
            Check((((CreateParams)getStyle.GetValue(defaultPosition)!).ExStyle & 0x20)!=0);
            var originalSize = defaultPosition.Size;
            defaultPosition.AvoidRecognitionAreas();
            Check(!defaultPosition.RecognitionOccluded && defaultPosition.Options.Locked && defaultPosition.Size == originalSize);
            defaultPosition.ToggleLock();
            Check(!defaultPosition.Options.Locked && defaultPosition.HitTest(new Point(50,50))==2);
            defaultPosition.Bounds=new Rectangle(350,150,200,160);
            defaultPosition.ToggleLock();Check(defaultPosition.Options.Locked && !defaultPosition.RecognitionOccluded);
            defaultPosition.Close();
        }
        using(var resize=new GuideOverlay("10c 摩托 礼露\n7c 水圣娅\n4.5c 莉音",new GuideDisplayOptions{AutoAdvance=true,FontSize=12,TextOutline=false,X=350,Y=150,Locked=false}))
        {
            resize.Show();Application.DoEvents();
            using var before=new Bitmap(resize.Width,resize.Height);
            resize.DrawToBitmap(before,resize.ClientRectangle);
            var originalSize=resize.Size;
            for(int i=0;i<80;i++)
            {
                resize.Size=new Size(240+i%7*40,260+i%11*25);
                using var temporary=new Bitmap(resize.Width,resize.Height);
                resize.DrawToBitmap(temporary,resize.ClientRectangle);
            }
            resize.Size=originalSize;
            using var after=new Bitmap(resize.Width,resize.Height);
            resize.DrawToBitmap(after,resize.ClientRectangle);
            after.Save(Path.Combine(AppContext.BaseDirectory,"guide-resize-preview.png"));
            for(int y=0;y<before.Height;y++) for(int x=0;x<before.Width;x++)
                Check(before.GetPixel(x,y)==after.GetPixel(x,y));
            resize.Close();
        }
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "guide-test-result.txt"), "PASS: 1-4 page partition, text/blank-line preservation, empty pages, page selection, locked click-through styles, unlock/resize/relock, appearance and geometry persistence, duplicate binding validation, old JSON defaults.");
    }
    private static void CheckCompactText(Action<bool,int> check)
    {
        const string steps = "10c 摩托\n9c 礼露\n7c 水圣娅\n4.5c 莉音\n3c jk尼禄（ns后）";
        const int width = 275, height = 284;
        using var preview = new Bitmap(width * 4, height * 2);
        using var graphics = Graphics.FromImage(preview);
        foreach (bool outlined in new[] { false, true })
        for (int points = 12; points <= 15; points++)
        {
            using var overlay = new GuideOverlay(steps, new GuideDisplayOptions
            {
                AutoAdvance = true, FontSize = points, TextOutline = outlined, Width = width, Height = height,
                X = 350, Y = 150, Locked = false, Background = false
            });
            overlay.Show();
            Application.DoEvents();
            overlay.Session!.Confirm(0);
            overlay.Session.Tick(500);
            overlay.Size = new Size(width + 60, height + 40);
            overlay.Size = new Size(width, height);
            overlay.ToggleLock();
            Application.DoEvents();
            check(overlay.Options.Locked && overlay.HitTest(new Point(30, 30)) == -1, points);
            using var sample = new Bitmap(overlay.ClientSize.Width, overlay.ClientSize.Height);
            overlay.DrawToBitmap(sample, overlay.ClientRectangle);
            overlay.Close();
            int white = 0, black = 0;
            for (int y = 0; y < sample.Height; y++)
            for (int x = 0; x < sample.Width; x++)
            {
                var pixel = sample.GetPixel(x, y).ToArgb();
                if (pixel == Color.White.ToArgb()) white++;
                if (pixel == Color.Black.ToArgb()) black++;
                if (pixel == Color.FromArgb(1, 2, 3).ToArgb()) sample.SetPixel(x, y, Color.FromArgb(69, 81, 96));
                else if(pixel != Color.White.ToArgb() && pixel != Color.Black.ToArgb())
                    throw new Exception($"Unexpected compact rendering pixel at {x},{y}: {pixel:X8} ({points}pt, {outlined})");
            }
            check(white > 500 && (outlined ? black > 100 : black == 0), points);
            graphics.DrawImageUnscaled(sample, (points - 12) * width, outlined ? height : 0);
        }
        preview.Save(Path.Combine(AppContext.BaseDirectory, "guide-compact-preview.png"));
    }
}
