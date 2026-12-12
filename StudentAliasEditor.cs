namespace BAAxis;

internal sealed partial class MainForm
{
    private sealed record AliasInputs(TextBox From, TextBox To);
    private readonly List<AliasInputs> aliasInputs = [];
    private readonly TableLayoutPanel aliasTable = new() { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 };
    private AliasInputs? activeAlias;
    private bool aliasesReadOnly;
    private List<StudentAlias> loadedAliases = [];
    private bool aliasesEdited;

    private Control BuildStudentAliasControls()
    {
        var panel = new Panel { Dock = DockStyle.Fill };
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BorderStyle = BorderStyle.FixedSingle, BackColor = Color.FromArgb(246, 251, 255) };
        aliasTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        aliasTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        aliasTable.Controls.Add(new Label { Text = "显示名 A", AutoSize = true, Margin = new Padding(3, 6, 2, 6) }, 0, 0);
        aliasTable.Controls.Add(new Label { Text = "识别为 B", AutoSize = true, Margin = new Padding(3, 6, 2, 6) }, 1, 0);
        scroll.Controls.Add(aliasTable);
        var hint = new Label { Dock = DockStyle.Top, Height = 48, Text = "浮窗显示 A，识别时使用 B。\n名字映射随轴保存。" };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 4, 0, 0) };
        var check = new Button { AutoSize = true, Text = "检查名字映射" };
        var remove = new Button { AutoSize = true, Text = "删除当前条" };
        remove.Click += (_, _) => Guard(() =>
        {
            if (aliasesReadOnly || activeAlias == null) return;
            var remaining = ReadStudentAliases(requireComplete: false);
            int index = aliasInputs.TakeWhile(row => row != activeAlias).Count(row => row.From.Text.Trim().Length > 0 || row.To.Text.Trim().Length > 0);
            if (activeAlias.From.Text.Trim().Length == 0 && activeAlias.To.Text.Trim().Length == 0) return;
            remaining.RemoveAt(index);
            LoadAliasInputs(remaining);
            MarkAxisChanged();
        });
        check.Click += async (_, _) =>
        {
            check.Enabled = false;
            status.Text = "正在检查名字映射…";
            try
            {
                var aliases = ReadStudentAliases();
                await Task.Run(() => StudentNames.ResolveAliases(aliases));
                if (!IsDisposed) status.Text = $"已检查 {aliases.Count} 条名字映射";
            }
            catch (Exception ex) { if (!IsDisposed) status.Text = ex.Message; }
            finally { if (!IsDisposed) check.Enabled = true; }
        };
        actions.Controls.Add(check);
        actions.Controls.Add(remove);
        panel.Controls.Add(scroll);
        panel.Controls.Add(hint);
        panel.Controls.Add(actions);
        return panel;
    }

    private void AddAliasInputs(string from = "", string to = "")
    {
        TextBox Input(string value) => new() { Text = value, Dock = DockStyle.Fill, Cursor = Cursors.IBeam, ReadOnly = aliasesReadOnly, Margin = new Padding(2, 1, 2, 1) };
        var inputs = new AliasInputs(Input(from), Input(to));
        foreach (var input in new[] { inputs.From, inputs.To })
        {
            input.TextChanged += (_, _) => { aliasesEdited = true; MarkAxisChanged(); };
            input.Enter += (_, _) => activeAlias = inputs;
            input.LostFocus += (_, _) =>
            {
                if (!aliasesReadOnly && aliasInputs.LastOrDefault() == inputs &&
                    inputs.From.Text.Trim().Length > 0 && inputs.To.Text.Trim().Length > 0)
                    BeginInvoke(() =>
                    {
                        if (!IsDisposed && !aliasesReadOnly && aliasInputs.LastOrDefault() == inputs &&
                            !inputs.From.Focused && !inputs.To.Focused)
                            AddAliasInputs();
                    });
            };
        }
        int row = aliasInputs.Count + 1;
        aliasInputs.Add(inputs);
        aliasTable.Controls.Add(inputs.From, 0, row);
        aliasTable.Controls.Add(inputs.To, 1, row);
    }

    private List<StudentAlias> ReadStudentAliases(bool requireComplete = true)
    {
        var aliases = new List<StudentAlias>();
        int count = aliasesEdited ? aliasInputs.Count : loadedAliases.Count;
        for (int i = 0; i < count; i++)
        {
            string from = (aliasesEdited ? aliasInputs[i].From.Text : loadedAliases[i].From).Trim();
            string to = (aliasesEdited ? aliasInputs[i].To.Text : loadedAliases[i].To).Trim();
            if (from.Length == 0 && to.Length == 0) continue;
            if (requireComplete && (from.Length == 0 || to.Length == 0))
                throw new ArgumentException($"名字映射第 {i + 1} 行需要填写 A 和 B。");
            aliases.Add(new StudentAlias(from, to));
        }
        return aliases;
    }

    private void LoadAliasInputs(IEnumerable<StudentAlias> aliases)
    {
        var next = aliases.ToList();
        if (aliasInputs.Count > 0 && !aliasesEdited && loadedAliases.SequenceEqual(next)) return;
        aliasTable.SuspendLayout();
        var old = aliasInputs.ToArray();
        aliasInputs.Clear();
        activeAlias = null;
        foreach (var row in old) { row.From.Dispose(); row.To.Dispose(); }
        foreach (var alias in next) AddAliasInputs(alias.From, alias.To);
        AddAliasInputs();
        aliasTable.ResumeLayout();
        loadedAliases = next;
        aliasesEdited = false;
    }
}
