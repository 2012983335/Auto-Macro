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
    public GuideDisplayOptions Guide { get; init; } = new() { Locked = false };
    public List<StudentAlias> Aliases { get; init; } = [];
}

internal sealed partial class MainForm
{
    private readonly string? preferencesPath;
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

    private void NewAxis()
    {
        Idle();
        var guide = ReadGuideSettings(document.GuideDisplay);
        var aliases = ReadStudentAliases(requireComplete: false);
        string currentTotal = total.Text, currentEnd = end.Text, wait = endWait.Text;
        int mode = endMode.SelectedIndex;
        document = new AxisDocument { GuideDisplay = guide, StudentAliases = aliases };
        filePath = null;
        Bind();
        total.Text = currentTotal;
        end.Text = currentEnd;
        endWait.Text = wait;
        endMode.SelectedIndex = mode;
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
        try { saved = JsonSerializer.Deserialize<WorkspacePreferences>(File.ReadAllText(preferencesPath)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return; }
        if (saved == null) return;

        if (saved.Guide != null)
        {
            try { saved.Guide.Validate(); document.GuideDisplay = saved.Guide; }
            catch (ArgumentException) { }
        }
        document.StudentAliases = saved.Aliases ?? [];
        Bind();
        total.Text = saved.Total;
        end.Text = saved.End;
        endWait.Text = saved.EndWait;
        endMode.SelectedIndex = Math.Clamp(saved.EndMode, 0, 1);
        count.Value = Math.Clamp(saved.Count, (int)count.Minimum, (int)count.Maximum);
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
            Guide = guide, Aliases = ReadStudentAliases(requireComplete: false)
        };
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(preferencesPath)!);
            string temporary = preferencesPath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(saved));
            File.Move(temporary, preferencesPath, overwrite: true);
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
