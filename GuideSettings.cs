namespace BAAxis;

internal sealed partial class MainForm
{
    private void EditGuideSettings()
    {
        if (recording || runner != null || fileBusy) throw new InvalidOperationException("请先结束录制或回放。");
        var current = (guideOverlay?.SnapshotOptions() ?? document.GuideDisplay) with {ManualPageBreaks=guidePagingMode.SelectedIndex==1};
        using var dialog = new Form { Text = "轴文本显示设置", ClientSize = new Size(560, 680), StartPosition = FormStartPosition.CenterParent,
            Font = Font, MinimizeBox = false, MaximizeBox = false, FormBorderStyle = FormBorderStyle.FixedDialog };
        var panel = new TableLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, ColumnCount = 2, Padding = new Padding(16) };
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200));
        panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void Row(string label, Control input)
        {
            int row = panel.RowCount++;
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(3, 8, 3, 3) }, 0, row);
            input.Margin = new Padding(3, 4, 3, 4);
            input.Width = 270;
            panel.Controls.Add(input, 1, row);
        }
        NumericUpDown Number(string label, int value, int min, int max)
        {
            var input = new NumericUpDown { Minimum = min, Maximum = max, Value = Math.Clamp(value, min, max) };
            Row(label, input); return input;
        }
        var pages = Number("页数（按行平均分配）", current.Pages, 1, 4);
        pages.Enabled=!current.ManualPageBreaks;
        if(current.ManualPageBreaks) Row("手动分页",new Label {Text="按写轴区的分页线确定页数，最多 4 页。",AutoSize=true});
        Row("位置与大小", new Label { Text = "解锁后直接拖动文字区和边缘调整", AutoSize = true });
        var size = Number("字号", current.FontSize, 8, 72);
        var opacity = Number("不透明度 %", current.OpacityPercent, 10, 100);
        var background = new CheckBox { Text = "显示文字背景", Checked = current.Background };
        Row("背景", background);
        int color = current.TextColor;
        var chooseColor = new Button { Text = "选择文字颜色", BackColor = Color.FromArgb(color) };
        chooseColor.Click += (_, _) =>
        {
            using var picker = new ColorDialog { Color = Color.FromArgb(color), FullOpen = true };
            if (picker.ShowDialog(dialog) == DialogResult.OK) { color = picker.Color.ToArgb(); chooseColor.BackColor = picker.Color; }
        };
        Row("文字颜色", chooseColor);
        string[] labels = ["下一页", "上一页", "直达第 1 页", "直达第 2 页", "直达第 3 页", "直达第 4 页", "锁定 / 解锁"];
        var bindings = new TextBox[7];
        for (int i = 0; i < bindings.Length; i++)
        {
            var input = new TextBox { ReadOnly = true, Tag = current.Hotkeys[i], Text = current.Hotkeys[i] == 0 ? "未绑定" : ((Keys)current.Hotkeys[i]).ToString() };
            input.KeyDown += (_, e) =>
            {
                e.SuppressKeyPress = true;
                if (e.KeyCode is Keys.ControlKey or Keys.ShiftKey or Keys.Menu) return;
                int value = e.Modifiers == Keys.None && e.KeyCode is Keys.Back or Keys.Delete ? 0 : (int)e.KeyData;
                input.Tag = value;
                input.Text = value == 0 ? "未绑定" : ((Keys)value).ToString();
            };
            bindings[i] = input;
            Row(labels[i], input);
        }
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft };
        var apply = new Button { Text = "应用", AutoSize = true };
        var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, AutoSize = true };
        GuideDisplayOptions? result = null;
        apply.Click += (_, _) =>
        {
            try
            {
                result = current with { Pages = (int)pages.Value,
                    FontSize = (int)size.Value, OpacityPercent = (int)opacity.Value, Background = background.Checked, TextColor = color,
                    NextKey = (int)bindings[0].Tag!, PreviousKey = (int)bindings[1].Tag!, Page1Key = (int)bindings[2].Tag!, Page2Key = (int)bindings[3].Tag!,
                    Page3Key = (int)bindings[4].Tag!, Page4Key = (int)bindings[5].Tag!, LockKey = (int)bindings[6].Tag! };
                result.Validate(); dialog.DialogResult = DialogResult.OK;
            }
            catch (ArgumentException ex) { MessageBox.Show(dialog, ex.Message, "设置有误"); }
        };
        buttons.Controls.Add(apply); buttons.Controls.Add(cancel);
        dialog.Controls.Add(panel); dialog.Controls.Add(buttons);
        dialog.CancelButton = cancel;
        if (dialog.ShowDialog(this) != DialogResult.OK || result == null) return;
        bool showing = guideOverlay != null;
        int previousPage = guideOverlay?.CurrentPage ?? 0;
        StopGuide();
        document.GuideDisplay = result;
        if (showing)
        {
            try { StartGuide(); guideOverlay!.GoToPage(previousPage); }
            catch
            {
                document.GuideDisplay = current;
                try { StartGuide(); } catch { }
                throw;
            }
        }
    }
}
