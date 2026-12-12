using System.Drawing.Drawing2D;
using System.Reflection;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace BAAxis;

internal sealed partial class MainForm
{
    private static readonly Color Ink = Color.FromArgb(43, 70, 94);
    private Bitmap? backdrop;
    private nint backdropDc, backdropHandle, backdropPrevious;
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint source);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint target, int x, int y, int width, int height, nint source, int left, int top, uint operation);
    private readonly Image artwork = LoadBackdropArtwork();

    private static Image LoadArtwork(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("BAAxis.Assets."+name)!;
        using var image = Image.FromStream(stream);
        return new Bitmap(image);
    }

    private static Bitmap LoadBackdropArtwork()
    {
        using var original = LoadArtwork("background.png");
        // Prepare the 1080p wallpaper once instead of resampling the original after each resize.
        const int width = 1920;
        int height = (int)Math.Round((double)original.Height * width / original.Width);
        var image = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var graphics = Graphics.FromImage(image);
        graphics.Clear(Color.FromArgb(239, 248, 253));
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.DrawImage(original, 0, 0, width, height);
        using var wash = new SolidBrush(Color.FromArgb(35, 250, 253, 255));
        graphics.FillRectangle(wash, 0, 0, width, height);
        return image;
    }

    private void InitializeThemeLayout()
    {
        SuspendLayout();
        Text = "Auto-宏";
        using (var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("BAAxis.Assets.app.ico")!)
        using (var icon=new Icon(stream)) Icon=(Icon)icon.Clone();
        ClientSize = new Size(1280, 800);
        MinimumSize = new Size(1080, 720);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Microsoft YaHei UI", 10);
        ForeColor = Ink;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(239, 248, 253);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Padding = new Padding(24, 12, 24, 16), ColumnCount = 1, RowCount = 3 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 86));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));

        var header = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = new Padding(0, 0, 0, 18) };
        var appBadge=new PictureBox {Image=LoadArtwork("app-icon.png"),SizeMode=PictureBoxSizeMode.Zoom,Location=new Point(0,6),Size=new Size(52,52),BackColor=Color.Transparent};
        header.Controls.Add(appBadge);
        var title = new Label { Text = "Auto-宏", AutoSize = true, Font = new Font(Font.FontFamily, 24, FontStyle.Bold), Location = new Point(64, 6), BackColor = Color.Transparent };
        header.Controls.Add(title);
        var files = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 405, Padding = new Padding(0, 16, 0, 0), BackColor = Color.Transparent, WrapContents = false };
        void AddButton(FlowLayoutPanel host, string text, Action action, bool primary = false)
        {
            var button = new AcademyButton { Text = text, Width = 91, Height = 42, Primary = primary, Margin = new Padding(4, 0, 4, 0) };
            button.Click += (_, _) => Guard(action);
            host.Controls.Add(button);
        }
        AddButton(files, "新建", NewAxis);
        AddButton(files, "打开", Open);
        AddButton(files, "保存", () => Save(), true);
        AddButton(files, "另存", () => Save(saveAs: true));
        header.Controls.Add(files);
        macroNavigation.SetBounds(231, 16, 112, 42);
        guideNavigation.SetBounds(351, 16, 132, 42);
        clickNavigation.SetBounds(491, 16, 116, 42);
        macroNavigation.Click += (_, _) => Guard(() => SelectWorkspace(false));
        guideNavigation.Click += (_, _) => Guard(() => SelectWorkspace(true));
        header.Controls.Add(macroNavigation);
        header.Controls.Add(guideNavigation);
        clickNavigation.Click += (_, _) => Guard(() => SelectWorkspace(false, showClicks: true));
        header.Controls.Add(clickNavigation);
        layout.Controls.Add(header, 0, 0);

        var workspace = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = Padding.Empty };
        macroWorkspace.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 312));
        macroWorkspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        macroWorkspace.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        workspace.Controls.Add(macroWorkspace);
        workspace.Controls.Add(guideWorkspace);
        workspace.Controls.Add(BuildClickWorkspace());
        layout.Controls.Add(workspace, 0, 1);

        var sidebar = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = new Padding(0, 0, 20, 12) };
        var settings = new SectionPanel { Dock = DockStyle.Top, Height = 326, Padding = new Padding(20) };
        settings.Controls.Add(new Label { Text = "执行设置", AutoSize = true, Location = new Point(20, 18), Font = new Font(Font, FontStyle.Bold) });
        void Field(string label, Control control, int y)
        {
            settings.Controls.Add(new Label { Text = label, AutoSize = true, Location = new Point(20, y), BackColor = Color.Transparent });
            control.Location = new Point(20, y + 25); control.Width = 208;
            control.Font = new Font("Consolas", 13);
            control.ForeColor = Ink;
            control.BackColor = Color.FromArgb(246, 251, 255);
            settings.Controls.Add(control);
        }
        Field("总时长", total, 58); Field("收轴剩余", end, 140); Field("次数上限", count, 222);
        BuildEndControls(settings);
        var settingsPage=new TabPage("执行设置") {AutoScroll=true};
        settingsPage.Controls.Add(settings);
        sharedNotes = BuildNotesControls();
        recordingNotesPage.Controls.Add(sharedNotes);
        recordingTabs.TabPages.Add(settingsPage);recordingTabs.TabPages.Add(recordingNotesPage);
        sidebar.Controls.Add(recordingTabs);
        macroWorkspace.Controls.Add(sidebar, 0, 0);

        var editor = new SectionPanel { Dock = DockStyle.Fill, Padding = new Padding(1), Margin = new Padding(0, 0, 0, 12) };
        var caption = new SectionPanel { Dock = DockStyle.Top, Height = 52 };
        caption.Controls.Add(new Label { Text = "录制操作（只读）", AutoSize = true, Location = new Point(18, 15), BackColor = Color.Transparent, Font = new Font(Font, FontStyle.Bold) });
        var tools = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, Padding = new Padding(0,5,6,0) };
        hideMoves.CheckedChanged += (_, _) => FilterRecordedEvents();
        tools.Controls.Add(eventCount);
        tools.Controls.Add(hideMoves);
        AddButton(tools, "定位零点", LocateBattleStart);
        AddButton(tools, "检查回放", CheckPlayback);
        caption.Controls.Add(tools);
        StyleGrid();
        editor.Controls.Add(BuildAxisTabs()); editor.Controls.Add(caption);
        macroWorkspace.Controls.Add(editor, 1, 0);

        var guideColumns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = Color.Transparent };
        guideColumns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        guideColumns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));
        guideColumns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 26));
        guideColumns.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        void AddGuideSection(string heading, Control content, int column)
        {
            var card = new SectionPanel { Dock = DockStyle.Fill, Padding = new Padding(10), Margin = new Padding(column == 0 ? 0 : 8, 0, 0, 12) };
            card.Controls.Add(content);
            card.Controls.Add(new Label { Text = heading, Dock = DockStyle.Top, Height = 36, Font = new Font(Font, FontStyle.Bold) });
            guideColumns.Controls.Add(card, column, 0);
        }
        var guideTextPage = new TabPage("轴文本") { Padding = new Padding(3) };
        guideTextPage.Controls.Add(BuildGuideControls());
        guideTabs.TabPages.Add(guideTextPage);
        guideTabs.TabPages.Add(guideNotesPage);
        AddGuideSection("轴文本与记录", guideTabs, 0);
        AddGuideSection("显示与按键设置", BuildGuideSettings(), 1);
        AddGuideSection("名字映射", BuildStudentAliasControls(), 2);
        guideWorkspace.Controls.Add(guideColumns);

        var footerColor = Color.FromArgb(247, 251, 255);
        status.Margin = Padding.Empty; status.AutoEllipsis = true; status.Dock = DockStyle.Fill;
        status.BackColor = footerColor; status.Padding = new Padding(12, 0, 12, 0); status.TextAlign = ContentAlignment.MiddleLeft;
        statusHost.Dock = DockStyle.Fill;
        statusHost.BackColor = footerColor;
        statusHost.Controls.Add(status);
        layout.Controls.Add(statusHost, 0, 2);
        Controls.Add(layout);
        ResizeEnd += (_, _) =>
        {
            if (!resizing) return;
            resizing = false;
            DoubleBuffered = true;
            ResumeLayout(performLayout: true);
            RefreshBackdrop();
        };
        ClientSizeChanged += (_, _) => { if (!resizing) RefreshBackdrop(); };
        Disposed += (_, _) => { DisposeBackdrop(); artwork.Dispose(); appBadge.Image?.Dispose(); Icon?.Dispose(); };
        ResumeLayout();
    }

    private void StyleGrid()
    {
        grid.BorderStyle = BorderStyle.None;
        grid.BackgroundColor = Color.FromArgb(239, 248, 253);
        grid.GridColor = Color.FromArgb(218, 233, 243);
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle { BackColor = Color.FromArgb(224, 243, 252), ForeColor = Ink, Font = new Font(Font, FontStyle.Bold), Padding = new Padding(6, 8, 6, 8), SelectionBackColor = Color.FromArgb(224, 243, 252), SelectionForeColor = Ink };
        grid.DefaultCellStyle = new DataGridViewCellStyle { BackColor = Color.FromArgb(250, 253, 255), ForeColor = Ink, SelectionBackColor = Color.FromArgb(183, 231, 250), SelectionForeColor = Color.FromArgb(24, 67, 95), Padding = new Padding(5, 7, 5, 7), Font = new Font("Consolas", 11) };
        grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(236, 247, 253);
        grid.RowHeadersDefaultCellStyle.BackColor = Color.FromArgb(229, 243, 251);
        grid.RowHeadersDefaultCellStyle.SelectionBackColor = Color.FromArgb(183, 231, 250);
        grid.RowHeadersWidth = 30;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.RowHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
    }

    private bool resizing;
    private bool sizingLoop;

    private void BeginInteractiveResize()
    {
        if (!sizingLoop || resizing) return;
        resizing = true;
        DoubleBuffered = false;
        SuspendLayout();
    }

    private void RefreshBackdrop()
    {
        if (backdrop?.Size == ClientSize) return;
        DisposeBackdrop();
        InvalidateWallpaper(this);
    }

    private static void InvalidateWallpaper(Control control)
    {
        control.Invalidate();
        foreach (Control child in control.Controls)
            if (child.Visible && child.BackColor.A < 255) InvalidateWallpaper(child);
    }

    private void DisposeBackdrop()
    {
        if (backdropDc != 0)
        {
            if (backdropPrevious != 0 && backdropPrevious != -1) SelectObject(backdropDc, backdropPrevious);
            DeleteDC(backdropDc);
            backdropDc = 0;
        }
        if (backdropHandle != 0)
        {
            DeleteObject(backdropHandle);
            backdropHandle = 0;
        }
        backdrop?.Dispose();
        backdrop = null;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (artwork == null || ClientSize.Width <= 0 || ClientSize.Height <= 0) { base.OnPaintBackground(e); return; }
        if (backdrop == null)
        {
            backdrop = new Bitmap(ClientSize.Width, ClientSize.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(backdrop))
            {
                g.Clear(BackColor);
                g.InterpolationMode = InterpolationMode.Bilinear;
                float scale = Math.Max(ClientSize.Width / (float)artwork.Width, ClientSize.Height / (float)artwork.Height);
                float width = artwork.Width * scale, height = artwork.Height * scale;
                g.DrawImage(artwork, (ClientSize.Width - width) / 2, (ClientSize.Height - height) / 2, width, height);
            }
            backdropDc = CreateCompatibleDC(0);
            if (backdropDc != 0)
            {
                backdropHandle = backdrop.GetHbitmap();
                backdropPrevious = SelectObject(backdropDc, backdropHandle);
            }
        }
        var exposed = Rectangle.Intersect(e.ClipRectangle, ClientRectangle);
        var covered = Rectangle.Intersect(exposed, new Rectangle(Point.Empty, backdrop.Size));
        if (covered != exposed)
        {
            using var fill = new SolidBrush(BackColor);
            if (covered.IsEmpty) e.Graphics.FillRectangle(fill, exposed);
            else
            {
                if (covered.Right < exposed.Right)
                    e.Graphics.FillRectangle(fill, Rectangle.FromLTRB(covered.Right, exposed.Top, exposed.Right, covered.Bottom));
                if (covered.Bottom < exposed.Bottom)
                    e.Graphics.FillRectangle(fill, Rectangle.FromLTRB(exposed.Left, covered.Bottom, exposed.Right, exposed.Bottom));
            }
        }
        if (covered.IsEmpty) return;
        // WinForms paints a transparent child in parent coordinates using a translation.
        using var transform = e.Graphics.Transform;
        var elements = transform.Elements;
        if (backdropDc != 0 && backdropPrevious != 0 && backdropPrevious != -1 &&
            elements[0] == 1 && elements[1] == 0 && elements[2] == 0 && elements[3] == 1 &&
            elements[4] == MathF.Truncate(elements[4]) && elements[5] == MathF.Truncate(elements[5]))
        {
            nint target = e.Graphics.GetHdc();
            try
            {
                if (BitBlt(target, covered.X + (int)elements[4], covered.Y + (int)elements[5],
                    covered.Width, covered.Height, backdropDc, covered.X, covered.Y, 0x00CC0020)) return;
            }
            finally { e.Graphics.ReleaseHdc(target); }
        }
        e.Graphics.DrawImage(backdrop, covered, covered, GraphicsUnit.Pixel);
    }

}

