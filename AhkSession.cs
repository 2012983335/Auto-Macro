using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace BAAxis;

internal sealed class AhkSession
{
    private const string Hash = "AD0EE07A2AFFB5D09B1FB1C8631E8D54F2D098090CA52EFCC48F6AEDE347C86C";
    private delegate bool VisitWindow(nint window, nint parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(VisitWindow visitor, nint parameter);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int length);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint window, uint message, nint arg, nint data);
    private readonly Process process;
    private readonly string scriptDirectory;
    private readonly Task<string[]> streams;
    public bool Exited => process.HasExited;

    private AhkSession(Process process, string path)
    {
        this.process = process;
        scriptDirectory = path;
        streams = Task.WhenAll(process.StandardError.ReadToEndAsync(), process.StandardOutput.ReadToEndAsync());
    }

    private static string InstallRuntime()
    {
        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AutoMacro", "AutoHotkey-2.0.27");
        Directory.CreateDirectory(directory);
        foreach (var (name, resource) in new[]
        {
            ("AutoHotkey64.exe", "AutoHotkey64"), ("license.txt", "AutoHotkeyLicense"),
            ("NOTICE.txt", "AutoHotkeyNotice"), ("AutoHotkey-2.0.27-source.zip", "AutoHotkeySource")
        })
        {
            string file = Path.Combine(directory, name);
            if (File.Exists(file)) continue;
            using var input = typeof(AhkSession).Assembly.GetManifestResourceStream("BAAxis." + resource)!;
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var output = File.Create(temp)) input.CopyTo(output);
                try { File.Move(temp, file); }
                catch (IOException) when (File.Exists(file)) { }
            }
            finally { File.Delete(temp); }
        }
        string executable = Path.Combine(directory, "AutoHotkey64.exe");
        using var stream = File.OpenRead(executable);
        if (Convert.ToHexString(SHA256.HashData(stream)) != Hash)
            throw new InvalidDataException("内置 AutoHotkey 运行组件校验失败。");
        return executable;
    }

    private static AhkSession Start(ClickPlan plan, bool validate)
    {
        string runtime = InstallRuntime();
        string directory = Path.Combine(Path.GetTempPath(), $"AutoMacro-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "script.ahk");
        string launcher = Path.Combine(directory, "launch.ahk");
        File.WriteAllText(path, plan.Script!, new UTF8Encoding(true));
        File.WriteAllText(launcher, $$"""
            #Requires AutoHotkey v2.0
            OnError(AutoMacro_ReportError)
            #Include "%A_WorkingDir%"
            #Include "{{path}}"

            AutoMacro_ReportError(error, mode) {
                FileAppend(Format("{1} ({2}): {3}`n{4}`n", error.File, error.Line, error.Message, error.What), "**", "UTF-8")
                ExitApp(1)
                return 1
            }
            """, new UTF8Encoding(true));
        var info = new ProcessStartInfo(runtime)
        {
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
            RedirectStandardError = true, RedirectStandardOutput = true,
            StandardErrorEncoding = Encoding.UTF8, StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = Directory.Exists(plan.Directory) ? plan.Directory! : directory
        };
        info.ArgumentList.Add("/ErrorStdOut=UTF-8");
        if (validate) info.ArgumentList.Add("/Validate");
        info.ArgumentList.Add(launcher);
        try { return new AhkSession(Process.Start(info)!, directory); }
        catch { DeleteScript(directory); throw; }
    }

    public static AhkSession Run(ClickPlan plan) => Start(plan, false);

    public static async Task<string> ValidateAsync(ClickPlan plan)
    {
        var session = Start(plan, true);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try { await session.process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!session.Exited) session.process.Kill();
            await session.process.WaitForExitAsync();
            await session.CompleteAsync();
            throw new InvalidOperationException("脚本语法检查超时。");
        }
        return await session.CompleteAsync();
    }

    public async Task<string> StopAsync()
    {
        var timeout = Stopwatch.StartNew();
        bool requested = false;
        while (!Exited && timeout.ElapsedMilliseconds < 2000)
        {
            if (!requested) EnumWindows((window, _) =>
            {
                GetWindowThreadProcessId(window, out uint pid);
                if (pid != process.Id) return true;
                var name = new StringBuilder(64);
                GetClassName(window, name, name.Capacity);
                if (name.ToString() != "AutoHotkey") return true;
                requested = PostMessage(window, 0x0010, 0, 0);
                return !requested;
            }, 0);
            await Task.Delay(25);
        }
        if (!Exited) throw new InvalidOperationException("脚本未退出。请结束该脚本后重试，回放尚未开始。");
        return await CompleteAsync();
    }

    public async Task<string> CompleteAsync()
    {
        string text;
        try { text = string.Join(Environment.NewLine, await streams.WaitAsync(TimeSpan.FromSeconds(1))).Trim(); }
        catch (TimeoutException) { text = ""; }
        int code = process.ExitCode;
        process.Dispose();
        DeleteScript(scriptDirectory);
        return code == 0 ? "" : text.Length == 0 ? $"AutoHotkey 退出代码 {code}。" : text;
    }

    private static void DeleteScript(string directory)
    {
        try
        {
            File.Delete(Path.Combine(directory, "launch.ahk"));
            File.Delete(Path.Combine(directory, "script.ahk"));
            if (!Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { Debug.WriteLine($"Could not clean up AutoHotkey working files: {ex.Message}"); }
    }
}
