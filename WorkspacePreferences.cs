using System.Text.Json;

namespace BAAxis;

internal sealed record WorkspacePreferences
{
    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AutoMacro", "workspace.json");
    public bool GuideWorkspace { get; init; }
    public int RecordingTab { get; init; }
    public int GuideTab { get; init; }
    public Rectangle WindowBounds { get; init; }
    public bool Maximized { get; init; }
    public string Total { get; init; } = "03:00.000";
    public string End { get; init; } = "00:00.000";
    public string EndWait { get; init; } = "00:02.000";
    public int EndMode { get; init; }
    public int Count { get; init; } = 1;
    public bool GameOnly { get; init; }
    public GuideDisplayOptions Guide { get; init; } = new() { Locked = false };
    public List<StudentAlias> Aliases { get; init; } = [];
}

internal sealed partial class MainForm
{
    private readonly string? preferencesPath;
    private FileStamp? preferencesOnDisk;
    private readonly AcademyButton macroNavigation = new() { Text = "自动宏" };
    private readonly AcademyButton guideNavigation = new() { Text = "轴文本显示" };
    private readonly TableLayoutPanel macroWorkspace = new() { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Color.Transparent };
    private readonly Panel guideWorkspace = new() { Dock = DockStyle.Fill, BackColor = Color.Transparent, Visible = false };
    private readonly TabControl recordingTabs = new() { Dock = DockStyle.Fill };
    private readonly TabControl guideTabs = new() { Dock = DockStyle.Fill };
    private readonly TabPage recordingNotesPage = new("随轴记录");
    private readonly TabPage guideNotesPage = new("随轴记录");
    private Control sharedNotes = null!;
    private bool guideWorkspaceSelected;
    private readonly Panel statusHost = new() { Margin = Padding.Empty, Visible = false };
    private long statusUntil;
    private bool showMacroNotification;

    private async void NewAxis()
    {
        try
        {
            Idle();
            if (await CanReplaceAxisAsync()) CreateBlankAxis();
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }
    private void CreateBlankAxis()
    {
        var guide = ReadGuideSettings(document.GuideDisplay);
        var aliases = ReadStudentAliases(requireComplete: false);
        string currentTotal = total.Text, currentEnd = end.Text, wait = endWait.Text;
        int mode = endMode.SelectedIndex;
        document = new AxisDocument { GuideDisplay = guide, StudentAliases = aliases };
        filePath = null;
        axisOnDisk = null;
        Bind();
        total.Text = currentTotal;
        end.Text = currentEnd;
        endWait.Text = wait;
        endMode.SelectedIndex = mode;
        MarkAxisSaved();
        status.Text = "已新建空白轴";
    }

    private void SelectWorkspace(bool showGuide, bool showClicks = false)
    {
        if (showGuide != guideWorkspaceSelected && (recording || runner != null || fileBusy || guideStarting))
            throw new InvalidOperationException("请先结束录制、回放或文件读写。");
        if (!showGuide && guideOverlay != null) StopGuide();

        guideWorkspaceSelected = showGuide;
        var notesPage = showGuide ? guideNotesPage : recordingNotesPage;
        if (sharedNotes.Parent != notesPage) notesPage.Controls.Add(sharedNotes);
        macroWorkspace.Visible = !showGuide && !showClicks;
        guideWorkspace.Visible = showGuide;
        clickWorkspace.Visible = showClicks;
        clickNavigation.Primary = showClicks;
        clickNavigation.Invalidate();
        macroNavigation.Primary = !showGuide && !showClicks;
        guideNavigation.Primary = showGuide;
        macroNavigation.Invalidate();
        guideNavigation.Invalidate();
        showMacroNotification = false;
        status.Text = "";
        UpdateRecordingOverlay();
    }

    private void RestoreWorkspacePreferences()
    {
        SelectWorkspace(false);
        if (preferencesPath == null || !File.Exists(preferencesPath)) return;
        WorkspacePreferences? saved;
        try
        {
            using var file = File.OpenRead(preferencesPath);
            saved = JsonSerializer.Deserialize<WorkspacePreferences>(file);
            if (saved?.Guide != null && saved.Total != null && saved.End != null && saved.EndWait != null &&
                saved.Aliases?.TrueForAll(a => a?.From != null && a.To != null) == true)
                preferencesOnDisk = GetFileStamp(preferencesPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return; }
        if (saved == null) return;

        if (saved.Guide != null)
        {
            try { saved.Guide.Validate(); document.GuideDisplay = saved.Guide; }
            catch (ArgumentException) { preferencesOnDisk = null; }
        }
        document.StudentAliases = saved.Aliases?.FindAll(a => a != null && a.From != null && a.To != null) ?? [];
        Bind();
        total.Text = saved.Total ?? total.Text;
        end.Text = saved.End ?? end.Text;
        endWait.Text = saved.EndWait ?? endWait.Text;
        endMode.SelectedIndex = Math.Clamp(saved.EndMode, 0, 1);
        count.Value = Math.Clamp(saved.Count, (int)count.Minimum, (int)count.Maximum);
        gameOnly.Checked = saved.GameOnly;
        recordingTabs.SelectedIndex = Math.Clamp(saved.RecordingTab, 0, recordingTabs.TabCount - 1);
        guideTabs.SelectedIndex = Math.Clamp(saved.GuideTab, 0, guideTabs.TabCount - 1);
        if (saved.WindowBounds.Width >= MinimumSize.Width && saved.WindowBounds.Height >= MinimumSize.Height &&
            Screen.AllScreens.Any(screen => screen.WorkingArea.Contains(new Rectangle(saved.WindowBounds.Location, new Size(160, 40)))))
        {
            StartPosition = FormStartPosition.Manual;
            Bounds = saved.WindowBounds;
        }
        if (saved.Maximized) WindowState = FormWindowState.Maximized;
        SelectWorkspace(saved.GuideWorkspace);
    }

    private void SaveWorkspacePreferences()
    {
        if (preferencesPath == null) return;
        var guide = document.GuideDisplay;
        try { guide = ReadGuideSettings(guide); }
        catch (ArgumentException) { }
        var saved = new WorkspacePreferences
        {
            GuideWorkspace = guideWorkspaceSelected, RecordingTab = recordingTabs.SelectedIndex, GuideTab = guideTabs.SelectedIndex,
            WindowBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds,
            Maximized = WindowState == FormWindowState.Maximized,
            Total = total.Text, End = end.Text, EndWait = endWait.Text, EndMode = endMode.SelectedIndex, Count = (int)count.Value,
            GameOnly = gameOnly.Checked, Guide = guide, Aliases = ReadStudentAliases(requireComplete: false)
        };
        try
        {
            preferencesOnDisk = WriteLocalSettings(preferencesPath, saved, preferencesOnDisk);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void UpdateRecordingOverlay()
    {
        bool active = recording || runner != null;
        if (guideWorkspaceSelected || !(active || showMacroNotification) || !Visible)
        {
            if (overlay.Visible) overlay.Hide();
            return;
        }
        string message = runner == null ? status.Text : $"{status.Text}\n剩余 {runner.Remaining}";
        overlay.SetMessage(message, recording);
        if (!overlay.Visible) overlay.Show();
    }
}
