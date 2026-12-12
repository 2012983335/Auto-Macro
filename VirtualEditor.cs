namespace BAAxis;

internal sealed partial class MainForm
{
    private readonly CheckBox hideMoves = new() { Text = "隐藏移动", AutoSize = true, Margin = new Padding(4, 9, 10, 0) };
    private readonly Label eventCount = new() { AutoSize = true, Margin = new Padding(0, 9, 12, 0) };
    private readonly TextBox jumpTime = new() { AccessibleName = "定位剩余时间", PlaceholderText = "02:58.000  Ctrl+G", Width = 138, Margin = new Padding(4, 9, 4, 0) };
    private List<int>? actionRows;

    private AxisEvent? EventAt(int index)
    {
        if (index < 0) return null;
        if (actionRows != null) index = index < actionRows.Count ? actionRows[index] : -1;
        return index >= 0 && index < document.Events.Count ? document.Events[index] : null;
    }
    private void BindRecordedEvents()
    {
        grid.CurrentCell = null;
        actionRows = null;
        if (hideMoves.Checked)
        {
            actionRows = [];
            for (int i = 0; i < document.Events.Count; i++)
                if (document.Events[i].Action != ActionKind.Move) actionRows.Add(i);
        }
        grid.RowCount = actionRows?.Count ?? document.Events.Count;
        eventCount.Text = actionRows == null ? $"{grid.RowCount:N0} 条" : $"{grid.RowCount:N0} / {document.Events.Count:N0} 条";
        grid.Invalidate();
    }
    private void FilterRecordedEvents()
    {
        var cell = grid.CurrentCell;
        int index = cell?.RowIndex ?? -1, column = cell?.ColumnIndex ?? 0;
        if (index >= 0 && actionRows != null) index = actionRows[index];
        BindRecordedEvents();
        if (index < 0 || grid.RowCount == 0) return;
        int row = actionRows?.BinarySearch(index) ?? index;
        // When filtering out the selected move, continue at the next action if available.
        if (row < 0) row = Math.Min(~row, grid.RowCount - 1);
        grid.CurrentCell = grid.Rows[row].Cells[column];
    }
    private void LocateByTime()
    {
        Idle();
        if (grid.RowCount == 0) throw new ArgumentException("没有可定位的操作，请检查录制内容或取消隐藏移动。");
        string query = jumpTime.Text.Trim();
        long target = AxisDocument.Parse(query.Contains('.') ? query : query + ".000");
        int closest = 0;
        long distance = long.MaxValue;
        // Imported events may be unsorted. A tie keeps the first visible row.
        for (int i = 0; i < grid.RowCount; i++)
        {
            long gap = Math.Abs(AxisDocument.Parse(EventAt(i)!.Remaining) - target);
            if (gap >= distance) continue;
            (closest, distance) = (i, gap);
            if (gap == 0) break;
        }
        grid.CurrentCell = grid.Rows[closest].Cells[0];
        grid.Focus();
        status.Text = $"已定位第 {closest + 1:N0} 行，剩余 {EventAt(closest)!.Remaining}" +
            (distance == 0 ? "" : $"，与目标相差 {distance:N0} 毫秒");
    }
    private void LocateBattleStart()
    {
        Idle();
        int index = document.Events.FindIndex(e => e.IsBattleStart);
        if (index < 0) throw new ArgumentException("尚未标记开战零点。");
        if (actionRows != null && document.Events[index].Action == ActionKind.Move) hideMoves.Checked = false;
        int row = actionRows?.BinarySearch(index) ?? index;
        grid.CurrentCell = grid.Rows[row].Cells[0];
        grid.Focus();
    }
    private void CheckPlayback()
    {
        Idle();
        ReadAxisTiming();
        var events = new Runner(document, (int)count.Value).Prepare();
        long duration = document.CheckAt(events);
        int presses = events.Count(item => item.Event.Action is ActionKind.KeyDown or ActionKind.MouseDown);
        status.Text = $"检查通过，单轮 {AxisDocument.Format(duration)}，共 {events.Count:N0} 个事件，按下 {presses:N0} 次。未发送键鼠输入。";
    }
    private void InitializeVirtualGrid()
    {
        grid.VirtualMode=true;
        // Drop virtual rows before WinForms destroys the grid handle, only after all close prompts succeed.
        FormClosed += (_, _) => grid.RowCount = 0;
        grid.ReadOnly=true;
        grid.AllowUserToAddRows=false;
        grid.AllowUserToDeleteRows=false;
        grid.SelectionMode=DataGridViewSelectionMode.FullRowSelect;
        grid.RowTemplate.Height=38;
        grid.CellValueNeeded+=(_,e)=>
        {
            var row=EventAt(e.RowIndex);
            if(row==null) return;
            e.Value=grid.Columns[e.ColumnIndex].DataPropertyName switch
            {
                "Remaining"=>row.Remaining,
                "Action"=>row.Action switch
                {
                    ActionKind.SelectStudent => "选学生", ActionKind.MouseClick => "鼠标点击",
                    ActionKind.KeyDown => "按键按下", ActionKind.KeyUp => "按键松开",
                    ActionKind.MouseDown => "鼠标按下", ActionKind.MouseUp => "鼠标松开",
                    ActionKind.Move => "鼠标移动", _ => "滚轮"
                },
                "Code"=>row.Code, "X"=>row.X, "Y"=>row.Y,
                "Delta"=>row.Action == ActionKind.Wheel ? row.Delta : null, "Extended"=>row.Extended, "IsBattleStart"=>row.IsBattleStart,
                _=>null
            };
        };
    }
}
