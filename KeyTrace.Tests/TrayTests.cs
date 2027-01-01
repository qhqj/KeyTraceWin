using KeyTrace.Core;
using KeyTrace.Win;

internal static partial class Program
{
    private static void TestTray(string folder)
    {
        var path = Path.Combine(folder, "tray-state");
        var date = Workspace.Today;
        var next = date.AddDays(1);
        var hour = new Hour(Hour.Number(date), 21, "d-000000011234abcd");
        var later = new Hour(Hour.Number(next), 0, hour.Device);
        using (var state = new Workspace(path))
        {
            state.P.Consented = state.P.Enabled = state.P.GroupDevices = true;
            state.Counter.Gate(true);
            void Hit(Hour slot, long tick)
            {
                state.Counter.Key(slot, tick, 1, 42, false);
                state.Counter.Key(slot, tick + 10, 1, 42, true);
                state.Counter.Button(slot, tick + 20, 2, 0, false);
                state.Counter.Button(slot, tick + 30, 2, 0, true);
            }
            Check(state.TrayTotals(date) == (0L, 0L), "empty tray");
            Hit(hour, 100);
            Check(state.TrayTotals(date) == (1L, 1L), "pending tray counts only all devices");
            state.Flush();
            Check(state.TrayTotals(date) == (1L, 1L), "committed tray totals counted once");
            Hit(hour, 200);
            Hit(later, 300);
            Check(state.TrayTotals(date) == (2L, 2L), "pending tray spans midnight");
            Check(state.TrayTotals(next) == (1L, 1L), "new day tray baseline");
            state.Flush();
            state.DropCache();
            Check(state.TrayTotals(next) == (1L, 1L) && state.TrayTotals(date) == (2L, 2L), "date change after flush");
            Hit(hour, 400);
            state.Flush(); // no refresh since last press
            Hit(hour, 500);
            state.Counter.Gate(false);
            Check(state.TrayTotals(date) == (4L, 4L), "tray includes final events on pause");
            state.ShowExample(true);
            var summary = state.Stats(new(date, date)).Total;
            Check(state.TrayTotals(date) == (summary.Presses, summary.Clicks), "tray demo isolated");
            state.Flush();
            state.ShowExample(false);
            Check(state.TrayTotals(date) == (4L, 4L), "tray returns to saved values after demo");
            state.Counter.Gate(true);
            Hit(hour, 600);
            var prior = state.TrayTotals(date);
            long bytes = GC.GetAllocatedBytesForCurrentThread();
            long sum = 0;
            for (int i = 0; i < 10000; i++) sum += state.TrayTotals(date).Presses;
            var allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
            Check(sum == 50000 && allocated < 1024, "idle tray cache avoids per-tick allocations");
            var badHour = new Hour(Hour.Number(date), 40, "all");
            state.Counter.Pending[badHour] = new Metrics();
            Reject(state.Flush, "tray commit failure");
            Check(state.TrayTotals(date) == prior, "failed write keeps pending tray values");
            state.Counter.Pending.Remove(badHour);
            state.Flush();
            Check(state.TrayTotals(date) == prior, "retry counts only once");
        }
        using var restored = new Workspace(path);
        Check(restored.TrayTotals(date) == (5L, 5L), "tray reloads persisted values on restart");
        restored.Delete(new(date, date));
        Check(restored.TrayTotals(date) == (0L, 0L), "tray invalidated by deletion");
        restored.Restore([new Row(hour with { Device = "all" },
            new Metrics { Buttons = { [0] = 77 }, Keys = { [42] = new Stroke(510) } })]);
        Check(restored.TrayTotals(date) == (510L, 77L), "tray invalidated by restore");
        Check(TrayIcon.ToggleText(restored, true) == "退出示例" && TrayIcon.StatusText(restored, true) == "示例",
            "resident preview text without loading demo data");
    }
}
