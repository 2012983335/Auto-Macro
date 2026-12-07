namespace BAAxis;

internal static class ClickChecks
{
    public static async Task RunAsync(string? compatibilityScript)
    {
        var results = new List<string>();
        string log = Path.Combine(AppContext.BaseDirectory, "click-test-results.txt");
        try
        {
            CheckEngine();
            results.Add("PASS simple preset timing, switching, focus, modifiers and release");
            MainForm.CheckGuideClickInteraction();
            results.Add("PASS guide shortcut conflict is blocked in both directions without disturbing mouse capture");
            MainForm.CheckClickLibraryRecovery();
            results.Add("PASS invalid click library leaves other panels available and unsaved script edits survive a plan switch");
            MainForm.CheckClickWorkflow();
            results.Add("PASS record, F6 release, F7 exclusion and replay dispatch");
            var preset = ClickPlan.GamePreset();
            string generated = ClickScript.Generate(preset.Rules!);
            string error = await AhkSession.ValidateAsync(new("generated", null, generated));
            Require(error.Length == 0, error);
            results.Add("PASS generated AHK v2 script validates");
            if (compatibilityScript != null)
            {
                error = await AhkSession.ValidateAsync(new("import", null, File.ReadAllText(compatibilityScript), Path.GetDirectoryName(compatibilityScript)));
                Require(error.Length == 0, error);
                results.Add("PASS existing BA compatibility script validates with bundled runtime");
            }
            error = await AhkSession.ValidateAsync(new("bad", null, "#Requires AutoHotkey v2.0\nNotAFunction("));
            Require(error.Contains("(2)") && error.Contains("NotAFunction", StringComparison.Ordinal), error);
            results.Add("PASS syntax failure includes native diagnostic");
            var faulty = AhkSession.Run(new("runtime error", null, "#Requires AutoHotkey v2.0\nthrow Error(\"AutoMacro runtime test\")"));
            for (int attempt = 0; !faulty.Exited && attempt < 40; attempt++) await Task.Delay(25);
            Require(faulty.Exited, "Runtime failure did not end the process");
            error = await faulty.CompleteAsync();
            Require(error.Contains("(2)") && error.Contains("AutoMacro runtime test"), error);
            results.Add("PASS runtime failure reports source line and original message");
            string witness = Path.Combine(Path.GetTempPath(), $"AutoMacro-exit-{Guid.NewGuid():N}.txt");
            try
            {
                string started = witness + ".started";
                var session = AhkSession.Run(new("shutdown", null, $"#Requires AutoHotkey v2.0\nPersistent\nOnExit (*) => FileAppend(\"ok\", \"{witness}\")\nFileAppend A_ScriptDir, \"{started}\""));
                for (int attempt = 0; !File.Exists(started) && attempt < 40; attempt++) await Task.Delay(25);
                string directory = File.ReadAllText(started);
                string script = Path.Combine(directory, "script.ahk");
                using (File.Open(script, FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    error = await session.StopAsync();
                    Require(error.Length == 0, "Cooperative shutdown failed: " + error);
                    Require(File.ReadAllText(witness) == "ok", "OnExit did not run");
                }
                File.Delete(started);
                File.Delete(script);
                Directory.Delete(directory);
                results.Add("PASS owned process exits gracefully and runs OnExit");
                results.Add("PASS locked temporary script does not turn a completed shutdown into a failure");
            }
            finally { File.Delete(witness); }
            var veto = AhkSession.Run(new("veto", null, """
                #Requires AutoHotkey v2.0
                Persistent
                OnExit (reason, *) => reason != "Exit"
                SetTimer ExitApp, -3500
                """));
            bool blocked = false;
            try { await veto.StopAsync(); }
            catch (InvalidOperationException) { blocked = true; }
            Require(blocked, "Script that refused exit did not block the stop barrier");
            await Task.Delay(1700);
            if (veto.Exited) await veto.CompleteAsync();
            results.Add("PASS refused exit blocks the stop barrier");
        }
        catch (Exception ex) { results.Add(ex.ToString()); throw; }
        finally { File.WriteAllLines(log, results); }
    }

    private static void CheckEngine()
    {
        double ms = 0;
        bool foreground = true;
        var emitted = new List<AxisEvent>();
        var engine = new ClickEngine(emitted.Add, () => ms, _ => foreground);
        void At(double at) { ms = at; engine.Tick(); }
        var rules = ClickPlan.GamePreset().Rules!;
        foreach (var rule in rules) rule.Validate();
        engine.Enable(rules);
        Require(engine.Trigger(Keys.X, true), "Trigger did not match X");
        At(0); At(33); Require(emitted.Count == 1, "Key was released too early");
        At(34); At(68); At(102); At(136);
        Require(emitted.Select(e => (e.Action, e.Code)).SequenceEqual(new[]
        {
            (ActionKind.KeyDown, "3"), (ActionKind.KeyUp, "3"), (ActionKind.MouseDown, "Left"),
            (ActionKind.MouseUp, "Left"), (ActionKind.KeyDown, "3")
        }), "Incorrect X sequence");
        engine.Trigger(Keys.C, true);
        At(140);
        Require(emitted[^2].Action == ActionKind.KeyUp && emitted[^1].Code == "4", "Switch started before releasing X");
        foreground = false;
        At(145);
        foreground = true;
        At(200);
        Require(!engine.Aiming && emitted[^1].Action == ActionKind.KeyUp, "Focus change failed to stop C");
        Require(engine.Trigger(Keys.C, true) && !engine.Aiming, "Held trigger restarted on refocus");
        engine.Trigger(Keys.C, false);
        engine.Trigger(Keys.X, false);
        foreground = false;
        Require(!engine.Trigger(Keys.X, true), "An out-of-scope key was consumed");
        foreground = true;
        Require(!engine.Trigger(Keys.X, true), "An out-of-scope held key triggered on keyboard repeat");
        At(204);
        Require(!engine.Aiming && !engine.Trigger(Keys.X, false), "An out-of-scope hold interfered with input recording");
        engine.Stop(false);
        var chord = rules[0] with { Trigger = (int)(Keys.Control | Keys.Z) };
        engine.Enable([chord]);
        engine.Trigger(Keys.LControlKey, true);
        engine.Trigger(Keys.Z, true);
        At(210);
        engine.Trigger(Keys.LControlKey, false);
        At(212);
        Require(!engine.Aiming && emitted[^1].Action == ActionKind.KeyUp, "Releasing the modifier left the key down");
        engine.Trigger(Keys.Z, false);
        engine.Stop(true);
        Require(!engine.Enabled && !engine.NeedsRelease, "Disable did not quiesce the engine");
    }

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
}

internal sealed partial class MainForm
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    internal static void CheckGuideClickInteraction()
    {
        using var form = new MainForm();
        _ = form.Handle;
        form.guideText.Text = "第一步";
        form.StartClicks();
        form.SelectWorkspace(true);
        foreach (var binding in form.guideBindings) SetGuideBinding(binding, 0);
        using var occupied = new Form();
        const int occupiedId = 0x6100;
        var busyKey = new[] { Keys.F10, Keys.F11, Keys.F12 }
            .First(key => RegisterHotKey(occupied.Handle, occupiedId, 0x4007, (uint)key));
        try
        {
            SetGuideBinding(form.guideBindings[6], (int)(busyKey | Keys.Control | Keys.Alt | Keys.Shift));
            form.ShowGuideAsync().GetAwaiter().GetResult();
            if (!form.status.Text.Contains("快捷键未绑定")) throw new InvalidOperationException("Occupied OS hotkey was not reported");
        }
        finally { UnregisterHotKey(occupied.Handle, occupiedId); }
        var displayed = form.guideOverlay ?? throw new InvalidOperationException("Guide did not open with click enabled: " + form.status.Text);
        SetGuideBinding(form.guideBindings[0], (int)Keys.X);
        try
        {
            form.ApplyGuideSettings();
            throw new InvalidOperationException("Guide accepted an active click trigger");
        }
        catch (ArgumentException) { }
        if (form.guideOverlay != displayed || !form.recorder.MouseCaptureEnabled)
            throw new InvalidOperationException("Conflicting guide settings affected the active guide or mouse hook");
        SetGuideBinding(form.guideBindings[0], (int)Keys.D2);
        try
        {
            form.ApplyGuideSettings();
            throw new InvalidOperationException("Guide accepted an active click output");
        }
        catch (ArgumentException) { }
        form.StopGuide();
        if (!form.recorder.MouseCaptureEnabled)
            throw new InvalidOperationException("Closing the guide disabled click mouse capture");
        form.StopClicksAsync().GetAwaiter().GetResult();
        form.StartClicks();
        form.StopClicksAsync().GetAwaiter().GetResult();
        form.ApplyGuideSettings();
        try
        {
            form.StartClicks();
            throw new InvalidOperationException("Click accepted a conflicting guide trigger");
        }
        catch (ArgumentException) { }
        form.Close();
    }

