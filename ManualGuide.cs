using System.Runtime.InteropServices;

namespace BAAxis;

internal sealed class GuideOverlay : Form
{
    public GuideDisplayOptions Options { get; private set; }
    public int CurrentPage { get; private set; }
    public string[] Pages { get; }
    private Font textFont;
    private static readonly Color ClearColor = Color.FromArgb(1, 2, 3);
    public GuideOverlay(string text, GuideDisplayOptions options)
    {
        options.Validate();
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("请先填写要显示的轴文本。");
        Pages = options.ManualPageBreaks ? SplitManualPages(text) : Paginate(text, options.Pages);
        Options = options;
        textFont = new Font("Microsoft YaHei UI", options.FontSize);
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        MinimumSize = new Size(160, 100);
        Bounds = new Rectangle(options.X, options.Y, options.Width, options.Height);
        if (!Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(Bounds))) Location = Screen.PrimaryScreen!.WorkingArea.Location;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        ApplyAppearance();
    }
    public static string[] Paginate(string text, int count)
    {
        if (count is < 1 or > 4) throw new ArgumentException("页数须为 1–4。");
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Where(line=>line.Trim()!=PageSeparator).ToArray();
        var pages = new string[count];
        int offset = 0;
        for (int i = 0; i < count; i++)
        {
            int length = lines.Length / count + (i < lines.Length % count ? 1 : 0);
            pages[i] = string.Join("\n", lines.Skip(offset).Take(length));
            offset += length;
        }
        return pages;
    }
    public const string PageSeparator = "---分页---";
    public static string[] SplitManualPages(string text)
    {
        var pages = new List<string>();
        var lines = new List<string>();
        foreach (string line in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            if (line.Trim() == PageSeparator)
            {
                pages.Add(string.Join("\n", lines));
                lines.Clear();
            }
            else lines.Add(line);
        }
        pages.Add(string.Join("\n", lines));
        if (pages.Count > 4) throw new ArgumentException("最多支持 4 页，请减少分页线。");
        if (pages.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException("分页线两侧需要有轴文本，请删除空白页或多余分页线。");
        return pages.ToArray();
    }
    public void GoToPage(int index)
    {
        CurrentPage = Math.Clamp(index, 0, Pages.Length - 1);
        Text = $"轴文本 · {CurrentPage + 1}/{Pages.Length}";
        Invalidate();
    }
    public void ToggleLock()
    {
        if (!Options.Locked) ValidatePageFit();
        Options = Options with { Locked = !Options.Locked };
        ApplyAppearance();
    }
    private void ApplyAppearance()
    {
        FormBorderStyle = FormBorderStyle.None;
        BackColor = Options.Background || !Options.Locked ? Color.FromArgb(28, 48, 65) : ClearColor;
        TransparencyKey = Options.Background || !Options.Locked ? Color.Empty : ClearColor;
        Opacity = Options.OpacityPercent / 100.0;
        if (IsHandleCreated) RecreateHandle();
        GoToPage(CurrentPage);
    }
    public GuideDisplayOptions SnapshotOptions() => Options with { X = Left, Y = Top, Width = Width, Height = Height };
    private void ValidatePageFit()
    {
        for (int i = 0; i < Pages.Length; i++)
        {
            var measured = TextRenderer.MeasureText(Pages[i], textFont, new Size(Math.Max(1, ClientSize.Width - 24), int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl);
            if (measured.Height > ClientSize.Height - 24)
                throw new ArgumentException($"第 {i + 1} 页文字超出窗口，请增加窗口大小、缩小字号或增加页数。");
        }
    }
    protected override bool ShowWithoutActivation => true;
    internal int HitTest(Point point)
    {
        if (Options.Locked) return -1;
        const int edge = 10;
        bool left = point.X < edge, right = point.X >= ClientSize.Width - edge;
        bool top = point.Y < edge, bottom = point.Y >= ClientSize.Height - edge;
        if (top) return left ? 13 : right ? 14 : 12;
        if (bottom) return left ? 16 : right ? 17 : 15;
        if (left) return 10;
        if (right) return 11;
        return 2;
    }
    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x0084 && Options != null)
        {
            long value = (long)message.LParam;
            var screen = new Point((short)(value & 0xFFFF), (short)((value >> 16) & 0xFFFF));
            message.Result = HitTest(PointToClient(screen));
            return;
        }
        base.WndProc(ref message);
    }
    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x08000000 | 0x80;
            if (Options?.Locked ?? true) p.ExStyle |= 0x20 | 0x80000;
            return p;
        }
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (!Options.Locked)
        {
            using var pen = new Pen(Color.FromArgb(110, 220, 255), 2) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
            e.Graphics.DrawRectangle(pen, 1, 1, ClientSize.Width - 3, ClientSize.Height - 3);
        }
        var color = Color.FromArgb(Options.TextColor);
        if (color.ToArgb() == ClearColor.ToArgb()) color = Color.White;
        TextRenderer.DrawText(e.Graphics, Pages[CurrentPage], textFont,
            Rectangle.Inflate(ClientRectangle, -12, -12), color,
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) textFont.Dispose();
        base.Dispose(disposing);
    }
}

