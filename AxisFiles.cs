using System.Text.Json;

namespace BAAxis;

internal sealed partial class MainForm
{
    private bool fileBusy;
    private bool axisDirty;
    private readonly record struct FileStamp(string Path, DateTime Modified, long Length);
    private FileStamp? axisOnDisk;

    private static FileStamp? GetFileStamp(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? new(path, file.LastWriteTimeUtc, file.Length) : null;
    }

    private void TrackAxisEdits()
    {
        foreach (var input in new[] { positionNotes, cardNotes, scoreNotes, guideText })
            input.TextChanged += (_, _) => MarkAxisChanged();
        foreach (var input in guideBindings.Append(total).Append(end).Append(endWait))
            input.TextChanged += (_, _) => MarkSettingsChanged();
        foreach (var choice in new[] { endMode, guidePagingMode, guideDisplayMode, guideHandSize })
            choice.SelectedIndexChanged += (_, _) => MarkSettingsChanged();
        foreach (var number in new[] { guidePages, guideFontSize, guideOpacity })
            number.ValueChanged += (_, _) => MarkSettingsChanged();
        guideBackground.CheckedChanged += (_, _) => MarkSettingsChanged();
        guideOutline.CheckedChanged += (_, _) => MarkSettingsChanged();
        guideColor.BackColorChanged += (_, _) => MarkSettingsChanged();
        MarkAxisSaved();
    }
    private void MarkSettingsChanged()
    {
        // Preferences alone do not require saving an empty, untitled document.
        if (filePath != null || document.Events.Count > 0 || guideText.TextLength > 0) MarkAxisChanged();
    }
    private void MarkAxisChanged()
    {
        if (axisDirty) return;
        axisDirty = true;
        Text = "* " + Text;
    }
    private void MarkAxisSaved()
    {
        axisDirty = false;
        Text = "Auto-宏 · " + (Path.GetFileName(filePath) ?? "未命名轴");
    }
    private DialogResult AskSaveChanges()
    {
        if (!axisDirty) return DialogResult.No;
        string name = Path.GetFileName(filePath) ?? "未命名轴";
        return MessageBox.Show(this, $"是否保存「{name}」的修改？\n选择“否”将放弃未保存的更改。", "Auto-宏",
            MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);
    }
    private async Task<bool> CanReplaceAxisAsync()
    {
        var answer = AskSaveChanges();
        return answer == DialogResult.No || answer == DialogResult.Yes && await SaveAsync();
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (!recording && runner == null && !fileBusy && !guideStarting && guideOverlay == null && !clickTransition &&
            !guideBindings.Any(binding => binding.Focused))
        {
            switch (keyData)
            {
                case Keys.Control | Keys.G when macroWorkspace.Visible:
                    jumpTime.Focus(); jumpTime.SelectAll(); return true;
                case Keys.Control | Keys.N: NewAxis(); return true;
                case Keys.Control | Keys.O: Open(); return true;
                case Keys.Control | Keys.S when clickSource.Focused:
                    Guard(() => { EnsureClickEditable(); SaveClickScript(); status.Text = "脚本已保存"; }); return true;
                case Keys.Control | Keys.S: Save(); return true;
                case Keys.Control | Keys.Shift | Keys.S: Save(saveAs: true); return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }
    private async Task LoadAsync(string path)
    {
        Idle();fileBusy=true;SetEditorsReadOnly(true);status.Text="正在读取和校验动作轴…";
        try
        {
            var (loaded, stamp)=await Task.Run(()=>
            {
                using var stream=File.OpenRead(path);
                var value=JsonSerializer.Deserialize<AxisDocument>(stream,AxisDocument.JsonOptions)??throw new ArgumentException("动作轴为空。");
                if (!value.HasAxisData) throw new ArgumentException("该 JSON 没有录制事件、技能或轴文本，无法作为动作轴打开。");
                if (value.Events == null || value.Events.Contains(null!) || value.Skills == null || value.Skills.Contains(null!) ||
                    value.Students == null || value.OpeningOrder == null || value.GuideDisplay == null || value.ManualGuideText == null ||
                    value.StudentAliases?.Exists(a => a == null || a.From == null || a.To == null) == true)
                    throw new ArgumentException("轴文件中的动作、学生或显示设置不完整。");
                value.GuideDisplay.Validate();
                value.MigrateSkills();value.Compile();return (value, GetFileStamp(path));
            });
            document=loaded;filePath=path;axisOnDisk=stamp;Bind();MarkAxisSaved();status.Text=$"已打开 {document.Events.Count:N0} 个事件";
        }
        finally {fileBusy=false;SetEditorsReadOnly(false);}
    }
    private async Task<bool> SaveAsync(bool saveAs = false)
    {
        Idle();ReadFields();
        string? path = filePath;
        if(saveAs || path==null)
        {
            using var dialog=new SaveFileDialog { Filter="动作轴 (*.json)|*.json",DefaultExt="json" };
            if(dialog.ShowDialog(this)!=DialogResult.OK) return false;
            Idle();
            path=dialog.FileName;
        }
        fileBusy=true;SetEditorsReadOnly(true);status.Text="正在校验并保存动作轴…";
        try
        {
            var snapshot=document.Snapshot();
            axisOnDisk = await Task.Run(()=>
            {
                var expected = !saveAs && axisOnDisk?.Path == path ? axisOnDisk : GetFileStamp(path);
                snapshot.Compile();
                WriteJson(path, snapshot, () =>
                {
                    if (GetFileStamp(path) != expected)
                        throw new IOException("轴文件已在其他位置修改或删除。请按 Ctrl+Shift+S 另存，或重新打开。");
                });
                return GetFileStamp(path);
            });
            filePath = path;
            MarkAxisSaved();
            status.Text=$"已保存 {snapshot.Events.Count:N0} 个事件";
            return true;
        }
        finally {fileBusy=false;SetEditorsReadOnly(false);}
    }
    private static readonly JsonSerializerOptions compactAxis = new(AxisDocument.JsonOptions) { WriteIndented = false };
    private static FileStamp? WriteLocalSettings<T>(string path, T value, FileStamp? loaded)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        WriteJson(path, value, () =>
        {
            // No stamp means the original was missing or could not be fully read.
            if (GetFileStamp(path) is { } current && current != loaded)
                File.Copy(path, $"{path}.{DateTime.Now:yyyyMMdd-HHmmss-fffffff}.bak");
        });
        return GetFileStamp(path);
    }
    private static void WriteJson<T>(string path, T value, Action? beforeReplace = null)
    {
        var options = value is AxisDocument { Events.Count: >= 10000 } ? compactAxis : AxisDocument.JsonOptions;
        WriteAtomic(path, stream => JsonSerializer.Serialize(stream, value, options), beforeReplace);
    }
    private static void WriteAtomic(string path, Action<Stream> write, Action? beforeReplace = null)
    {
        string temporary = Path.Combine(Path.GetDirectoryName(path)!, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = File.Create(temporary)) write(stream);
            beforeReplace?.Invoke();
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