internal sealed class SectionPanel : Panel
{
    public SectionPanel() { DoubleBuffered = true; BackColor = Color.FromArgb(247, 251, 255); }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(Color.FromArgb(180, 210, 232, 245));
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }
}

internal sealed class BufferedLabel : Label
{
    public BufferedLabel()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
    }
}

internal sealed class AxisGrid : DataGridView
{
    public AxisGrid() { DoubleBuffered = true; }
}

internal sealed class AcademyButton : Button
{
    [DefaultValue(false)]
    public bool Primary { get; set; }
    private bool hovered, pressed;
    public AcademyButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; BackColor = Color.FromArgb(239, 249, 255);
        ForeColor = Color.FromArgb(43, 70, 94); Cursor = Cursors.Hand;
    }
    protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovered = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var color = Primary ? Color.FromArgb(91, 213, 251) : Color.FromArgb(239, 249, 255);
        if (hovered || pressed) color = Primary ? Color.FromArgb(41, 192, 242) : Color.FromArgb(211, 240, 254);
        using var brush = new SolidBrush(color);
        var borderColor = Focused ? Color.FromArgb(26, 122, 171) : Primary ? Color.FromArgb(35, 178, 226) : Color.FromArgb(177, 212, 232);
        using var pen = new Pen(borderColor, Focused ? 2 : 1);
        e.Graphics.FillRectangle(brush, ClientRectangle);
        e.Graphics.DrawRectangle(pen, 1, 1, Width-3, Height-3);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Enabled ? ForeColor : SystemColors.GrayText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}



