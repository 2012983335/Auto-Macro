using System.Runtime.InteropServices;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace BAAxis;

internal sealed class GuideOverlay : Form
{
    public GuideDisplayOptions Options { get; private set; }
    public int CurrentPage { get; private set; }
    public string[] Pages { get; private set; }
    public AutoGuideSession? Session { get; }
    public bool RecognitionOccluded => Bounds.IntersectsWith(new Rectangle(72,42,210,100)) ||
        Bounds.IntersectsWith(new Rectangle(1160,875,560,120)) || Bounds.IntersectsWith(RestartDetection.Region);
    private Font textFont = null!;
    private Font[] guideFonts = [];
    private int[,] rowHeights = new int[0, 0];
    private bool wrapGuide;
    private bool Compact => Options.FontSize is >= 12 and <= 15;
    private const int GuidePadding = 12, DividerHeight = 24, RowGap = 3;
    private const TextFormatFlags CompactTextFlags = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl |
        TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping;
    private static readonly Color ClearColor = Color.FromArgb(1, 2, 3);
    public GuideOverlay(string text, GuideDisplayOptions options,AutoGuideSession? session=null,IEnumerable<StudentAlias>? aliases=null)
    {
        options.Validate();
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("请先填写要显示的轴文本。");
        if(options.AutoAdvance) Session=session??new AutoGuideSession(text,aliases);
        Pages = options.AutoAdvance ? [text] : options.ManualPageBreaks ? SplitManualPages(text) : Paginate(text, options.Pages);
        Options = options;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Bounds = new Rectangle(options.X, options.Y, options.Width, options.Height);
        if (!Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(Bounds))) Location = Screen.PrimaryScreen!.WorkingArea.Location;
        SetGuideFonts();
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        ApplyAppearance();
    }
    private void SetGuideFonts()
    {
        textFont?.Dispose();
        foreach (var font in guideFonts) font.Dispose();
        textFont = new Font("Microsoft YaHei UI", Options.FontSize);
        if (Session == null) { MinimumSize = new Size(160, 100); return; }
        guideFonts = [
            new Font(textFont.FontFamily, Compact ? Options.FontSize : Math.Max(8, Options.FontSize * .7f)),
            new Font(textFont.FontFamily, Compact ? Options.FontSize + 2 : Options.FontSize * 1.5f, FontStyle.Bold),
            new Font(textFont.FontFamily, Compact ? Options.FontSize : Math.Max(8, Options.FontSize * .8f))
        ];
        int end = Session.DisplayLines.Length;
        string[] lines = [.. Session.DisplayLines, "本轴完成"];
        int workWidth = Screen.FromRectangle(Bounds).WorkingArea.Width;
        int minimumWidth = 160;
        using var graphics = CreateGraphics();
        using var noWrap = new StringFormat { FormatFlags = StringFormatFlags.NoWrap };
        using var wrap = new StringFormat();
        var measured = new Dictionary<string, SizeF>(StringComparer.Ordinal);
        using var largest = AtPixelSize(guideFonts[1], graphics);
        foreach (string line in lines)
        {
            if (!measured.TryGetValue(line, out var size))
                measured[line] = size = graphics.MeasureString(line, largest, SizeF.Empty, noWrap);
            minimumWidth = Math.Max(minimumWidth, (int)Math.Ceiling(size.Width) + 2 * GuidePadding + 12);
            if (minimumWidth > workWidth) break;
        }
        wrapGuide = minimumWidth > workWidth;
        minimumWidth = Math.Min(minimumWidth, workWidth);
        rowHeights = new int[3, end + 1];
        for (int style = 0; style < guideFonts.Length; style++)
        {
            using var font = AtPixelSize(guideFonts[style], graphics);
            measured.Clear();
            for (int i = 0; i <= end; i++)
            {
                int height = (int)Math.Ceiling(font.GetHeight(graphics)) + 8;
                if (wrapGuide)
                {
                    if (!measured.TryGetValue(lines[i], out var size))
                        measured[lines[i]] = size = graphics.MeasureString(lines[i], font, minimumWidth - 2 * GuidePadding - 4, wrap);
                    height = Math.Max(height, (int)Math.Ceiling(size.Height) + 8);
                }
                rowHeights[style, i] = height;
            }
        }
        int minimumHeight = 100;
        for (int i = 0; i <= end; i++)
            minimumHeight = Math.Max(minimumHeight, 2 * GuidePadding + 4 * RowGap +
                Enumerable.Range(0, 5).Sum(line => GuideRowHeight(line, i + line - 1) +
                    (Session.TransitionBefore(i + line - 1) ? DividerHeight : 0)));
        MinimumSize = new Size(minimumWidth, minimumHeight);
        if (Width < minimumWidth || Height < minimumHeight)
            Size = new Size(Math.Max(Width, minimumWidth), Math.Max(Height, minimumHeight));
    }

    internal void UpdateDisplay(string text, GuideDisplayOptions options)
    {
        var pages = Session != null ? Pages : options.ManualPageBreaks ? SplitManualPages(text) : Paginate(text, options.Pages);
        bool fontChanged = Options.FontSize != options.FontSize;
        Options = options;
        Pages = pages;
        if (fontChanged) SetGuideFonts();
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
    public const string TransitionSeparator = "──── 转场 ────";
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
        Opacity = Options.Locked ? Options.OpacityPercent / 100.0 : 1;
        if (IsHandleCreated)
        {
            const int extendedStyle = -20, transparent = 0x20, layered = 0x80000;
            int style = GetWindowLong(Handle, extendedStyle);
            int updated = Options.Locked ? style | transparent | layered : style & ~(transparent | layered);
            if (style != updated) SetWindowLong(Handle, extendedStyle, updated);
            if (Options.Locked && (style & layered) == 0)
                SetLayeredWindowAttributes(Handle, 0, 255, 2);
        }
        GoToPage(CurrentPage);
    }
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(nint window, int index, int style);
    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (Options.Locked && Options.Background && Options.OpacityPercent == 100)
            SetLayeredWindowAttributes(Handle, 0, 255, 2);
    }
    public GuideDisplayOptions SnapshotOptions() => Options with { X = Left, Y = Top, Width = Width, Height = Height };
    private void ValidatePageFit()
    {
        if(Session!=null)
        {
            return;
        }
        for (int i = 0; i < Pages.Length; i++)
        {
            int padding = Compact ? 28 : 24;
            var measured = TextRenderer.MeasureText(Pages[i], textFont, new Size(Math.Max(1, ClientSize.Width - padding), int.MaxValue),
                Compact ? CompactTextFlags : TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl);
            if (measured.Height > ClientSize.Height - padding)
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
        if (message.Msg == 0x0214 && dragPreview == null)
            CaptureResizePreview();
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
        if (dragPreview != null)
        {
            e.Graphics.DrawImageUnscaled(dragPreview, 0, 0);
            if (Session != null)
                PaintGuide(e.Graphics, ClientRectangle, dragDisplayRow, drawText: false);
        }
        else
            PaintGuide(e.Graphics, ClientRectangle, Session?.DisplayRow ?? 0);
        if (!Options.Locked)
        {
            using var pen = new Pen(Color.FromArgb(110, 220, 255), 2) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
            e.Graphics.DrawRectangle(pen, 1, 1, ClientSize.Width - 3, ClientSize.Height - 3);
        }
    }
    private void PaintGuide(Graphics graphics, Rectangle client, int displayRow, bool drawText = true, bool drawDividers = true)
    {
        var color = Color.FromArgb(Options.TextColor);
        if (color.ToArgb() == ClearColor.ToArgb()) color = Color.White;
        var bounds = Rectangle.Inflate(client, -GuidePadding, -GuidePadding);
        if (Session == null)
        {
            DrawOutlinedText(graphics, Pages[CurrentPage], textFont, bounds, color, Options.TextOutline, compact: Compact);
            return;
        }
        int top = bounds.Top;
        for (int line = 0; line < 5; line++)
        {
            int index = displayRow + line - 1;
            if (Session.TransitionBefore(index))
            {
                if (drawDividers) DrawTransition(graphics, new Rectangle(bounds.X, top, bounds.Width, DividerHeight), color);
                top += DividerHeight;
            }
            int height = GuideRowHeight(line, index);
            if (drawText)
                DrawOutlinedText(graphics, GuideLine(line, displayRow), guideFonts[Math.Min(line, 2)], new Rectangle(bounds.X, top, bounds.Width, height),
                    color, Options.TextOutline, compact: Compact, singleLine: !wrapGuide);
            top += height + RowGap;
        }
    }

    private int GuideRowHeight(int line, int index)
    {
        int style = Math.Min(line, 2);
        return index >= 0 && index < rowHeights.GetLength(1) ? rowHeights[style, index] : guideFonts[style].Height + 8;
    }

    internal bool TransitionBeforeLine(int line) => Session?.TransitionBefore(Session.DisplayRow + line - 1) == true;

    private void DrawTransition(Graphics graphics, Rectangle bounds, Color color)
    {
        using var font = new Font(textFont.FontFamily, 11, FontStyle.Bold);
        using var pen = new Pen(color);
        int middle = bounds.Top + bounds.Height / 2;
        int width = TextRenderer.MeasureText("转场", font).Width + 8;
        int label = bounds.Left + (bounds.Width - width) / 2;
        graphics.DrawLine(pen, bounds.Left + 2, middle, label - 3, middle);
        graphics.DrawLine(pen, label + width + 3, middle, bounds.Right - 2, middle);
        DrawOutlinedText(graphics, "转场", font, new Rectangle(label, bounds.Top, width, bounds.Height), color, Options.TextOutline, compact: true);
    }
    internal string GuideLine(int line) => GuideLine(line, Session?.DisplayRow ?? 0);

    private string GuideLine(int line, int displayRow)
    {
        if(Session==null) return "";
        int index=displayRow+line-1;
        if(index>=0 && index<Session.DisplayLines.Length) return Session.DisplayLines[index];
        return line==1 && index>=Session.DisplayLines.Length?"本轴完成":"";
    }
    private static Font AtPixelSize(Font font, Graphics graphics) =>
        new(font.FontFamily, Math.Max(1, (float)Math.Round(font.SizeInPoints * graphics.DpiY / 72f)), font.Style, GraphicsUnit.Pixel);

    internal static void DrawOutlinedText(Graphics graphics,string text,Font font,Rectangle bounds,Color color,bool outlined=true,bool compact=false,bool singleLine=false)
    {
        if(string.IsNullOrEmpty(text) || bounds.Width<=4 || bounds.Height<=4) return;
        using var format=new StringFormat {Trimming=StringTrimming.EllipsisCharacter,
            FormatFlags=singleLine?StringFormatFlags.NoWrap:StringFormatFlags.LineLimit};
        var layout=Rectangle.Inflate(bounds,-2,-2);
        float pixels=Math.Max(1,(float)Math.Round(font.SizeInPoints*graphics.DpiY/72f));
        using var pixelFont=AtPixelSize(font, graphics);
        var state=graphics.Save();
        try
        {
            graphics.SetClip(bounds,CombineMode.Intersect);
            graphics.TextRenderingHint=TextRenderingHint.SingleBitPerPixelGridFit;
            graphics.PixelOffsetMode=PixelOffsetMode.None;
            if(outlined)
            {
                int thickness=compact?1:Math.Clamp((int)Math.Round(pixels/24f),1,3);
                using var black=new SolidBrush(Color.Black);
                for(int y=-thickness;y<=thickness;y++) for(int x=-thickness;x<=thickness;x++)
                {
                    if(x==0 && y==0 || compact && x!=0 && y!=0) continue;
                    var offset=layout;offset.Offset(x,y);
                    graphics.DrawString(text,pixelFont,black,offset,format);
                }
            }
            using var fill=new SolidBrush(color);
            graphics.DrawString(text,pixelFont,fill,layout,format);
        }
        finally {graphics.Restore(state);}
    }
    private Bitmap? dragPreview;
    private int dragDisplayRow;
    private void CaptureResizePreview()
    {
        Size previewSize = Session == null ? ClientSize : MinimumSize;
        dragPreview = new Bitmap(previewSize.Width, previewSize.Height);
        dragPreview.SetResolution(DeviceDpi, DeviceDpi);
        using var graphics = Graphics.FromImage(dragPreview);
        dragDisplayRow = Session?.DisplayRow ?? 0;
        PaintGuide(graphics, new Rectangle(Point.Empty, previewSize), dragDisplayRow, drawDividers: false);
    }
    protected override void OnResizeEnd(EventArgs e)
    {
        base.OnResizeEnd(e);
        if (dragPreview == null) return;
        dragPreview?.Dispose();
        dragPreview = null;
        Invalidate();
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            dragPreview?.Dispose();
            foreach (var font in guideFonts) font.Dispose();
            textFont?.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed partial class MainForm
{
    private readonly TextBox guideText = new() { Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, Dock = DockStyle.Fill };
    private GuideOverlay? guideOverlay;
    private GuideVision? guideVision;
    private bool guideStarting;
    private bool guideStartCancelled;
    private readonly Button showGuideButton = new() { Text = "显示轴", AutoSize = true };
    private readonly ComboBox guidePagingMode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 116 };
    private readonly ComboBox guideDisplayMode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 116 };
    private bool bindingGuideMode;
    private readonly List<int> guideHotkeyIds = [];
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(nint window, int id);
    private Control BuildGuideControls()
    {
        var page = new Panel { Dock = DockStyle.Fill };
        guideText.PlaceholderText = "格式：10c 学生名 学生名，支持全名、别名及 *次数。";
        var pagination = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 0, 0, 6) };
        guideDisplayMode.Items.AddRange(["全部显示","自动消失"]);
        guideDisplayMode.SelectedIndex=0;
        guideDisplayMode.SelectedIndexChanged+=(_,_)=>Guard(ChangeGuideMode);
        pagination.Controls.Add(guideDisplayMode);
        guidePagingMode.Items.AddRange(["按行平均", "按分页线"]);
        guidePagingMode.SelectedIndex=0;
        guidePagingMode.SelectedIndexChanged += (_, _) => UpdateGuideSettingsAvailability();
        pagination.Controls.Add(guidePagingMode);
        var insertBreak = new Button { Text = "插入分页线", AutoSize = true };
        insertBreak.Click += (_, _) => Guard(InsertGuidePageBreak);
        guideDisplayMode.SelectedIndexChanged += (_, _) => insertBreak.Text = guideDisplayMode.SelectedIndex == 1 ? "插入转场" : "插入分页线";
        pagination.Controls.Add(insertBreak);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, 6, 0, 0) };
        void Button(string text, Action action)
        {
            var button = new Button { Text = text, AutoSize = true };
            button.Click += (_, _) => Guard(action);
            bar.Controls.Add(button);
        }
        showGuideButton.Click += async (_, _) => await ShowGuideAsync();
        bar.Controls.Add(showGuideButton);
        var check = new Button { Text = "检查轴文本", AutoSize = true };
        check.Click += async (_, _) =>
        {
            check.Enabled = false;
            try
            {
                string script = guideText.Text;
                var aliases = ReadStudentAliases();
                status.Text = "正在检查轴文本…";
                var parsed = await Task.Run(() => new AutoGuideSession(script, aliases));
                if (!IsDisposed) status.Text = $"已识别 {parsed.Steps.Length} 步操作";
            }
            catch (Exception ex) { if (!IsDisposed) status.Text = ex.Message; }
            finally { if (!IsDisposed) check.Enabled = true; }
        };
        bar.Controls.Add(check);
        Button("关闭显示", StopGuide);
        Button("锁定 / 解锁", () => guideOverlay?.ToggleLock());
        page.Controls.Add(guideText); page.Controls.Add(bar); page.Controls.Add(pagination);
        return page;
    }
    private void ShowStudentNames()
    {
        using var dialog=new Form {Text="学生全名与别名",StartPosition=FormStartPosition.CenterParent,Size=new Size(800,600),Font=Font};
        var search=new TextBox {Dock=DockStyle.Top,PlaceholderText="搜索学生全名、别名或服装"};
        var list=new DataGridView {Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,
            AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,RowHeadersVisible=false};
        list.Columns.Add("Name","标准名字");list.Columns.Add("Aliases","可识别的名字与别名");
        list.Columns[0].FillWeight=25;list.Columns[1].FillWeight=75;
        void RefreshList()
        {
            string query=StudentNames.Normalize(search.Text);
            list.Rows.Clear();
            foreach(var student in StudentNames.Students)
                if(query.Length==0 || StudentNames.Normalize(student.Name).Contains(query) || student.Aliases.Any(alias=>StudentNames.Normalize(alias).Contains(query)))
                    list.Rows.Add(student.Name,string.Join("、",student.Aliases));
        }
        search.TextChanged+=(_,_)=>RefreshList();
        dialog.Controls.Add(list);dialog.Controls.Add(search);RefreshList();dialog.ShowDialog(this);
    }
    private void InsertGuidePageBreak()
    {
        Idle();
        bool transition = guideDisplayMode.SelectedIndex == 1;
        if (!transition && guideText.Lines.Count(line => line.Trim() == GuideOverlay.PageSeparator) >= 3)
            throw new ArgumentException("最多支持 4 页，已存在 3 条分页线。");
        int position = guideText.SelectionStart;
        // Insert between operations, even if the caret is inside the current line.
        if (position > 0 && guideText.Text[position - 1] != '\n')
        {
            int nextLine = guideText.Text.IndexOf('\n', position);
            position = nextLine < 0 ? guideText.TextLength : nextLine + 1;
        }
        string prefix = position > 0 && guideText.Text[position - 1] != '\n' ? "\r\n" : "";
        guideText.SelectionStart = position;
        guideText.SelectionLength = 0;
        guideText.SelectedText = prefix + (transition ? GuideOverlay.TransitionSeparator : GuideOverlay.PageSeparator) + "\r\n";
        if (!transition) guidePagingMode.SelectedIndex = 1;
        guideText.Focus();
    }
    private void ChangeGuideMode()
    {
        if(bindingGuideMode) return;
        if(recording || runner!=null || fileBusy)
        {
            bindingGuideMode=true;
            try {guideDisplayMode.SelectedIndex=document.GuideDisplay.AutoAdvance?1:0;}
            finally {bindingGuideMode=false;}
            throw new InvalidOperationException("请先结束录制、回放或文件读写，再切换显示模式。");
        }
        if (clickEngine.Enabled)
        {
            try { CheckActiveClickBindings(ReadGuideSettings(document.GuideDisplay)); }
            catch
            {
                bindingGuideMode = true;
                try { guideDisplayMode.SelectedIndex = document.GuideDisplay.AutoAdvance ? 1 : 0; }
                finally { bindingGuideMode = false; }
                throw;
            }
        }
        bool showing=guideOverlay!=null;
        StopGuide();
        document.GuideDisplay=document.GuideDisplay with {AutoAdvance=guideDisplayMode.SelectedIndex==1};
        guidePagingMode.Enabled=guideDisplayMode.SelectedIndex==0;
        UpdateGuideSettingsAvailability();
        if(showing) StartGuide();
    }
    private string RegisterGuideKeys(GuideDisplayOptions options)
    {
        var unavailable = new List<Keys>();
        try
        {
            int[] hotkeys = options.Hotkeys;
            for (int i = 0; i < hotkeys.Length; i++)
            {
                int value = hotkeys[i];
                if (!options.UsesHotkey(i) || value == 0 || (i == 7 && value == (int)Keys.F9)) continue;
                var keys = (Keys)value;
                uint modifiers = 0x4000;
                if (keys.HasFlag(Keys.Alt)) modifiers |= 1;
                if (keys.HasFlag(Keys.Control)) modifiers |= 2;
                if (keys.HasFlag(Keys.Shift)) modifiers |= 4;
                int id = 0x5100 + i;
                if (RegisterHotKey(Handle, id, modifiers, (uint)(keys & Keys.KeyCode)))
                    guideHotkeyIds.Add(id);
                else
                    unavailable.Add(keys);
            }
        }
        catch { UnregisterGuideKeys(); throw; }
        return unavailable.Count == 0 ? "" : $" · 快捷键未绑定：{string.Join("、", unavailable)}。可在显示设置中更换。";
    }
    private void UnregisterGuideKeys()
    {
        foreach (int id in guideHotkeyIds) UnregisterHotKey(Handle, id);
        guideHotkeyIds.Clear();
    }
    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x0231) sizingLoop = true; // WM_ENTERSIZEMOVE
        else if (message.Msg == 0x0214) BeginInteractiveResize(); // WM_SIZING
        else if (message.Msg == 0x0232) sizingLoop = false; // WM_EXITSIZEMOVE
        int action = (int)message.WParam - 0x5100;
        if (message.Msg == 0x0312 && guideOverlay != null && action is >= 0 and <= 7 && guideOverlay.Options.UsesHotkey(action))
        {
            if (action == 0) guideOverlay.GoToPage((guideOverlay.CurrentPage + 1) % guideOverlay.Pages.Length);
            else if (action == 1) guideOverlay.GoToPage((guideOverlay.CurrentPage + guideOverlay.Pages.Length - 1) % guideOverlay.Pages.Length);
            else if (action is >= 2 and <= 5) guideOverlay.GoToPage(action - 2);
            else if (action == 6) Guard(() => guideOverlay.ToggleLock());
            else if (action == 7) Guard(ResetGuideProgress);
            return;
        }
        base.WndProc(ref message);
    }
    private void ResetGuideProgress()
    {
        if (guideOverlay?.Session is not AutoGuideSession session) return;
        guideVision?.Reset();
        session.Reset();
        guideOverlay.Invalidate();
    }
    private void StartGuide() => StartGuide(null);
    private async Task ShowGuideAsync()
    {
        if (guideStarting) return;
        if (guideOverlay != null)
        {
            status.Text = "浮窗已显示";
            return;
        }
        try
        {
            Idle();
            var options = ReadGuideSettings(document.GuideDisplay);
            CheckActiveClickBindings(options);
            document.GuideDisplay = options;
            if (guideDisplayMode.SelectedIndex == 0) { StartGuide(); return; }
            string script = guideText.Text;
            var aliases = ReadStudentAliases();
            guideStarting = true;
            guideStartCancelled = false;
            SetEditorsReadOnly(true);
            showGuideButton.Enabled = false;
            showGuideButton.Text = "正在显示…";
            status.Text = "正在准备轴文本…";
            AutoGuideSession session;
            try { session = await Task.Run(() => new AutoGuideSession(script, aliases)); }
            finally
            {
                guideStarting = false;
                if (!IsDisposed)
                {
                    showGuideButton.Text = "显示轴";
                    showGuideButton.Enabled = true;
                    SetEditorsReadOnly(false);
                }
            }
            if (!IsDisposed && !Disposing && !guideStartCancelled) StartGuide(session);
        }
        catch (Exception ex) { if (!IsDisposed) status.Text = ex.Message; }
    }
    private void StartGuide(AutoGuideSession? session)
    {
        Idle(); ReadGuideAxisFields();
        CheckActiveClickBindings(document.GuideDisplay);
        var window = new GuideOverlay(guideText.Text, document.GuideDisplay,session,document.StudentAliases);
        string keyNotice;
        try { if(window.Session!=null) CheckScreen(); keyNotice = RegisterGuideKeys(document.GuideDisplay); }
        catch { window.Dispose(); throw; }
        guideOverlay = window;
        window.FormClosed += (_, _) => { if (guideOverlay == window) StopGuide(); };
        SetEditorsReadOnly(true);
        window.Show();
        if(window.Session!=null)
        {
            var vision=new GuideVision(document.GuideDisplay.HandSize,cast=>
            {
                if(IsDisposed || !IsHandleCreated) return;
                BeginInvoke(()=>
                {
                    if(guideVision==null || guideVision.Generation!=cast.Generation || guideOverlay!=window || window.Session.Complete) return;
                    Guard(()=>
                    {
                        if(!window.Session.Accepts(cast.Kind,cast.Slot))
                        {status.Text = "释放类型与当前轴操作不符"; return;}
                        window.Session.Confirm(cast.At,cast.Slot);
                    });
                });
            },message=>
            {
                if(!IsDisposed && IsHandleCreated) BeginInvoke(()=> {if(guideOverlay==window) status.Text = message;});
            });
            guideVision=vision;
        }
        status.Text = "轴文本已显示" + keyNotice;
    }
    private void StopGuide()
    {
        if (guideStarting)
        {
            guideStartCancelled = true;
            status.Text = "已取消显示轴";
        }
        if (guideOverlay == null) return;
        var window = guideOverlay;
        guideVision?.Dispose();guideVision=null;
        guideWasObscured = false;
        recorder.SetMouseCapture(clickEngine.Enabled);
        document.GuideDisplay = window.SnapshotOptions();
        guideOverlay = null;
        UnregisterGuideKeys();
        window.Close(); window.Dispose();
        SetEditorsReadOnly(false);
        status.Text = "已关闭轴文本显示";
    }
}

