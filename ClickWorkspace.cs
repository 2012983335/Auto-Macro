using System.Text.Json;

namespace BAAxis;

internal sealed partial class MainForm
{
    private sealed record ClickLibrary(List<ClickPlan> Plans, int Selected);
    private readonly AcademyButton clickNavigation = new() { Text = "连点与脚本" };
    private readonly Panel clickWorkspace = new() { Dock = DockStyle.Fill, Visible = false };
    private readonly ComboBox clickPlans = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 250 };
    private readonly ListBox clickRules = new() { Dock = DockStyle.Fill, HorizontalScrollbar = true, IntegralHeight = false };
    private readonly TextBox clickSource = new() { Dock = DockStyle.Fill, Multiline = true, MaxLength = 0, AcceptsTab = true, ScrollBars = ScrollBars.Both, WordWrap = false };
    private readonly DataGridView clickPreview = new() { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
        AllowUserToDeleteRows = false, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect, BackgroundColor = Color.White, MultiSelect = false };
    private readonly Label clickSummary = new() { Dock = DockStyle.Top, Height = 42, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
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
    private FileStamp? clickLibraryOnDisk;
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
            if (clickEngine.NextDelay == 0)
            {
                if (clickWake == null)
                {
                    clickTimerResolution = Native.timeBeginPeriod(1) == 0;
                    clickWake = new System.Threading.Timer(_ => QueueClickTick());
                }
                clickWake.Change(0, Timeout.Infinite);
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
                using var file = File.OpenRead(path);
                using var json = JsonDocument.Parse(file);
                var root = json.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("Plans", out var plans) ||
                    plans.ValueKind != JsonValueKind.Array || plans.GetArrayLength() == 0)
                    throw new InvalidDataException("方案列表为空或格式不正确。");
                int selected = root.TryGetProperty("Selected", out var index) && index.ValueKind == JsonValueKind.Number &&
                    index.TryGetInt32(out int value) ? value : 0;
                int i = 0, skipped = 0;
                foreach (var item in plans.EnumerateArray())
                {
                    ClickPlan? plan = null;
                    try { plan = item.Deserialize<ClickPlan>(); }
                    catch (JsonException) { }
                    if (plan == null || !ValidPlanStructure(plan)) skipped++;
                    else
                    {
                        if (i == 0 && plan.Rules != null) clickProfiles[0] = plan;
                        else clickProfiles.Add(plan);
                        if (i == selected) clickIndex = clickProfiles.Count - 1;
                    }
                    i++;
                }
                if (skipped > 0) status.Text = $"已跳过 {skipped} 个损坏方案，保存时将备份原方案库。";
                else clickLibraryOnDisk = GetFileStamp(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            { status.Text = "连点方案读取失败，保存时将备份原方案库。" + ex.Message; }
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
                    int delay = clickEngine.NextDelay;
                    if (delay == Timeout.Infinite) StopClickWake();
                    else clickWake.Change(delay, Timeout.Infinite);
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
        Button(bar, "导入方案", () =>
        {
            EnsureClickEditable();
            using var file = new OpenFileDialog { Filter = "简单连点方案 (*.clickplan)|*.clickplan" };
            if (file.ShowDialog(this) != DialogResult.OK) return;
            var plan = ReadSimplePlan(file.FileName);
            AddClickPlan(plan with { Name = NameClickPlan(plan.Name) });
            status.Text = "已导入简单方案，请检查触发键和动作后再开启。";
        });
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
        Button(ruleBar, "导出方案", () =>
        {
            ValidateRules();
            using var file = new SaveFileDialog { Filter = "简单连点方案 (*.clickplan)|*.clickplan", DefaultExt = "clickplan", FileName = CurrentClickPlan.Name + ".clickplan" };
            if (file.ShowDialog(this) != DialogResult.OK) return;
            ExportSimplePlan(file.FileName);
            status.Text = "已导出简单连点方案";
        });
        Button(ruleBar, "生成 v2 脚本", () =>
        {
            EnsureClickEditable();
            var rules = ValidateRules();
            AddClickPlan(new(NameClickPlan(CurrentClickPlan.Name + " 脚本"), null, ClickScript.Generate(rules)));
        });
        var contents = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        contents.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        contents.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        var ruleList = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0,0,8,0) };
        ruleList.Controls.Add(clickRules);
        ruleList.Controls.Add(new Label { Text = "触发规则", Dock = DockStyle.Top, Height = 42, TextAlign = ContentAlignment.MiddleLeft, Font = new Font(Font, FontStyle.Bold) });
        contents.Controls.Add(ruleList, 0, 0);
        var preview = new Panel { Dock = DockStyle.Fill };
        foreach (var (name, title, weight) in new[] { ("Start", "开始 (ms)", 22), ("Action", "动作", 31), ("Time", "时长 (ms)", 22), ("Target", "位置", 25) })
            clickPreview.Columns.Add(new DataGridViewTextBoxColumn { Name = name, HeaderText = title, FillWeight = weight, SortMode = DataGridViewColumnSortMode.NotSortable });
        clickPreview.ColumnHeadersHeight = 32;
        clickPreview.RowTemplate.Height = 32;
        clickPreview.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(239,248,253);
        preview.Controls.Add(clickPreview);
        preview.Controls.Add(clickSummary);
        contents.Controls.Add(preview, 1, 0);
        clickRules.SelectedIndexChanged += (_, _) => ShowClickPreview();
        clickRules.DoubleClick += (_, _) => Guard(() => EditClickRule(adding: false));
        rulePane.Controls.Add(contents);
        rulePane.Controls.Add(ruleBar);
        var scriptBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        Button(scriptBar, "保存脚本", () => { EnsureClickEditable(); SaveClickScript(); status.Text = "脚本已保存"; });
        Button(scriptBar, "复制脚本", () =>
        {
            string name = NameClickPlan(CurrentClickPlan.Name + " 副本");
            AddClickPlan(CurrentClickPlan with { Name = name, Script = clickSource.Text });
        });
        Button(scriptBar, "导出 .ahk", () =>
        {
            using var file = new SaveFileDialog { Filter = "AutoHotkey v2 (*.ahk)|*.ahk", FileName = CurrentClickPlan.Name + ".ahk" };
            if (file.ShowDialog(this) == DialogResult.OK) ExportClickScript(file.FileName, clickSource.Text);
        });
        var check = new Button { Text = "检查语法", AutoSize = true };
        check.Click += async (_, _) =>
        {
            if (clickTransition) return;
            if (ClickEnabled || runner != null) { status.Text = "请先关闭脚本或结束回放。"; return; }
            clickTransition = true;
            RefreshClickControls();
            try
            {
                string error = await AhkSession.ValidateAsync(CurrentClickPlan with { Script = clickSource.Text });
                if (error.Length > 0)
                {
                    MessageBox.Show(this, error, "AutoHotkey 语法错误");
                    SelectScriptError(error);
                }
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
        clickLibraryOnDisk = WriteLocalSettings(path, new ClickLibrary(clickProfiles, clickIndex), clickLibraryOnDisk);
        clickLibraryDirty = false;
    }

    private static void ExportClickScript(string path, string script) => WriteAtomic(path, stream =>
    {
        using var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(true, true));
        writer.Write(script);
    });

    private void SelectScriptError(string error)
    {
        var match = System.Text.RegularExpressions.Regex.Match(error, @"(?i)\bscript\.ahk\s*\((\d+)\)");
        if (!int.TryParse(match.Groups[1].Value, out int line) || line < 1) return;
        SelectSourceLine(clickSource, line);
        status.Text = $"请检查脚本第 {line} 行";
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
                clickRules.Items.Add($"{ShortcutName(rule.Trigger)}    {ClickRuleEditor.ModeNames[(int)rule.Mode]}    {rule.Period:0.###} ms    {rule.Steps.Count} 步    {(rule.Process.Length > 0 ? rule.Process : "全局")}");
            if (clickRules.Items.Count > 0) clickRules.SelectedIndex = 0;
            else ShowClickPreview();
        }
        finally { bindingClicks = false; }
        RefreshClickControls();
    }

    private void RefreshClickControls()
    {
        clickSwitch.Enabled = !clickTransition && runner == null;
        clickSwitch.Text = ClickEnabled ? "关闭" : "开启";
        clickState.Text = clickTransition ? "处理中…" : clickEngine.NeedsRelease && !clickEngine.Enabled ?
            "松开失败 · 按 F8 重试" : ClickEnabled ? "已开启 · F8 全部停止" : "已关闭";
        clickPlans.Enabled = !ClickEnabled && !clickTransition && runner == null;
        clickSource.ReadOnly = ClickEnabled || clickTransition || runner != null;
    }

    private void ShowClickPreview()
    {
        clickPreview.Rows.Clear();
        int index = clickRules.SelectedIndex;
        if (index < 0 || CurrentClickPlan.Rules is not { } rules)
        {
            clickSummary.Text = "添加或选中规则后可预览一轮动作";
            return;
        }
        var rule = rules[index];
        int time = 0;
        foreach (var step in rule.Steps)
        {
            string action = step.Action switch
            {
                ClickAction.Key => "按键 " + step.Code,
                ClickAction.Mouse => "鼠标 " + step.Code,
                _ => "等待"
            };
            string position = step.Action != ClickAction.Mouse ? "" : step.X.HasValue ? $"({step.X}, {step.Y})" : "当前指针";
            clickPreview.Rows.Add(time, action, step.Duration, position);
            time += step.Duration;
        }
        if (rule.Mode != ClickTrigger.Once && time < rule.Period)
            clickPreview.Rows.Add(time, "周期间隔", rule.Period - time, "");
        clickPreview.ClearSelection();
        clickSummary.Text = $"单轮预览 · {time} ms 动作" + (rule.Mode == ClickTrigger.Once ? " · 仅执行一次" : $" · 每秒最多 {1000m/rule.Period:0.###} 次");
    }

    private static bool ValidPlanStructure(ClickPlan? plan) =>
        plan != null && !string.IsNullOrWhiteSpace(plan.Name) && (plan.Rules == null) != (plan.Script == null) &&
        (plan.Rules == null || plan.Rules.TrueForAll(rule => rule != null && rule.Process != null && Enum.IsDefined(rule.Mode) &&
            rule.Period is >= 1 and <= 60000 && rule.Steps is { Count: >= 1 and <= 100 } &&
            rule.Steps.TrueForAll(step => step != null && Enum.IsDefined(step.Action) && step.Code != null && step.Duration is >= 1 and <= 60000)));

    private static ClickPlan ReadSimplePlan(string path)
    {
        using var file = File.OpenRead(path);
        var plan = JsonSerializer.Deserialize<ClickPlan>(file);
        if (plan?.Rules is not { Count: > 0 } || !ValidPlanStructure(plan))
            throw new InvalidDataException("文件须为包含有效规则的简单连点方案，脚本请使用“导入 .ahk”。");
        ValidateRules(plan.Rules);
        return plan with { Directory = null };
    }

    private void ExportSimplePlan(string path)
    {
        ValidateRules();
        WriteJson(path, CurrentClickPlan with { Directory = null });
    }

    private List<ClickRule> ValidateRules() => ValidateRules(CurrentClickPlan.Rules!);
    private static List<ClickRule> ValidateRules(List<ClickRule> rules)
    {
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
        CheckPlaybackRelease();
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
                    if (clickWorkspace.Visible)
                    {
                        MessageBox.Show(this, error, "AutoHotkey 脚本错误");
                        SelectScriptError(error);
                    }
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