internal sealed partial class MainForm
{
    private readonly TextBox guideText = new() { Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, Dock = DockStyle.Fill };
    private GuideOverlay? guideOverlay;
    private readonly ComboBox guidePagingMode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 116 };
    private readonly List<int> guideHotkeyIds = [];
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint window, int id);
    private Control BuildGuideControls()
    {
        var page = new Panel { Dock = DockStyle.Fill };
        guideText.PlaceholderText = "每行填写操作，可粘贴全部轴文本。";
        var pagination = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 70 };
        guidePagingMode.Items.AddRange(["按行平均", "按分页线"]);
        guidePagingMode.SelectedIndex=0;
        pagination.Controls.Add(guidePagingMode);
        var insertBreak = new Button { Text = "插入分页线", AutoSize = true };
        insertBreak.Click += (_, _) => Guard(InsertGuidePageBreak);
        pagination.Controls.Add(insertBreak);
        pagination.Controls.Add(new Label { Text = "分页线所在位置决定下一页从哪开始。", AutoSize = true });
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 120 };
        void Button(string text, Action action)
        {
            var button = new Button { Text = text, AutoSize = true };
            button.Click += (_, _) => Guard(action);
            bar.Controls.Add(button);
        }
        Button("显示轴", StartGuide);
        Button("关闭显示", StopGuide);
        Button("显示与按键设置", EditGuideSettings);
        Button("锁定 / 解锁", () => guideOverlay?.ToggleLock());
        bar.Controls.Add(new Label { Text = "解锁后拖动文字区移动，拖边缘或四角缩放。\nCtrl+Alt+L 锁定穿透；F10/F11 切页。", AutoSize = true });
        page.Controls.Add(guideText); page.Controls.Add(bar); page.Controls.Add(pagination);
        return page;
    }
    private void InsertGuidePageBreak()
    {
        Idle();
        int count = guideText.Lines.Count(line => line.Trim() == GuideOverlay.PageSeparator);
        if (count >= 3) throw new ArgumentException("最多支持 4 页，已存在 3 条分页线。");
        int position = guideText.SelectionStart;
        string prefix = position > 0 && guideText.Text[position - 1] != '\n' ? "\r\n" : "";
        guideText.SelectionLength = 0;
        guideText.SelectedText = prefix + GuideOverlay.PageSeparator + "\r\n";
        guidePagingMode.SelectedIndex = 1;
        guideText.Focus();
    }
    private void RegisterGuideKeys(GuideDisplayOptions options)
    {
        try
        {
            for (int i = 0; i < options.Hotkeys.Length; i++)
            {
                int value = options.Hotkeys[i];
                if (value == 0) continue;
                var keys = (Keys)value;
                uint modifiers = 0x4000;
                if (keys.HasFlag(Keys.Alt)) modifiers |= 1;
                if (keys.HasFlag(Keys.Control)) modifiers |= 2;
                if (keys.HasFlag(Keys.Shift)) modifiers |= 4;
                int id = 0x5100 + i;
                if (!RegisterHotKey(Handle, id, modifiers, (uint)(keys & Keys.KeyCode)))
                    throw new ArgumentException($"无法绑定 {keys}，可能已被其他软件占用。请更换快捷键。");
                guideHotkeyIds.Add(id);
            }
        }
        catch { UnregisterGuideKeys(); throw; }
    }
    private void UnregisterGuideKeys()
    {
        foreach (int id in guideHotkeyIds) UnregisterHotKey(Handle, id);
        guideHotkeyIds.Clear();
    }
    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x0312 && guideOverlay != null)
        {
            int action = (int)message.WParam - 0x5100;
            if (action == 0) guideOverlay.GoToPage((guideOverlay.CurrentPage + 1) % guideOverlay.Pages.Length);
            else if (action == 1) guideOverlay.GoToPage((guideOverlay.CurrentPage + guideOverlay.Pages.Length - 1) % guideOverlay.Pages.Length);
            else if (action is >= 2 and <= 5) guideOverlay.GoToPage(action - 2);
            else if (action == 6) Guard(() => guideOverlay.ToggleLock());
            return;
        }
        base.WndProc(ref message);
    }
    private void StartGuide()
    {
        Idle(); ReadFields();
        var window = new GuideOverlay(guideText.Text, document.GuideDisplay with { Locked = false });
        try { RegisterGuideKeys(document.GuideDisplay); }
        catch { window.Dispose(); throw; }
        guideOverlay = window;
        window.FormClosed += (_, _) => { if (guideOverlay == window) StopGuide(); };
        SetEditorsReadOnly(true);
        window.Show();
        status.Text = "轴文本已显示，使用自定义快捷键切页。";
    }
    private void StopGuide()
    {
        if (guideOverlay == null) return;
        var window = guideOverlay;
        document.GuideDisplay = window.SnapshotOptions();
        guideOverlay = null;
        UnregisterGuideKeys();
        window.Close(); window.Dispose();
        SetEditorsReadOnly(false);
        status.Text = "已关闭轴文本显示";
    }
}

