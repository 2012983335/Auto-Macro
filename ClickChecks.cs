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
            results.Add("PASS record, F6 release, F7 exclusion, replay dispatch, F8 retries failed click and playback releases exactly once");
            MainForm.CheckClickScheduling();
            results.Add("PASS one-shot click wake, quick cancellation, script error selection and portable plan preview");
            var preset = ClickPlan.GamePreset();
            string generated = ClickScript.Generate(preset.Rules!);
            string error = await AhkSession.ValidateAsync(new("generated", null, generated));
            Require(error.Length == 0, error);
            results.Add("PASS generated AHK v2 script validates");
            var simple = preset.Rules![0] with { Process="", Mode=ClickTrigger.Toggle, Steps=[new(ClickAction.Wait,"",1000)], Period=1000 };
            var testScript = ClickScript.Generate([simple, simple with { Trigger = (int)(Keys.Control | Keys.Z) },
                simple with { Trigger = (int)Keys.XButton1 }]);
            // Exercise the generated functions with wait-only actions; never send input.
            var dry = AhkSession.Run(new("trigger-test", null, testScript + "\n" + """
                actions := [["",1000,0,0,0]]
                Activate(1, "vk5A", [], 1, "", 1000, actions)
                if !active || step != 2
                    throw Error("Delayed activation")
                Activate(1, "vk5A", [], 1, "", 1000, actions)
                if !active
                    throw Error("Auto-repeat toggled off")
                TriggerUp("vk5A")
                Activate(1, "vk5A", [], 1, "", 1000, actions)
                if active
                    throw Error("Missed fast toggle")
                TriggerUp("vk5A")
                ExitApp
                """));
            for (int attempt = 0; !dry.Exited && attempt < 80; attempt++) await Task.Delay(25);
            if (!dry.Exited) { await dry.StopAsync(); throw new InvalidOperationException("Trigger test timed out"); }
            error = await dry.CompleteAsync();
            Require(error.Length == 0, error);
            results.Add("PASS generated AHK starts on first press and honors rapid toggle, duplicate key with modifiers, mouse side key and stop");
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

        emitted.Clear();
        engine.Enable([new((int)Keys.V, ClickTrigger.Once, "", 68,
            [new(ClickAction.Wait, "", 34), new(ClickAction.Key, "D1", 34)])]);
        engine.Trigger(Keys.V, true);
        At(300); At(400); At(401);
        Require(emitted.Count == 1 && emitted[0].Action == ActionKind.KeyDown,
            "A delayed tick shortened the key hold");
        At(434);
        Require(emitted.Count == 2 && emitted[1].Action == ActionKind.KeyUp,
            "The delayed key did not release after its full duration");

        emitted.Clear();
        engine.Enable(rules);
        engine.Trigger(Keys.Z, true);
        Require(engine.NextDelay == 0, "Trigger did not request immediate dispatch");
        At(500);
        Require(engine.NextDelay is >= 1 and <= 8, "The foreground check was scheduled too late");
        At(590); At(591);
        Require(emitted.Count == 2, "Late key-up consumed the wait before the click");
        At(624); At(657);
        Require(emitted.Count == 3 && emitted[^1].Action == ActionKind.MouseDown && !emitted[^1].Extended,
            "Mouse action was shortened or encoded as an extended arrow key");
        At(658);
        Require(emitted[^1].Action == ActionKind.MouseUp, "Mouse button was not released");
        engine.Trigger(Keys.LControlKey, true);
        engine.Stop(true);
        engine.Trigger(Keys.LControlKey, false);
        engine.Enable(rules);
        Require(engine.Trigger(Keys.C, true), "Disabled engine retained a released modifier");
        engine.Stop(true);
        Require(engine.NextDelay == Timeout.Infinite, "Disabled click engine should not poll");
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
        form.CloseAfterCheck();
    }

    internal static void CheckClickLibraryRecovery()
    {
        string directory = Path.Combine(Path.GetTempPath(), $"AutoMacro-Library-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        string library = Path.Combine(directory, "click-plans.json");
        string settings = Path.Combine(directory, "workspace.json");
        try
        {
            const string damaged = """{"Plans":[null,{"Name":"保留","Rules":[]},{"Name":"坏项","Rules":"bad"}],"Selected":0}""";
            File.WriteAllText(library, damaged);
            using (var form = new MainForm(settings))
            {
                _ = form.Handle;
                if (form.CurrentClickPlan.Rules?.Count != 3) throw new InvalidOperationException("Application did not recover from a broken click library");
                if (form.clickProfiles.Count != 2 || form.clickProfiles[1].Name != "保留" || File.ReadAllText(library) != damaged)
                    throw new InvalidOperationException("One damaged plan discarded valid siblings or rewrote the file during startup");
                if(form.clickPreview.Rows.Count!=4 || form.ClickEnabled)
                    throw new InvalidOperationException("Preset preview should show four steps without enabling input");
                form.clickRules.SelectedIndex=1;
                if(!form.clickPreview.Rows[0].Cells[1].Value!.ToString()!.Contains("D2") ||
                    form.clickPreview.Rows[2].Cells[0].Value!.ToString()!="68" || form.ClickEnabled)
                    throw new InvalidOperationException("Preview did not follow the selected rule");
                string exported = Path.Combine(directory, "preset.clickplan");
                form.ExportSimplePlan(exported);
                var imported = ReadSimplePlan(exported);
                if(imported.Rules?.Count!=3 || imported.Rules[1].Steps[2].Code!="Left" || imported.Script!=null)
                    throw new InvalidOperationException("Portable plan failed to round trip");
                foreach (var invalid in new[] { """{"Name":"a","Rules":[]}""", """{"Name":"a","Rules":[null]}""",
                    """{"Name":"a","Script":"NotASimplePlan"}""", """{"Name":"a","Rules":null}""" })
                {
                    File.WriteAllText(exported, invalid);
                    try { ReadSimplePlan(exported); throw new InvalidOperationException("Invalid portable plan accepted"); }
                    catch(InvalidDataException) { }
                }
                File.Delete(exported);
                form.AddClickPlan(new("脚本草稿", null, "#Requires AutoHotkey v2.0"));
                if (File.ReadAllText(Directory.GetFiles(directory, "click-plans.json.*.bak").Single()) != damaged)
                    throw new InvalidOperationException("No usable recovery copy of the damaged plan library");
                form.clickSource.AppendText("\r\n; 已编辑");
                form.SelectScriptError(@"C:\test\script.ahk (2): 错误");
                if(form.clickSource.SelectedText != "; 已编辑") throw new InvalidOperationException("Wrong diagnostic line");
                form.clickPlans.SelectedIndex = 0;
                form.clickPlans.SelectedIndex = 2;
                if (!form.clickSource.Text.EndsWith("; 已编辑", StringComparison.Ordinal)) throw new InvalidOperationException("Switching plans discarded edited script");
                const string external = """{"Plans":[{"Name":"其他窗口的方案","Rules":[]}],"Selected":0}""";
                File.WriteAllText(library, external);
                form.SaveClickScript();
                var copies = Directory.GetFiles(directory, "click-plans.json.*.bak").Select(File.ReadAllText).ToList();
                if (copies.Count != 2 || !copies.Contains(external) || !copies.Contains(damaged))
                    throw new InvalidOperationException("A changed plan library was overwritten without a recovery copy");
                form.SaveClickScript();
                if (Directory.GetFiles(directory, "click-plans.json.*.bak").Length != 2)
                    throw new InvalidOperationException("Saving twice without external changes left extra backups");
                string scriptPath = Path.Combine(directory, "导出.ahk");
                try
                {
                    string content = form.clickSource.Text + "\r\n; " + new string('轴', 40000);
                    ExportClickScript(scriptPath, content);
                    if (!File.ReadAllBytes(scriptPath).AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble) ||
                        File.ReadAllText(scriptPath) != content) throw new InvalidOperationException("Script export changed UTF-8 content");
                    try { ExportClickScript(scriptPath, "invalid\uD800"); throw new InvalidOperationException("Broken UTF-16 accepted"); }
                    catch (System.Text.EncoderFallbackException) { }
                    if (File.ReadAllText(scriptPath) != content || Directory.GetFiles(directory, "*.tmp").Length != 0)
                        throw new InvalidOperationException("A failed script export damaged the previous copy");
                }
                finally { File.Delete(scriptPath); }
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
            foreach (var backup in Directory.GetFiles(directory, "click-plans.json.*.bak")) File.Delete(backup);
            Directory.Delete(directory);
        }
    }

    internal static void CheckClickScheduling()
    {
        using var form = new MainForm();
        _ = form.Handle;
        var events = new List<ActionKind>();
        form.clickEngine = new(e => events.Add(e.Action));
        form.clickEngine.Enable([new((int)Keys.V, ClickTrigger.Hold, "", 5000, [new(ClickAction.Key, "D1", 5000)])]);
        void PumpUntil(int count)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while(events.Count < count && clock.ElapsedMilliseconds < 1000) { Application.DoEvents(); Thread.Sleep(1); }
        }
        form.recorder.PhysicalTrigger!(Keys.V, true);
        PumpUntil(1);
        if (form.clickEngine.NextDelay < 3000) throw new InvalidOperationException("Global hold keeps polling");
        form.recorder.PhysicalTrigger(Keys.V, false);
        PumpUntil(2);
        if (!events.SequenceEqual(new[] {ActionKind.KeyDown, ActionKind.KeyUp}) || form.clickWake != null || form.clickTimerResolution)
            throw new InvalidOperationException("Trigger release was delayed by a long hold or left a wake timer running");
        form.CloseAfterCheck();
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
                    Native.RootWindowAt(aim) != window)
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
        form.clickEngine = new(played.Add, () => time, _ => true);
        form.clickEngine.Enable(ClickPlan.GamePreset().Rules!);
        form.clickEngine.Trigger(Keys.Z, true);
        form.clickEngine.Tick();
        form.SelectWorkspace(true);
        form.HandleControlKey(3);
        if (form.ClickEnabled || played[^1].Action != ActionKind.KeyUp)
            throw new InvalidOperationException("F8 did not stop click output from the guide workspace");
        form.SelectWorkspace(false);
        form.recordOverwriteUntil = DateTime.UtcNow.AddSeconds(5);
        form.StartRecording();
        bool fail = true;
        form.clickEngine = new(e =>
        {
            if (e.Action == ActionKind.KeyUp && fail) throw new IOException("模拟松开失败");
            form.CaptureEvent(e.Snapshot());
        }, () => time, _ => true);
        form.clickEngine.Enable(ClickPlan.GamePreset().Rules!);
        form.clickEngine.Trigger(Keys.Z, true);
        form.clickEngine.Tick();
        form.HandleControlKey(1);
        if (form.recording || !form.clickEngine.NeedsRelease || form.document.Compile().Count != 2 || !form.status.Text.Contains("F8"))
            throw new InvalidOperationException("Release failure left recording active or the recording unbalanced");
        fail = false;
        form.HandleControlKey(3);
        if (form.ClickEnabled) throw new InvalidOperationException("F8 failed to retry a pending release");
        int releases = 0;
        fail = true;
        form.StartPlayback(e =>
        {
            if (e.Action != ActionKind.KeyUp) return;
            if (fail) throw new IOException("模拟回放松开失败");
            releases++;
        });
        if (form.worker?.Join(2000) != true) throw new InvalidOperationException("Playback cleanup timed out");
        Application.DoEvents();
        form.StartPlayback(_ => throw new InvalidOperationException("Should not start a new playback"));
        if (form.runner != null || !form.status.Text.Contains("F8")) throw new InvalidOperationException("Pending release did not block replay");
        fail = false;
        form.HandleControlKey(3);
        form.HandleControlKey(3);
        if (releases != 1) throw new InvalidOperationException("F8 did not retry the failed playback release exactly once");
        form.CloseAfterCheck();
    }
}
