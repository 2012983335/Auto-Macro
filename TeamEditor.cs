namespace BAAxis;

internal sealed partial class MainForm
{
    private Control BuildAxisTabs()
    {
        var panel=new Panel { Dock=DockStyle.Fill };
        var toolbar=new FlowLayoutPanel { Dock=DockStyle.Top,AutoSize=true,BackColor=Color.White };
        void Add(string text,Action action)
        {
            var button=new AcademyButton { Text=text,Width=145,Height=36,Margin=new Padding(4) };
            button.Click+=(_,_)=>Guard(action);toolbar.Controls.Add(button);
        }
        Add("录制 / 结束  F6",()=>HandleControlKey(1));
        Add("回放 / 暂停  F7",()=>HandleControlKey(2));
        Add("停止  F8",()=>HandleControlKey(3));
        Add("重来  F9",()=>HandleControlKey(4));
        Add("标记开战零点",MarkBattleStart);
        Add("清除开战零点",()=> {Idle();ReadAxisTiming();ShiftBattleOrigin(0,null);status.Text="已清除开战零点，时间恢复为本轮开始时计时。";});
        var search = new FlowLayoutPanel { Width = 353, Height = 44, Margin = Padding.Empty };
        var locate = new AcademyButton { Text = "按时间定位", Width = 116, Height = 36, Margin = new Padding(4) };
        locate.Click += (_, _) => Guard(LocateByTime);
        jumpTime.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            Guard(LocateByTime);
        };
        search.Controls.AddRange([new Label { Text = "剩余时间", AutoSize = true, Margin = new Padding(7, 12, 3, 0) }, jumpTime, locate]);
        toolbar.Controls.Add(search);
        panel.Controls.Add(grid);panel.Controls.Add(toolbar);
        grid.CellFormatting+=(_,e)=>
        {
            if(e.RowIndex<0 || EventAt(e.RowIndex) is not AxisEvent row) return;
            if((grid.Columns[e.ColumnIndex].Name is "X" or "Y") && row.Action is ActionKind.KeyDown or ActionKind.KeyUp) {e.Value="";e.FormattingApplied=true;}
        };
        return panel;
    }
    private void SetEditorsReadOnly(bool value)
    {
        grid.ReadOnly=true;
        hideMoves.Enabled=!value;
        jumpTime.Enabled=!value;
        gameOnly.Enabled=!value;
        restoreRecording.Enabled=!value && previousRecording.HasValue;
        guideText.ReadOnly=value;
        aliasesReadOnly = value;
        foreach (var row in aliasInputs) row.From.ReadOnly = row.To.ReadOnly = value;
        guidePagingMode.Enabled=!value && !document.GuideDisplay.AutoAdvance;
        guideDisplayMode.Enabled=!value || guideOverlay!=null;
        positionNotes.ReadOnly=value;cardNotes.ReadOnly=value;scoreNotes.ReadOnly=value;
        total.Enabled=!value;count.Enabled=!value;endMode.Enabled=!value;
        end.Enabled=!value && endMode.SelectedIndex==0;
        endWait.Enabled=!value && endMode.SelectedIndex==1;
        UpdateGuideSettingsAvailability();
    }
}
