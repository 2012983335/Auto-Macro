namespace BAAxis;

internal sealed partial class MainForm
{
    private readonly TextBox positionNotes=new() {Multiline=true,ScrollBars=ScrollBars.Vertical,AcceptsReturn=true};
    private readonly TextBox cardNotes=new() {Multiline=true,ScrollBars=ScrollBars.Vertical,AcceptsReturn=true};
    private readonly TextBox scoreNotes=new();

    private Control BuildNotesControls()
    {
        var panel=new Panel {Dock=DockStyle.Fill,AutoScroll=true,BackColor=Color.FromArgb(247,251,255)};
        void Field(string label,TextBox input,int top,int height,string example)
        {
            panel.Controls.Add(new Label {Text=label,AutoSize=true,Location=new Point(12,top)});
            input.SetBounds(12,top+28,244,height);
            input.PlaceholderText=example;
            panel.Controls.Add(input);
        }
        Field("学生站位（按自己的顺序记录）",positionNotes,16,110,"例如：1 星野，2 妃咲……");
        Field("选牌（起手、预选或使用顺序）",cardNotes,170,110,"例如：起手 A、B、C；预选……");
        Field("分数",scoreNotes,324,30,"例如：40,045,201 或最佳成绩备注");
        panel.Controls.Add(new Label {Text="这些记录随轴文件一起保存，\n仅作备注，不参与操作回放。",Location=new Point(12,406),Size=new Size(250,54)});
        return panel;
    }
    private void ReadNotes()
    {
        document.PositionNotes=positionNotes.Text;
        document.CardNotes=cardNotes.Text;
        document.ScoreNotes=scoreNotes.Text;
    }
    private void BindNotes()
    {
        positionNotes.Text=document.PositionNotes;
        cardNotes.Text=document.CardNotes;
        scoreNotes.Text=document.ScoreNotes;
    }
}