    internal static void CheckClickLibraryRecovery()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"AutoMacro-Library-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        string library = Path.Combine(directory, "click-plans.json");
        string settings = Path.Combine(directory, "workspace.json");
        try
        {
            File.WriteAllText(library, """{"Plans":[null],"Selected":0}""");
            using (var form = new MainForm(settings))
            {
                _ = form.Handle;
                if (form.CurrentClickPlan.Rules?.Count != 3) throw new InvalidOperationException("Application did not recover from a broken click library");
                form.AddClickPlan(new("脚本草稿", null, "#Requires AutoHotkey v2.0"));
                form.clickSource.AppendText("\r\n; 已编辑");
                form.clickPlans.SelectedIndex = 0;
                form.clickPlans.SelectedIndex = 1;
                if (!form.clickSource.Text.EndsWith("; 已编辑", StringComparison.Ordinal)) throw new InvalidOperationException("Switching plans discarded edited script");
                form.Close();
            }
            using var reopened = new MainForm(settings);
            if (reopened.ClickEnabled || !reopened.clickSource.Text.EndsWith("; 已编辑", StringComparison.Ordinal))
                throw new InvalidOperationException("Click library did not reopen with the saved selection and disabled runtime");
            reopened.Close();
        }
        finally
        {
            File.Delete(library);
            File.Delete(settings);
            Directory.Delete(directory);
        }
    }

    internal static void CheckLiveClicks()
    {
        using var target = new Form
        {
            Text = "Auto-宏连点测试窗口",
            TopMost = true,
            StartPosition = FormStartPosition.CenterScreen,
            ClientSize = new Size(400, 220),
            KeyPreview = true
        };
        var received = new List<string>();
        target.KeyDown += (_, e) => { if (e.KeyCode == Keys.D2) received.Add("2 down"); };
        target.KeyUp += (_, e) => { if (e.KeyCode == Keys.D2) received.Add("2 up"); };
        target.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) received.Add("L down"); };
        target.MouseUp += (_, e) => { if (e.Button == MouseButtons.Left) received.Add("L up"); };
        Exception? failure = null;
        target.Shown += async (_, _) =>
        {
            Point cursor = Cursor.Position;
            Point aim = target.PointToScreen(new Point(200, 110));
            try
            {
                SetForegroundWindow(target.Handle);
                await Task.Delay(150);
                nint window = target.Handle;
                if (GetForegroundWindow() != window ||
                    GetAncestor(WindowFromPoint((uint)aim.X | ((long)aim.Y << 32)), 2) != window)
                    throw new InvalidOperationException("测试窗口未获得前台，已取消输入测试。");
                var rule = ClickPlan.GamePreset().Rules![1];
                rule = rule with
                {
                    Mode = ClickTrigger.Once,
                    Period = 136,
                    Steps = rule.Steps.Select(step => step.Action == ClickAction.Mouse ? step with { X = aim.X, Y = aim.Y } : step).ToList()
                };
                var engine = new ClickEngine(e =>
                {
                    if (GetForegroundWindow() != window && e.Action is ActionKind.KeyDown or ActionKind.MouseDown)
                        throw new InvalidOperationException("测试窗口失去焦点。");
                    Native.Send(e, Native.ClickMarker);
                }, matchesWindow: _ => GetForegroundWindow() == window);
                engine.Enable([rule]);
                engine.Trigger(Keys.X, true);
                try
                {
                    for (int i = 0; engine.HasWork && i < 100; i++)
                    {
                        engine.Tick();
                        await Task.Delay(5);
                    }
                }
                finally { engine.Stop(true); }
                await Task.Delay(50);
                if (!received.SequenceEqual(new[] { "2 down", "2 up", "L down", "L up" }))
                    throw new InvalidOperationException("真实窗口收到：" + string.Join(", ", received));
            }
            catch (Exception ex) { failure = ex; }
            finally
            {
                if (Math.Abs(Cursor.Position.X - aim.X) <= 1 && Math.Abs(Cursor.Position.Y - aim.Y) <= 1) Cursor.Position = cursor;
                File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "click-live-results.txt"),
                    failure?.ToString() ?? "PASS Windows test window received slot 2 and left click, each down and up exactly once.");
                target.Close();
            }
        };
        Application.Run(target);
        if (failure != null) throw new InvalidOperationException("Live input test failed.", failure);
    }

    internal static void CheckClickWorkflow()
    {
        using var form = new MainForm();
        _ = form.Handle;
        double time = 0;
        form.clickEngine = new(e => form.CaptureEvent(e.Snapshot()), () => time, _ => true);
        form.clickEngine.Enable(ClickPlan.GamePreset().Rules!);
        form.LoadAliasInputs([new("尚未填完", "")]);
        form.guideText.Text = "未保存的轴文本";
        form.StartRecording();
        form.clickEngine.Trigger(Keys.X, true);
        foreach (int tick in new[] { 0, 34, 68 })
        {
            time = tick;
            form.clickEngine.Tick();
            Thread.Sleep(20);
        }
        form.HandleControlKey(2);
        if (!form.recording || !form.ClickEnabled || form.runner != null)
            throw new InvalidOperationException("F7 interrupted an active recording");
        form.StopRecording();
        var expected = new[] { ActionKind.KeyDown, ActionKind.KeyUp, ActionKind.MouseDown, ActionKind.MouseUp };
        if (!form.ClickEnabled || !form.document.Events.Select(e => e.Action).SequenceEqual(expected))
            throw new InvalidOperationException("F6 failed to seal the final button release");
        if (form.ReadStudentAliases(requireComplete: false).Single().From != "尚未填完" || form.guideText.Text != "未保存的轴文本")
            throw new InvalidOperationException("Finishing a recording overwrote a guide draft");
        form.clickEngine.Trigger(Keys.X, true);
        form.clickEngine.Tick();
        if (form.clickEngine.Aiming) throw new InvalidOperationException("Held trigger restarted after F6");
        var played = new List<AxisEvent>();
        form.StartPlayback(e => played.Add(e));
        if (form.ClickEnabled || form.runner == null) throw new InvalidOperationException("Playback started without a completed click shutdown");
        if (form.worker?.Join(2000) != true) throw new InvalidOperationException("Playback did not finish");
        Application.DoEvents();
        if (form.ClickEnabled || !played.Select(e => e.Action).SequenceEqual(expected) || played.Any(e => e.Code == "45"))
            throw new InvalidOperationException("Playback duplicated or lost an input");
        form.Close();
    }
}
