using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BAAxis;

internal sealed partial class MainForm
{
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out DragRect rect);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(long point);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint above, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateDesktop(string name, nint device, nint mode, uint flags, uint access, nint attributes);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetThreadDesktop(nint desktop);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(nint desktop);
    [DllImport("user32.dll")] private static extern nint GetThreadDesktop(uint thread);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool RedrawWindow(nint window, ref DragRect region, nint update, uint flags);
    [StructLayout(LayoutKind.Sequential)]
    private struct DragRect { public int Left, Top, Right, Bottom; }

    // Drive Windows sizing messages in a private desktop without using the user's cursor.
    internal static void CheckWindowMessages()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { CheckWindowMessagesOnDesktop(); }
            catch (Exception ex) { failure = ex; }
        });
        thread.Start();
        thread.Join();
        if (failure != null) throw new InvalidOperationException("Window message check failed.", failure);
    }

    private static void CheckWindowMessagesOnDesktop()
    {
        nint original = GetThreadDesktop(GetCurrentThreadId());
        nint desktop = CreateDesktop("AutoMacro-" + Guid.NewGuid().ToString("N"), 0, 0, 0, 0x1FF, 0);
        if (desktop == 0 || !SetThreadDesktop(desktop))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());

        var results = new List<string>();
        try
        {
            ApplicationConfiguration.Initialize();
            using var form = new MainForm { StartPosition = FormStartPosition.Manual, Bounds = new(240, 90, 1160, 750) };
            form.Show();
            SetWindowPos(form.Handle, 0, 0, 0, 0, 0, 0x57);
            using var guide = new GuideOverlay("10c 摩托 礼露\n7c 水圣娅\n──── 转场 ────\n机甲爱",
                new GuideDisplayOptions { AutoAdvance = true, Width = 380, Height = 320, FontSize = 15, Locked = false });
            guide.Show();
            Application.DoEvents();

            var rect = Marshal.AllocHGlobal(Marshal.SizeOf<DragRect>());
            try
            {
                void Probe(Form window, string name, bool resize, bool upper = false, bool fullRedraw = true)
                {
                    var start = window.Bounds;
                    int paints = 0, layouts = 0;
                    PaintEventHandler painted = (_, _) => paints++;
                    LayoutEventHandler laidOut = (_, _) => layouts++;
                    window.Paint += painted;
                    window.Layout += laidOut;
                    var moveTimes = new List<double>();
                    var paintTimes = new List<double>();
                    SendEditorMessage(window.Handle, 0x0231, 0, 0);
                    try
                    {
                        for (int i = 1; i <= 120; i++)
                        {
                            int delta = i <= 60 ? i * 2 : 180 - i;
                            if (!resize) delta -= 60;
                            var target = resize ? new Rectangle(start.X, start.Y, start.Width, start.Height + delta)
                                : new Rectangle(start.X, start.Y + delta, start.Width, start.Height);
                            if (upper) target.Y -= delta;
                            if (resize)
                            {
                                Marshal.StructureToPtr(new DragRect { Left = target.Left, Top = target.Top, Right = target.Right, Bottom = target.Bottom }, rect, false);
                                SendEditorMessage(window.Handle, 0x0214, upper ? 3 : 6, rect);
                            }
                            long time = Stopwatch.GetTimestamp();
                            if (!SetWindowPos(window.Handle, 0, target.X, target.Y, target.Width, target.Height, 0x14))
                                throw new InvalidOperationException("SetWindowPos failed");
                            moveTimes.Add(Stopwatch.GetElapsedTime(time).TotalMilliseconds);
                            if (window.Bounds != target) throw new InvalidOperationException($"Unexpected window bounds: {name}");
                            time = Stopwatch.GetTimestamp();
                            if (resize)
                            {
                                int height = window.ClientSize.Height;
                                var band = new DragRect
                                {
                                    Right = window.ClientSize.Width,
                                    Top = fullRedraw || upper ? 0 : height - 4,
                                    Bottom = fullRedraw || !upper ? height : 4
                                };
                                RedrawWindow(window.Handle, ref band, 0, 0x181);
                            }
                            Application.DoEvents();
                            paintTimes.Add(Stopwatch.GetElapsedTime(time).TotalMilliseconds);
                        }
                    }
                    finally
                    {
                        long release = Stopwatch.GetTimestamp();
                        SendEditorMessage(window.Handle, 0x0232, 0, 0);
                        double endMessage = Stopwatch.GetElapsedTime(release).TotalMilliseconds;
                        window.Refresh();
                        results.Add($"{name}: release message {endMessage:F2}ms, with full redraw {Stopwatch.GetElapsedTime(release).TotalMilliseconds:F2}ms");
                        window.Paint -= painted;
                        window.Layout -= laidOut;
                        window.Bounds = start;
                        Application.DoEvents();
                    }
                    static double P95(List<double> times) => times.Order().ElementAt((int)(times.Count * .95) - 1);
                    static string Stats(List<double> times) => $"{P95(times):F2}/{times.Max():F2}ms";
                    results.Add($"{name}: position p95/max {Stats(moveTimes)}, paint/pump {Stats(paintTimes)}, paints {paints}, root layouts {layouts}");
                    if ((!resize && layouts != 0) || (window is MainForm && resize && layouts > 1))
                        throw new InvalidOperationException($"Live drag triggered a layout: {name}");
                    if ((resize && paints < 60) || P95(moveTimes) > 8 || P95(paintTimes) > (fullRedraw ? 30 : 8))
                        throw new InvalidOperationException($"Window message timing regression: {name}");
                }
                Probe(form, "Main macro move", false);
                Probe(form, "Main macro resize", true);
                form.document.Events = Enumerable.Range(0, 100_000)
                    .Select(_ => new AxisEvent { Action = ActionKind.Move, X = 850, Y = 500 }).ToList();
                form.Bind();
                form.grid.FirstDisplayedScrollingRowIndex = 50_000;
                Probe(form, "Main macro bottom band (100,000 events)", true, fullRedraw: false);
                Probe(form, "Main macro top resize (100,000 events)", true, upper: true);
                form.SelectWorkspace(true);
                Probe(form, "Main guide move", false);
                Probe(form, "Main guide top band", true, upper: true, fullRedraw: false);
                Probe(form, "Main guide top resize", true, upper: true);
                using (var preview = new Bitmap(form.Width, form.Height))
                {
                    form.DrawToBitmap(preview, new Rectangle(Point.Empty, preview.Size));
                    preview.Save(Path.Combine(AppContext.BaseDirectory, "window-message-preview.png"));
                }
                Probe(guide, "Floating move", false);
                Probe(guide, "Floating resize", true);
            }
            finally { Marshal.FreeHGlobal(rect); }
            guide.Close();
            form.Close();
        }
        catch (Exception ex)
        {
            results.Add(ex.ToString());
            throw;
        }
        finally
        {
            File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "window-message-results.txt"), results);
            SetThreadDesktop(original);
            CloseDesktop(desktop);
        }
    }

    internal static void RunDragChecks()
    {
        using var form = new MainForm();
        form.Bounds = new Rectangle(400, 140, 1100, 740);
        form.StartPosition = FormStartPosition.Manual;
        form.TopMost = true;
        Exception? failure = null;
        form.Shown += async (_, _) =>
        {
            var results = new List<string>();
            try
            {
                GetCursorPos(out var cursor);
                try
                {
                    foreach (bool guide in new[] { false, true })
                    {
                        form.SelectWorkspace(guide);
                        results.Add(await MeasureDrag(form, "Main " + (guide ? "guide" : "macro"), false, false));
                        results.Add(await MeasureDrag(form, "Main " + (guide ? "guide" : "macro"), false, true));
                    }
                    form.document.Events = Enumerable.Range(0, 100_000)
                        .Select(_ => new AxisEvent { Action = ActionKind.Move, X = 850, Y = 500 }).ToList();
                    form.Bind();
                    form.SelectWorkspace(false);
                    form.grid.FirstDisplayedScrollingRowIndex = 50_000;
                    results.Add(await MeasureDrag(form, "Main (100,000 events)", false, false));
                    results.Add(await MeasureDrag(form, "Main (100,000 events)", false, true));
                    results.Add(await MeasureDrag(form, "Main resize", false, false, resize: true));
                    results.Add(await MeasureDrag(form, "Main resize", false, true, resize: true));
                    using var floating = new GuideOverlay("10c 摩托\n9c 礼露\n7c 水圣娅\n4.5c 莉音\n3c jk尼禄",
                        new GuideDisplayOptions { AutoAdvance = true, X = 500, Y = 100, Width = 360, Height = 355, FontSize = 15, Locked = false });
                    floating.Show();
                    results.Add(await MeasureDrag(floating, "Floating guide", true, false));
                    results.Add(await MeasureDrag(floating, "Floating guide", true, true));
                    results.Add(await MeasureDrag(floating, "Floating guide resize", true, false, resize: true));
                    results.Add(await MeasureDrag(floating, "Floating guide resize", true, true, resize: true));
                }
                finally { SetCursorPos(cursor.X, cursor.Y); }
            }
            catch (Exception ex) { failure = ex; results.Add(ex.ToString()); }
            finally
            {
                File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "drag-check-results.txt"), results);
                form.Close();
            }
        };
        Application.Run(form);
        if (failure != null) throw new InvalidOperationException("Window drag test failed.", failure);
    }

    private static async Task<string> MeasureDrag(Form window, string name, bool floating, bool vertical, bool resize = false)
    {
        SetWindowPos(window.Handle, -1, 0, 0, 0, 0, 0x53);
        if (!floating) SetForegroundWindow(window.Handle);
        await Task.Delay(150);
        nint handle = window.Handle;
        GetWindowRect(handle, out var bounds);
        var originalBounds = window.Bounds;
        int startPosition = resize ? (vertical ? bounds.Bottom : bounds.Right) : (vertical ? bounds.Top : bounds.Left);
        var start = new Point(bounds.Left + 160, bounds.Top + (floating ? 90 : 16));
        if (resize)
        {
            const int edge = 4;
            start = vertical ? new Point(bounds.Left + 160, bounds.Bottom - edge) : new Point(bounds.Right - edge, bounds.Top + 160);
        }
        nint target = GetAncestor(WindowFromPoint((uint)start.X | ((long)start.Y << 32)), 2);
        if (target != handle)
        {
            throw new InvalidOperationException($"Drag point is not on the test window: {name} {start}, hit {target}, expected {handle}, visible {IsWindowVisible(handle)}, top {GetWindow(handle, 0)}, above {GetWindow(handle, 3)}, bounds {bounds.Left},{bounds.Top},{bounds.Right},{bounds.Bottom}");
        }
        var stopwatch = Stopwatch.StartNew();
        int paints = 0;
        PaintEventHandler onPaint = (_, _) => paints++;
        window.Paint += onPaint;
        try
        {
            var result = await Task.Run(() =>
            {
                var errors = new List<double>();
                var updateGaps = new List<double>();
                const int duration = 800, steps = 160;
                bool timerPeriodSet = Native.timeBeginPeriod(1) == 0;
                bool pressed = false;
                try
                {
                    if (GetAncestor(WindowFromPoint((uint)start.X | ((long)start.Y << 32)), 2) != handle)
                        throw new InvalidOperationException("The test window lost the drag point before the click.");
                    Native.Send(new AxisEvent { Action = ActionKind.MouseDown, Code = "Left", X = start.X, Y = start.Y });
                    pressed = true;
                    Thread.Sleep(60);
                    double begin = stopwatch.Elapsed.TotalMilliseconds, lastChange = begin;
                    int lastPosition = startPosition;
                    for (int step = 1; step <= steps; step++)
                    {
                        double deadline = begin + duration * step / (double)steps;
                        while (stopwatch.Elapsed.TotalMilliseconds < deadline) Thread.Sleep(0);
                        int offset = step;
                        SetCursorPos(start.X + (vertical ? 0 : offset), start.Y + (vertical ? offset : 0));
                        if (!GetWindowRect(handle, out var actual)) throw new InvalidOperationException("Cannot read the test window.");
                        double now = stopwatch.Elapsed.TotalMilliseconds;
                        int position = resize ? (vertical ? actual.Bottom : actual.Right) : (vertical ? actual.Top : actual.Left);
                        if (position != lastPosition) { updateGaps.Add(now - lastChange); lastChange = now; lastPosition = position; }
                        errors.Add(Math.Abs(offset - (position - startPosition)) * duration / (double)steps);
                    }
                    Thread.Sleep(80);
                    return (errors, updateGaps);
                }
                finally
                {
                    if (pressed)
                    {
                        GetCursorPos(out var cursor);
                        Native.Send(new AxisEvent { Action = ActionKind.MouseUp, Code = "Left", X = cursor.X, Y = cursor.Y });
                    }
                    if (timerPeriodSet) Native.timeEndPeriod(1);
                }
            });
            await Task.Delay(100);
            GetWindowRect(handle, out var final);
            int positionAfterDrag = resize ? (vertical ? final.Bottom : final.Right) : (vertical ? final.Top : final.Left);
            int distance = positionAfterDrag - startPosition;
            if (Math.Abs(distance - 160) > 2 || result.updateGaps.Count < 10)
                throw new InvalidOperationException($"Window did not track the drag: {name}, distance {distance}, updates {result.updateGaps.Count}.");
            var ordered = result.errors.Order().ToArray();
            if (ordered[151] > 25 || result.updateGaps.Skip(1).Max() > 50)
                throw new InvalidOperationException($"Choppy drag: {name}, p95 lag {ordered[151]:F1}ms, longest gap after start {result.updateGaps.Skip(1).Max():F1}ms.");
            return FormattableString.Invariant($"{name} {(vertical ? "vertical" : "horizontal")}: {distance}px, {result.updateGaps.Count} updates, p95 cursor lag {ordered[151]:F1}ms, max update gap {result.updateGaps.Max():F1}ms, paints {paints}");
        }
        finally
        {
            window.Paint -= onPaint;
            window.Bounds = originalBounds;
        }
    }
}
