namespace BAAxis;

internal sealed partial class MainForm
{
    private readonly NumericUpDown guidePages = new() { Minimum = 1, Maximum = 4 };
    private readonly NumericUpDown guideFontSize = new() { Minimum = 8, Maximum = 72 };
    private readonly NumericUpDown guideOpacity = new() { Minimum = 10, Maximum = 100 };
    private readonly ComboBox guideHandSize = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox guideBackground = new() { Text = "文字背景", AutoSize = true };
    private readonly CheckBox guideOutline = new() { Text = "黑色描边", AutoSize = true };
    private readonly Button guideColor = new() { Text = "选择颜色" };
    private readonly TextBox[] guideBindings = Enumerable.Range(0, 10).Select(_ => new TextBox { ReadOnly = true }).ToArray();
    private readonly Label[] guideBindingLabels = new[] { "下一页", "上一页", "第 1 页", "第 2 页", "第 3 页", "第 4 页", "锁定 / 解锁", "重置轴进度", "退回上一步", "前进下一步" }
        .Select(text => new Label { Text = text, AutoSize = true }).ToArray();
    private readonly Button guideApply = new() { Text = "保存显示设置", AutoSize = true };

    private Control BuildGuideSettings()
    {
        var host = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var panel = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2 };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 57));
        void Row(Control label, Control input)
        {
            int row = panel.RowCount++;
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            label.Anchor = AnchorStyles.Left;
            input.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            panel.Controls.Add(label, 0, row);
            panel.Controls.Add(input, 1, row);
        }
        void Field(string label, Control input) => Row(new Label { Text = label, AutoSize = true }, input);

        guideHandSize.Items.AddRange(["三张手牌", "五张手牌"]);
        Field("手牌布局", guideHandSize);
        Field("平均分页数", guidePages);
        Field("字号（磅）", guideFontSize);
        Field("不透明度 %", guideOpacity);
        Field("文字颜色", guideColor);
        guideColor.Click += (_, _) =>
        {
            using var picker = new ColorDialog { Color = guideColor.BackColor, FullOpen = true };
            if (picker.ShowDialog(this) == DialogResult.OK) SetGuideColor(picker.Color);
        };
        Row(guideBackground, guideOutline);
        for (int i = 0; i < guideBindings.Length; i++)
        {
            var input = guideBindings[i];
            input.KeyDown += (_, e) =>
            {
                e.SuppressKeyPress = true;
                if (e.KeyCode is Keys.ControlKey or Keys.ShiftKey or Keys.Menu) return;
                int value = e.Modifiers == Keys.None && e.KeyCode is Keys.Back or Keys.Delete ? 0 : (int)e.KeyData;
                SetGuideBinding(input, value);
            };
            Row(guideBindingLabels[i], input);
        }
        var lookup = new Button { Text = "学生名与别名…", AutoSize = true };
        lookup.Click += (_, _) => ShowStudentNames();
        guideApply.Click += (_, _) => Guard(ApplyGuideSettings);
        Row(lookup, guideApply);
        var tip = new Label { Text = "按新组合键设置，按退格或 Delete 清除。", AutoSize = true, ForeColor = Color.FromArgb(75, 102, 124) };
        panel.Controls.Add(tip, 0, panel.RowCount++);
        panel.SetColumnSpan(tip, 2);
        host.Controls.Add(panel);
        return host;
    }

    private static void SetGuideBinding(TextBox input, int value)
    {
        input.Tag = value;
        input.Text = value == 0 ? "未绑定" : ShortcutName(value);
    }

    internal static string ShortcutName(int value)
    {
        var keys = (Keys)value;
        var key = keys & Keys.KeyCode;
        string name = key is >= Keys.D0 and <= Keys.D9 ? ((int)(key - Keys.D0)).ToString() : key.ToString();
        return (keys.HasFlag(Keys.Control) ? "Ctrl+" : "") + (keys.HasFlag(Keys.Alt) ? "Alt+" : "") +
            (keys.HasFlag(Keys.Shift) ? "Shift+" : "") + name;
    }

    private void SetGuideColor(Color color)
    {
        guideColor.BackColor = color;
        guideColor.ForeColor = color.GetBrightness() < .5 ? Color.White : Color.Black;
    }

    private void BindGuideSettings()
    {
        var options = document.GuideDisplay;
        guidePages.Value = Math.Clamp(options.Pages, 1, 4);
        guideFontSize.Value = Math.Clamp(options.FontSize, 8, 72);
        guideOpacity.Value = Math.Clamp(options.OpacityPercent, 10, 100);
        guideHandSize.SelectedIndex = options.HandSize == 5 ? 1 : 0;
        guideBackground.Checked = options.Background;
        guideOutline.Checked = options.TextOutline;
        SetGuideColor(Color.FromArgb(options.TextColor));
        var keys = options.Hotkeys;
        for (int i = 0; i < keys.Length; i++) SetGuideBinding(guideBindings[i], keys[i]);
        UpdateGuideSettingsAvailability();
    }

    private void UpdateGuideSettingsAvailability()
    {
        bool automatic = guideDisplayMode.SelectedIndex == 1;
        guideCorrectionBar.Visible = automatic;
        guideProgress.Visible = automatic;
        UpdateGuideProgress();
        bool available = !recording && runner == null && !fileBusy && !guideStarting;
        guidePages.Enabled = available && !automatic && guidePagingMode.SelectedIndex == 0;
        guideHandSize.Enabled = available && automatic;
        guideFontSize.Enabled = guideOpacity.Enabled = guideBackground.Enabled = guideOutline.Enabled = guideColor.Enabled = guideApply.Enabled = available;
        guideApply.Text = guideOverlay == null ? "保存显示设置" : "更新浮窗";
        for (int i = 0; i < guideBindings.Length; i++)
        {
            bool visible = i == 6 || (automatic ? i >= 7 : i < 6);
            guideBindingLabels[i].Visible = guideBindings[i].Visible = visible;
            guideBindings[i].Enabled = available;
        }
    }

    private GuideDisplayOptions ReadGuideSettings(GuideDisplayOptions current)
    {
        var options = current with
        {
            Pages = (int)guidePages.Value, HandSize = guideHandSize.SelectedIndex == 1 ? 5 : 3,
            FontSize = (int)guideFontSize.Value, OpacityPercent = (int)guideOpacity.Value,
            Background = guideBackground.Checked, TextOutline = guideOutline.Checked, TextColor = guideColor.BackColor.ToArgb(),
            ManualPageBreaks = guidePagingMode.SelectedIndex == 1, AutoAdvance = guideDisplayMode.SelectedIndex == 1,
            NextKey = (int)guideBindings[0].Tag!, PreviousKey = (int)guideBindings[1].Tag!,
            Page1Key = (int)guideBindings[2].Tag!, Page2Key = (int)guideBindings[3].Tag!,
            Page3Key = (int)guideBindings[4].Tag!, Page4Key = (int)guideBindings[5].Tag!, LockKey = (int)guideBindings[6].Tag!,
            ResetKey = (int)guideBindings[7].Tag!, StepBackKey = (int)guideBindings[8].Tag!, StepForwardKey = (int)guideBindings[9].Tag!
        };
        options.Validate();
        return options;
    }

    private void ApplyGuideSettings()
    {
        if (recording || runner != null || fileBusy || guideStarting) throw new InvalidOperationException("请先结束当前操作。");
        var current = guideOverlay?.SnapshotOptions() ?? document.GuideDisplay;
        var options = ReadGuideSettings(current);
        CheckActiveClickBindings(options);
        bool showing = guideOverlay != null;
        if (showing && current.HandSize == options.HandSize && current.Hotkeys.SequenceEqual(options.Hotkeys))
        {
            guideOverlay!.UpdateDisplay(guideText.Text, options);
            document.GuideDisplay = guideOverlay.SnapshotOptions();
            status.Text = "已更新浮窗";
            return;
        }
        int previousPage = guideOverlay?.CurrentPage ?? 0;
        var session = guideOverlay?.Session;
        StopGuide();
        document.GuideDisplay = options;
        if (showing)
        {
            try { StartGuide(session); guideOverlay!.GoToPage(previousPage); }
            catch
            {
                document.GuideDisplay = current;
                BindGuideSettings();
                StartGuide(session);
                guideOverlay!.GoToPage(previousPage);
                throw;
            }
            return;
        }
        status.Text = "设置将在显示轴时生效";
    }
}
