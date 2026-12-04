namespace BAAxis;

internal static class GuideChecks
{
    public static void Run()
    {
        static void Check(bool condition) { if (!condition) throw new Exception("Guide display acceptance failed"); }
        for (int pages = 1; pages <= 4; pages++)
        {
            var split = GuideOverlay.Paginate("10c A\n\n5c 礼奈*2\n4c B\n机甲爱", pages);
            Check(split.Length == pages && string.Join("\n", split) == "10c A\n\n5c 礼奈*2\n4c B\n机甲爱");
        }
        Check(GuideOverlay.Paginate("A", 4).SequenceEqual(new[] { "A", "", "", "" }));
        Check(GuideOverlay.SplitManualPages("A\r\nB\r\n---分页---\r\nC\n---分页---\nD\nE").SequenceEqual(new[]{"A\nB","C","D\nE"}));
        Check(GuideOverlay.Paginate("A\n---分页---\nB",1)[0]=="A\nB");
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
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "guide-test-result.txt"), "PASS: 1-4 page partition, text/blank-line preservation, empty pages, page selection, locked click-through styles, unlock/resize/relock, appearance and geometry persistence, duplicate binding validation, old JSON defaults.");
    }
}
