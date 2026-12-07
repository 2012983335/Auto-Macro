using System.Text.Json;

namespace BAAxis;

internal sealed partial class MainForm
{
    private sealed record ClickLibrary(List<ClickPlan> Plans, int Selected);
    private readonly AcademyButton clickNavigation = new() { Text = "连点与脚本" };
    private readonly Panel clickWorkspace = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly ComboBox clickPlans = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 250 };
    private readonly ListBox clickRules = new() { Dock = DockStyle.Fill };
    private readonly TextBox clickSource = new() { Dock = DockStyle.Fill, Multiline = true, AcceptsTab = true, ScrollBars = ScrollBars.Both, WordWrap = false };
    private readonly Panel rulePane = new() { Dock = DockStyle.Fill };
    private readonly Panel scriptPane = new() { Dock = DockStyle.Fill };
    private readonly Button clickSwitch = new() { AutoSize = true };
    private readonly Label clickState = new() { AutoSize = true };
    private readonly System.Windows.Forms.Timer clickTimer = new() { Interval = 100 };
    private System.Threading.Timer? clickWake;
    private int clickTickQueued;
    private bool clickTimerResolution;
    private ClickEngine clickEngine = null!;
    private AhkSession? ahk;
    private bool clickTransition, bindingClicks, clickLibraryDirty;
    private List<ClickPlan> clickProfiles = [ClickPlan.GamePreset()];
    private int clickIndex;
    private string? ClickLibraryPath => preferencesPath == null ? null : Path.Combine(Path.GetDirectoryName(preferencesPath)!, "click-plans.json");
    private ClickPlan CurrentClickPlan => clickProfiles[clickIndex];
    private bool ClickEnabled => clickEngine.Enabled || clickEngine.NeedsRelease || ahk != null;

    private void InitializeClickModule()
    {
        clickEngine = new(e => { Native.Send(e, Native.ClickMarker); CaptureEvent(e.Snapshot()); });
        Disposed += (_, _) => StopClickWake();
        recorder.PhysicalTrigger = (key, down) =>
        {
            bool trigger = clickEngine.Trigger(key, down);
            if (clickEngine.HasWork && clickWake == null)
            {
                clickTimerResolution = Native.timeBeginPeriod(1) == 0;
                clickWake = new System.Threading.Timer(_ => QueueClickTick(), null, 0, 1);
            }
            return trigger;
        };
        clickTimer.Tick += async (_, _) =>
        {
            if (!clickTransition && ahk?.Exited == true) await StopClicksAsync();
        };
        if (ClickLibraryPath is { } path && File.Exists(path))
        {
            try
            {
                var library = JsonSerializer.Deserialize<ClickLibrary>(File.ReadAllText(path));
                if (library?.Plans is { Count: > 0 } plans)
                {
                    if (plans.Exists(plan => plan == null || string.IsNullOrWhiteSpace(plan.Name) ||
                        (plan.Rules == null) == (plan.Script == null) ||
                        plan.Rules?.Exists(rule => rule == null || rule.Process == null || rule.Steps == null ||
                            !Enum.IsDefined(rule.Mode) || rule.Steps.Exists(step => step == null || step.Code == null)) == true))
                        throw new InvalidDataException("方案库结构无效。");
                    clickProfiles = plans;
                    clickIndex = Math.Clamp(library.Selected, 0, clickProfiles.Count - 1);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            { status.Text = "连点方案读取失败：" + ex.Message; }
        }
        BindClickPlans();
    }

    private void QueueClickTick()
    {
        if (IsDisposed || !IsHandleCreated || Interlocked.Exchange(ref clickTickQueued, 1) != 0) return;
        try
        {
            BeginInvoke(async () =>
            {
                Interlocked.Exchange(ref clickTickQueued, 0);
                if (clickWake == null || clickTransition) return;
                try
                {
                    clickEngine.Tick();
                    if (!clickEngine.HasWork) StopClickWake();
                }
                catch (Exception ex)
                {
                    if (await StopClicksAsync()) status.Text = ex.Message;
                }
            });
        }
        catch (InvalidOperationException) { Interlocked.Exchange(ref clickTickQueued, 0); }
    }

    private void StopClickWake()
    {
        clickWake?.Dispose();
        clickWake = null;
        if (!clickTimerResolution) return;
        Native.timeEndPeriod(1);
        clickTimerResolution = false;
    }

    private Control BuildClickWorkspace()
    {
        var card = new SectionPanel { Dock = DockStyle.Fill, Padding = new Padding(14) };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(0, 0, 0, 6) };
        bar.Controls.Add(clickPlans);
        bar.Controls.Add(clickSwitch);
        bar.Controls.Add(clickState);
        clickPlans.SelectedIndexChanged += (_, _) => Guard(() =>
        {
            if (bindingClicks || clickPlans.SelectedIndex < 0) return;
            RememberClickDraft();
            clickIndex = clickPlans.SelectedIndex;
            BindClickPlans();
            SaveClickLibrary();
        });
        clickSwitch.Click += async (_, _) =>
        {
            if (ClickEnabled) await StopClicksAsync();
            else Guard(StartClicks);
        };
        Button(bar, "新建简单方案", () => AddClickPlan(new(NameClickPlan("新建连点方案"), [], null)));
        Button(bar, "新建脚本", () => AddClickPlan(new(NameClickPlan("新建脚本"), null, "#Requires AutoHotkey v2.0\r\n")));
        Button(bar, "导入 .ahk", () =>
        {
            EnsureClickEditable();
            using var file = new OpenFileDialog { Filter = "AutoHotkey v2 (*.ahk)|*.ahk" };
            if (file.ShowDialog(this) != DialogResult.OK) return;
            AddClickPlan(new(Path.GetFileNameWithoutExtension(file.FileName), null, File.ReadAllText(file.FileName), Path.GetDirectoryName(file.FileName)));
        });
        Button(bar, "重命名", () =>
        {
            EnsureClickEditable();
            RememberClickDraft();
            ReplaceClickPlan(CurrentClickPlan with { Name = NameClickPlan(CurrentClickPlan.Name) });
        });
        Button(bar, "删除方案", () =>
        {
            EnsureClickEditable();
            if (clickIndex == 0) throw new InvalidOperationException("内置预设可复制使用。");
            if (MessageBox.Show(this, "删除当前方案？", "连点与脚本", MessageBoxButtons.OKCancel) != DialogResult.OK) return;
            clickProfiles.RemoveAt(clickIndex);
            clickIndex--;
            BindClickPlans();
            SaveClickLibrary();
        });
        var ruleBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        Button(ruleBar, "添加规则", () => EditClickRule(adding: true));
        Button(ruleBar, "编辑规则", () => EditClickRule(adding: false));
        Button(ruleBar, "删除规则", () =>
        {
            EnsureClickEditable();
            if (clickRules.SelectedIndex < 0) return;
            var rules = CurrentClickPlan.Rules!.ToList();
            if (clickIndex == 0) throw new InvalidOperationException("请先复制内置预设。");
            rules.RemoveAt(clickRules.SelectedIndex);
            ReplaceClickPlan(CurrentClickPlan with { Rules = rules });
        });
        Button(ruleBar, "复制方案", () => AddClickPlan(CurrentClickPlan with { Name = NameClickPlan(CurrentClickPlan.Name + " 副本") }));
        Button(ruleBar, "生成 v2 脚本", () =>
        {
            EnsureClickEditable();
            var rules = ValidateRules();
            AddClickPlan(new(NameClickPlan(CurrentClickPlan.Name + " 脚本"), null, ClickScript.Generate(rules)));
        });
        rulePane.Controls.Add(clickRules);
        rulePane.Controls.Add(ruleBar);
        var scriptBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        Button(scriptBar, "保存脚本", () => { EnsureClickEditable(); SaveClickScript(); });
        Button(scriptBar, "导出 .ahk", () =>
        {
            using var file = new SaveFileDialog { Filter = "AutoHotkey v2 (*.ahk)|*.ahk", FileName = CurrentClickPlan.Name + ".ahk" };
            if (file.ShowDialog(this) == DialogResult.OK) File.WriteAllText(file.FileName, clickSource.Text, new System.Text.UTF8Encoding(true));
        });
        var check = new Button { Text = "检查语法", AutoSize = true };
        check.Click += async (_, _) =>
        {
            if (clickTransition) return;
            clickTransition = true;
            RefreshClickControls();
            try
            {
                string error = await AhkSession.ValidateAsync(CurrentClickPlan with { Script = clickSource.Text });
                if (error.Length > 0) MessageBox.Show(this, error, "AutoHotkey 语法错误");
                else status.Text = "AutoHotkey v2 语法检查通过";
            }
            catch (Exception ex) { status.Text = ex.Message; }
            finally { clickTransition = false; RefreshClickControls(); }
        };
        scriptBar.Controls.Add(check);
        scriptPane.Controls.Add(clickSource);
        scriptPane.Controls.Add(scriptBar);
        card.Controls.Add(rulePane);
        card.Controls.Add(scriptPane);
        card.Controls.Add(bar);
        clickWorkspace.Controls.Add(card);
        return clickWorkspace;
    }

    private void Button(FlowLayoutPanel bar, string text, Action run)
    {
        var button = new Button { Text = text, AutoSize = true };
        button.Click += (_, _) => Guard(() => { try { run(); } catch (OperationCanceledException) { } });
        bar.Controls.Add(button);
    }

    private void EnsureClickEditable()
    {
        if (ClickEnabled || clickTransition || runner != null) throw new InvalidOperationException("请先关闭连点或结束回放。");
    }

    private string NameClickPlan(string initial)
    {
        EnsureClickEditable();
        using var dialog = new Form { Text = "方案名称", ClientSize = new Size(360, 90), StartPosition = FormStartPosition.CenterParent };
        var name = new TextBox { Text = initial, Dock = DockStyle.Top };
        var ok = new Button { Text = "确定", Dock = DockStyle.Bottom, DialogResult = DialogResult.OK };
        dialog.Controls.Add(name);
        dialog.Controls.Add(ok);
        dialog.AcceptButton = ok;
        if (dialog.ShowDialog(this) != DialogResult.OK) throw new OperationCanceledException();
        if (string.IsNullOrWhiteSpace(name.Text)) throw new ArgumentException("请输入方案名称。");
        return name.Text.Trim();
    }

    private void AddClickPlan(ClickPlan plan)
    {
        EnsureClickEditable();
        RememberClickDraft();
        clickProfiles.Add(plan);
        clickIndex = clickProfiles.Count - 1;
        BindClickPlans();
        SaveClickLibrary();
    }

    private void ReplaceClickPlan(ClickPlan plan)
    {
        clickProfiles[clickIndex] = plan;
        BindClickPlans();
        SaveClickLibrary();
    }

    private void SaveClickLibrary()
    {
        clickLibraryDirty = true;
        if (ClickLibraryPath is not { } path) return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(new ClickLibrary(clickProfiles, clickIndex), AxisDocument.JsonOptions));
        File.Move(path + ".tmp", path, overwrite: true);
        clickLibraryDirty = false;
    }

    private void SaveClickScript()
    {
        RememberClickDraft();
        SaveClickLibrary();
    }

    private void RememberClickDraft()
    {
        if (CurrentClickPlan.Rules != null || CurrentClickPlan.Script == clickSource.Text) return;
        clickProfiles[clickIndex] = CurrentClickPlan with { Script = clickSource.Text };
        clickLibraryDirty = true;
    }

    private void BindClickPlans()
    {
        bindingClicks = true;
        try
        {
            clickPlans.Items.Clear();
            clickPlans.Items.AddRange(clickProfiles.Cast<object>().ToArray());
            clickPlans.SelectedIndex = clickIndex;
            var plan = CurrentClickPlan;
            rulePane.Visible = plan.Rules != null;
            scriptPane.Visible = plan.Rules == null;
            clickSource.Text = plan.Script ?? "";
            clickRules.Items.Clear();
            foreach (var rule in plan.Rules ?? [])
                clickRules.Items.Add($"{(Keys)rule.Trigger}    {ClickRuleEditor.ModeNames[(int)rule.Mode]}    {rule.Period:0.###} ms    {rule.Steps.Count} 步    {(rule.Process.Length > 0 ? rule.Process : "全局")}");
        }
        finally { bindingClicks = false; }
        RefreshClickControls();
    }

    private void RefreshClickControls()
    {
        clickSwitch.Enabled = !clickTransition && runner == null;
        clickSwitch.Text = ClickEnabled ? "关闭" : "开启";
        clickState.Text = clickTransition ? "处理中…" : ClickEnabled ? "已开启" : "已关闭";
        clickPlans.Enabled = !ClickEnabled && !clickTransition && runner == null;
        clickSource.ReadOnly = ClickEnabled || clickTransition || runner != null;
    }

    private List<ClickRule> ValidateRules()
    {
        var rules = CurrentClickPlan.Rules!;
        if (rules.Count == 0) throw new ArgumentException("请添加至少一条连点规则。");
        var seen = new HashSet<int>();
        foreach (var rule in rules)
        {
            rule.Validate();
            if (!seen.Add(rule.Trigger)) throw new ArgumentException("方案内有重复触发键。");
        }
        return rules;
    }

    private void CheckActiveClickBindings(GuideDisplayOptions guide)
    {
        if (clickEngine.Enabled && CurrentClickPlan.Rules is { } rules)
            CheckGuideClickBindings(guide, rules);
    }

    private static void CheckGuideClickBindings(GuideDisplayOptions guide, List<ClickRule> rules)
    {
        var bindings = guide.Hotkeys.Where((key, index) => key != 0 && guide.UsesHotkey(index)).ToHashSet();
        foreach (var rule in rules)
        {
            if (bindings.Contains(rule.Trigger))
                throw new ArgumentException($"连点触发键 {(Keys)rule.Trigger} 与浮窗快捷键冲突。");
            var modifiers = (Keys)rule.Trigger & Keys.Modifiers;
            foreach (var step in rule.Steps)
            {
                if (step.Action != ClickAction.Key || !Enum.TryParse<Keys>(step.Code, out var key)) continue;
                if (bindings.Contains((int)key) || bindings.Contains((int)(key | modifiers)))
                    throw new ArgumentException($"连点输出键 {key} 与浮窗快捷键冲突。");
            }
        }
    }

    private void EditClickRule(bool adding)
    {
        EnsureClickEditable();
        if (clickIndex == 0) throw new InvalidOperationException("请先复制内置预设。");
        var rules = CurrentClickPlan.Rules!.ToList();
        int index = clickRules.SelectedIndex;
        if (!adding && index < 0) return;
        using var editor = new ClickRuleEditor(adding ? null : rules[index]);
        if (editor.ShowDialog(this) != DialogResult.OK) return;
        if (adding) rules.Add(editor.Rule!); else rules[index] = editor.Rule!;
        ReplaceClickPlan(CurrentClickPlan with { Rules = rules });
        clickRules.SelectedIndex = adding ? rules.Count - 1 : index;
    }

    private void StartClicks()
    {
        EnsureClickEditable();
        if (CurrentClickPlan.Rules != null)
        {
            var rules = ValidateRules();
            CheckGuideClickBindings(guideOverlay?.Options ?? document.GuideDisplay, rules);
            recorder.SetMouseCapture(true);
            clickEngine.Enable(rules);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(clickSource.Text)) throw new ArgumentException("请输入脚本。");
            SaveClickScript();
            ahk = AhkSession.Run(CurrentClickPlan);
        }
        if (ahk != null) clickTimer.Start();
        RefreshClickControls();
    }

    private async Task<bool> StopClicksAsync()
    {
        if (clickTransition) return false;
        clickTransition = true;
        clickTimer.Stop();
        StopClickWake();
        RefreshClickControls();
        try
        {
            clickEngine.Stop(true);
            if (ahk is { } session)
            {
                string error = await session.StopAsync();
                ahk = null;
                if (error.Length > 0)
                {
                    status.Text = error;
                    if (clickWorkspace.Visible) MessageBox.Show(this, error, "AutoHotkey 脚本错误");
                    return false;
                }
            }
            return true;
        }
        catch (Exception ex) { status.Text = ex.Message; return false; }
        finally
        {
            if (ahk != null) clickTimer.Start();
            clickTransition = false;
            RefreshClickControls();
            Guard(() => recorder.SetMouseCapture(recording || clickEngine.Enabled || guideVision?.Enabled == true));
        }
    }
}
