#if KEYTRACE_PROBE
using System.Diagnostics;
using KeyTrace.Core;
using Forms = System.Windows.Forms;

namespace KeyTrace.Win;

// Present only in the isolated test build. No system input, singleton, startup shortcut or normal data path.
internal static class MemoryProbe
{
    private static readonly string log = Path.Combine(AppContext.BaseDirectory, "probe.log");
    internal static bool FlushOnRead;
    private static bool passed;
    private static void Log(string text) => File.AppendAllText(log, text + Environment.NewLine);
    internal static void Fail(string text) => Log("FAIL " + text);
    private static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidDataException(label);
    }
    private static void Sample(string label)
    {
        using var me = Process.GetCurrentProcess();
        Check(!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "PresentationFramework"), "WPF in host");
        Log($"{label}: WS {me.WorkingSet64 / 1048576d:F2} MiB, private {me.PrivateMemorySize64 / 1048576d:F2} MiB");
    }
    internal static int Run()
    {
        File.WriteAllText(log, "");
        var folder = Directory.CreateTempSubdirectory("KeyTrace-Probe-");
        Environment.SetEnvironmentVariable("KEYTRACE_PROBE_FOLDER", folder.FullName);
        try
        {
            using var state = new Workspace(folder.FullName, resident: true);
            state.P.Enabled = state.P.Consented = state.P.QuickSetupSeen = true;
            state.Save();
            var slot = Hour.At(DateTime.Now);
            state.Restore([new(slot, new() { Keys = { [0] = new(20) } })]);
            using var host = new Resident(state);
            host.Start(["--login"]);
            host.BeginInvoke(async () =>
            {
                try
                {
                    await Task.Delay(1200);
                    Check(host.ChildId == null, "login launched UI");
                    Sample("login");
                    for (int i = 1; i <= 6; i++)
                    {
                        var kind = i % 2 == 1 ? View.Open : View.Panel;
                        state.Counter.Key(slot, i * 2000, 1, 8, false);
                        state.Counter.Key(slot, i * 2000 + 50, 1, 8, true);
                        FlushOnRead = i % 2 != 0;
                        File.WriteAllText(Path.Combine(Entry.Folder, "cycle"), i.ToString());
                        host.Post(new(kind, 1200, 800));
                        int pid = host.ChildId ?? throw new InvalidOperationException("No child");
                        using var child = Process.GetProcessById(pid);
                        _ = child.SafeHandle;
                        var timer = Stopwatch.StartNew();
                        while (host.ChildId != null && timer.Elapsed.TotalSeconds < 22) await Task.Delay(60);
                        Check(host.ChildId == null && child.HasExited && child.ExitCode == 0, $"child {pid} not released");
                        Check(File.Exists(Path.Combine(Entry.Folder, $"checked-{i}")), "missing read check");
                        Check(!File.ReadAllText(log).Contains("FAIL"), "UI failed");
                        Check(state.Counter.Running && state.TrayTotals(Workspace.Today).Presses == 20 + i, "resident totals");
                        state.Flush();
                        Check(state.Counter.Session.Read(state.Database, Interval.All, "all").Total.Presses == i, "live totals");
                        await Task.Delay(300);
                        Sample($"closed {kind} {i} pid {pid}");
                    }
                    Check(state.Database.Read(Interval.All, "all").Single().Totals.Presses == 26, "saved totals");
                    await Task.Delay(1600);
                    Sample("idle");
                    File.WriteAllText(Path.Combine(Entry.Folder, "cycle"), "7");
                    host.Post(new(View.Open));
                    var end = Stopwatch.StartNew();
                    while (host.ChildId != null && end.Elapsed.TotalSeconds < 22) await Task.Delay(60);
                    Check(host.ChildId == null && File.Exists(Path.Combine(Entry.Folder, "checked-7")), "final UI exit");
                    Check(state.TrayTotals(Workspace.Today).Presses == 0 && state.Counter.Session.Count == 0 &&
                        !state.Counter.Running && !state.P.Enabled && !state.Database.Read(Interval.All).Any(), "delete from UI");
                    passed = true;
                    Log("PASS 6 UI cycles, atomic snapshot, overlap, pause/resume, save, continued counting, reopen, restore, delete");
                }
                catch (Exception ex) { Fail(ex.ToString()); }
                finally { Forms.Application.ExitThread(); }
            });
            Forms.Application.Run();
            return passed ? 0 : 1;
        }
        catch (Exception ex) { Fail(ex.ToString()); return 1; }
        finally { folder.Delete(true); }
    }
    internal static async void CheckWindow(MainWindow window, Workspace state, ViewAction action, Tray tray)
    {
        try
        {
            int i = int.Parse(File.ReadAllText(Path.Combine(Entry.Folder, "cycle")));
            Check(action.Kind == View.Panel ? tray.IsOpen && !window.IsVisible : window.IsVisible, "view did not open");
            if (i == 7)
            {
                Check(window.ProbePage == 2, "last page after panel-only cycle");
                window.Toggle();
                state.Restore([new(Hour.At(DateTime.Now), new() { Keys = { [0] = new(12) } })]);
                Check(state.Stats(Interval.All).Total.Presses == 12 && state.Stats(Interval.All, true).Total.Presses == 0,
                    "history replacement in paused UI");
                state.Delete(Interval.All);
                Check(state.Stats(Interval.All).Total.Presses == 0, "deleted history");
                File.WriteAllText(Path.Combine(Entry.Folder, "checked-7"), "ok");
                window.Close();
                return;
            }
            Check(state.Stats(Interval.All).Total.Presses == 20 + i, "saved + pending totals");
            Check(state.Stats(Interval.All, true).Total.Presses == i, "live overlay");
            if (i == 3)
            {
                window.Toggle();
                Check(!state.Counter.Running, "pause");
                window.Toggle();
                Check(state.Counter.Running, "resume");
            }
            if (i % 2 == 1) Check(state.Counter.Pending.Count == 0, "simultaneous commit");
            else Check(state.Counter.Pending.Count == 1, "pending overlay");
            if (i == 5) window.Navigate(2);
            await Task.Delay(i == 1 ? 1300 : 300);
            File.WriteAllText(Path.Combine(Entry.Folder, $"checked-{i}"), "ok");
            if (tray.IsOpen) tray.ClosePanel();
            else window.Close();
        }
        catch (Exception ex) { Fail(ex.ToString()); System.Windows.Application.Current.Shutdown(1); }
    }
}
#endif
