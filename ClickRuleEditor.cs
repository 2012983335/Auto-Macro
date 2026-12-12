namespace BAAxis;

internal sealed class ClickRuleEditor : Form
{
    internal static readonly string[] ModeNames = ["按住重复", "按一下启动、再按一下停止", "按一次执行一轮"];
    private static readonly string[] Actions = ["按键", "鼠标点击", "等待"];
    private readonly TextBox trigger = new() { Width = 155, ReadOnly = true };
    private readonly ComboBox mode = new() { Width = 190, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox process = new() { Width = 145, PlaceholderText = "留空表示全局" };
    private readonly NumericUpDown period = new() { Width = 100, Minimum = 1, Maximum = 60000, DecimalPlaces = 3 };
    private readonly NumericUpDown rate = new() { Width = 95, Minimum = .016666m, Maximum = 1000, DecimalPlaces = 6 };
    private readonly Label duration = new() { AutoSize = true };
    private readonly DataGridView steps = new() { Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill };
    private Keys hotkey;
    private bool syncing;
    public ClickRule? Rule { get; private set; }

    public ClickRuleEditor(ClickRule? original)
    {
        Text = "编辑连点规则";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(800, 460);
        MinimumSize = new Size(650, 400);
        Padding = new Padding(10);
        var header = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        void Field(string title, Control control)
        {
            header.Controls.Add(new Label { Text = title, AutoSize = true, Margin = new Padding(4, 7, 0, 0) });
            header.Controls.Add(control);
        }
        Field("触发键", trigger);
        var side = new ContextMenuStrip();
        foreach (var key in new[] { Keys.XButton1, Keys.XButton2 })
            side.Items.Add(key == Keys.XButton1 ? "鼠标侧键 1" : "鼠标侧键 2", null, (_, _) => SetKey(key | (hotkey & Keys.Modifiers)));
        var pickSide = new Button { Text = "侧键", AutoSize = true };
        pickSide.Click += (_, _) => side.Show(pickSide, new Point(0, pickSide.Height));
        header.Controls.Add(pickSide);
        trigger.PreviewKeyDown += (_, e) => e.IsInputKey = true;
        trigger.KeyDown += (_, e) =>
        {
            e.SuppressKeyPress = true;
            if (e.KeyCode is not (Keys.ControlKey or Keys.Menu or Keys.ShiftKey)) SetKey(e.KeyData);
        };
        trigger.MouseDown += (_, e) =>
        {
            if (e.Button is MouseButtons.XButton1 or MouseButtons.XButton2)
                SetKey((e.Button == MouseButtons.XButton1 ? Keys.XButton1 : Keys.XButton2) | ModifierKeys);
        };
        mode.Items.AddRange(ModeNames);
        Field("方式", mode);
        Field("生效程序", process);
        Field("周期毫秒", period);
        Field("每秒次数", rate);
        header.Controls.Add(duration);
        period.ValueChanged += (_, _) => Synchronize(fromRate: false);
        rate.ValueChanged += (_, _) => Synchronize(fromRate: true);

        var types = new DataGridViewComboBoxColumn { HeaderText = "动作", FlatStyle = FlatStyle.Flat };
        types.Items.AddRange(Actions);
        steps.Columns.Add(types);
        var keys = new DataGridViewComboBoxColumn { HeaderText = "按键或鼠标键", FlatStyle = FlatStyle.Flat };
        keys.Items.Add("");
        keys.Items.AddRange(Native.Buttons);
        foreach (string key in Enum.GetNames<Keys>().Where(key => ClickRule.TryMapKey(key, out _)).OrderBy(key => key))
            if (!keys.Items.Contains(key)) keys.Items.Add(key);
        steps.Columns.Add(keys);
        steps.Columns.Add("Duration", "时长（毫秒）");
        steps.Columns.Add("X", "固定 X（可空）");
        steps.Columns.Add("Y", "固定 Y（可空）");
        steps.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (steps.IsCurrentCellDirty && steps.CurrentCell is DataGridViewComboBoxCell)
                steps.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        steps.CellValueChanged += (_, _) => RefreshDuration();
        steps.RowsRemoved += (_, _) => RefreshDuration();
        steps.DataError += (_, e) => e.ThrowException = false;

        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        void Button(string title, Action action)
        {
            var control = new Button { Text = title, AutoSize = true };
            control.Click += (_, _) => action();
            footer.Controls.Add(control);
        }
        void Add(string action, string key, int time)
        {
            int index = steps.Rows.Add(action, key, time, "", "");
            steps.CurrentCell = steps.Rows[index].Cells[0];
            RefreshDuration();
        }
        Button("添加按键", () => Add(Actions[0], "D1", 34));
        Button("添加鼠标", () => Add(Actions[1], "Left", 34));
        Button("添加等待", () => Add(Actions[2], "", 34));
        Button("上移", () => ShiftRow(-1));
        Button("下移", () => ShiftRow(1));
        Button("删除动作", () => { if (steps.CurrentRow is { } row) steps.Rows.Remove(row); });
        Button("保存规则", SaveRule);
        Button("取消", () => DialogResult = DialogResult.Cancel);
        Controls.Add(steps);
        Controls.Add(footer);
        Controls.Add(header);

        var rule = original ?? new ClickRule((int)Keys.XButton1, ClickTrigger.Hold, "BlueArchive", 100, [new(ClickAction.Mouse, "Left", 34)]);
        SetKey((Keys)rule.Trigger);
        mode.SelectedIndex = (int)rule.Mode;
        process.Text = rule.Process;
        period.Value = rule.Period;
        Synchronize(fromRate: false);
        foreach (var item in rule.Steps) steps.Rows.Add(Actions[(int)item.Action], item.Code, item.Duration, item.X?.ToString() ?? "", item.Y?.ToString() ?? "");
        RefreshDuration();
        Disposed += (_, _) => side.Dispose();
    }

    private void SetKey(Keys value)
    {
        hotkey = value;
        trigger.Text = MainForm.ShortcutName((int)value);
    }

    private void Synchronize(bool fromRate)
    {
        if (syncing) return;
        syncing = true;
        try
        {
            if (fromRate) period.Value = Math.Clamp(decimal.Round(1000m / rate.Value, 3), period.Minimum, period.Maximum);
            else rate.Value = Math.Clamp(decimal.Round(1000m / period.Value, 6), rate.Minimum, rate.Maximum);
        }
        finally { syncing = false; }
        RefreshDuration();
    }

    private void RefreshDuration()
    {
        long length = steps.Rows.Cast<DataGridViewRow>().Sum(row => int.TryParse(TextAt(row, 2), out int value) ? (long)value : 0L);
        duration.Text = length > period.Value
            ? $"一轮 {length} ms，最高 {1000m / length:0.###} 次/秒"
            : $"一轮动作 {length} ms";
    }

    private static string TextAt(DataGridViewRow row, int index) => Convert.ToString(row.Cells[index].Value)?.Trim() ?? "";
    private void ShiftRow(int offset)
    {
        steps.EndEdit();
        if (steps.CurrentRow is not { } row) return;
        int target = row.Index + offset;
        if (target < 0 || target >= steps.Rows.Count) return;
        steps.Rows.Remove(row);
        steps.Rows.Insert(target, row);
        steps.CurrentCell = row.Cells[0];
    }

    private void SaveRule()
    {
        steps.EndEdit();
        try
        {
            int? Coordinate(string value) => value.Length == 0 ? null : int.Parse(value);
            var actions = steps.Rows.Cast<DataGridViewRow>().Select(row => new ClickStep(
                (ClickAction)Array.IndexOf(Actions, TextAt(row, 0)), TextAt(row, 1), int.Parse(TextAt(row, 2)),
                Coordinate(TextAt(row, 3)), Coordinate(TextAt(row, 4)))).ToList();
            Rule = new ClickRule((int)hotkey, (ClickTrigger)mode.SelectedIndex, process.Text.Trim(), period.Value, actions);
            Rule.Validate();
            DialogResult = DialogResult.OK;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException)
        { MessageBox.Show(this, ex.Message, "检查连点规则"); }
    }
}
