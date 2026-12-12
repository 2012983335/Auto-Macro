namespace BAAxis;

internal sealed partial class MainForm
{
    private readonly ComboBox endMode = new() { DropDownStyle=ComboBoxStyle.DropDownList };
    private readonly TextBox endWait = new() { Text="00:02.000" };
    private readonly CheckBox gameOnly = new() { Text = "仅在 BlueArchive 前台回放", AutoSize = true };
    private readonly Button restoreRecording = new() { Text = "撤销上次重录", Enabled = false };
    private (List<AxisEvent> Events, long Offset, string Total, string End, EndCheckMode Mode, long Wait)? previousRecording;
    private void BuildEndControls(Control settings)
    {
        settings.Height=492;
        settings.Controls.Add(new Label { Text="收轴方式",AutoSize=true,Location=new Point(20,284) });
        endMode.Items.AddRange(["按战斗剩余时间", "全部操作结束后等待"]);
        endMode.SetBounds(20,310,208,30);settings.Controls.Add(endMode);
        settings.Controls.Add(new Label { Text="操作结束后等待（分:秒.毫秒）",AutoSize=true,Location=new Point(20,350) });
        endWait.SetBounds(20,378,208,30);settings.Controls.Add(endWait);
        gameOnly.Location = new Point(20, 416);
        settings.Controls.Add(gameOnly);
        restoreRecording.SetBounds(20, 448, 208, 32);
        restoreRecording.Click += (_, _) => Guard(RestoreRecording);
        settings.Controls.Add(restoreRecording);
        endMode.SelectedIndexChanged+=(_,_)=> { end.Enabled=endMode.SelectedIndex==0;endWait.Enabled=endMode.SelectedIndex==1; };
    }
    private void RestoreRecording()
    {
        Idle();
        if (previousRecording is not { } old) return;
        (document.Events, document.BattleStartOffsetMs, document.Total, document.End, document.EndMode, document.EndWaitMs) = old;
        total.Text = document.Total;
        end.Text = document.End;
        BindEndControls();
        BindRecordedEvents();
        previousRecording = null;
        restoreRecording.Enabled = false;
        recordOverwriteUntil = DateTime.MinValue;
        MarkAxisChanged();
        status.Text = $"已恢复上次重录前的 {document.Events.Count:N0} 条操作和时间设置，轴文本与备注保持不变。";
    }
    private void ReadEndControls()
    {
        document.EndMode=endMode.SelectedIndex==1?EndCheckMode.AfterLastAction:EndCheckMode.Remaining;
        if(document.EndMode==EndCheckMode.AfterLastAction) document.EndWaitMs=AxisDocument.Parse(endWait.Text);
        if(document.EndWaitMs<0) throw new ArgumentException("等待时长应大于或等于零。");
    }
    private void BindEndControls()
    {
        endMode.SelectedIndex=document.EndMode==EndCheckMode.AfterLastAction?1:0;
        endWait.Text=AxisDocument.Format(document.EndWaitMs);
    }
    private void MarkBattleStart()
    {
        Idle();ReadAxisTiming();
        if(EventAt(grid.CurrentCell?.RowIndex ?? -1) is not AxisEvent row) throw new ArgumentException("请先选中跳过动画确认键按下的那一行。");
        long offset=AxisDocument.Parse(document.Total)-AxisDocument.Parse(row.Remaining)+document.BattleStartOffsetMs;
        if(offset<0) throw new ArgumentException("该行在本轮起点之前，无法标记。");
        ShiftBattleOrigin(offset,row);
        status.Text=$"已标记开战零点，前置操作时长 {AxisDocument.Format(offset)}。录制的前置重开将在每轮自动重放。";
    }
    private void ShiftBattleOrigin(long offset,AxisEvent? marker)
    {
        long shift=offset-document.BattleStartOffsetMs;
        string nextEnd = document.EndMode==EndCheckMode.Remaining ? AxisDocument.Format(AxisDocument.Parse(document.End)+shift) : document.End;
        var times = new string[document.Events.Count];
        for(int i=0;i<times.Length;i++)
            times[i]=AxisDocument.Format(AxisDocument.Parse(document.Events[i].Remaining)+shift);
        for(int i=0;i<times.Length;i++)
        {
            var e=document.Events[i];
            e.Remaining=times[i];
            e.IsBattleStart=ReferenceEquals(e,marker);
        }
        document.End=nextEnd;
        document.BattleStartOffsetMs=offset;
        MarkAxisChanged();
        end.Text=document.End;
        grid.Refresh();

    }
}


