using KeyTrace.Core;
using KeyTrace.Win;

internal static partial class Program
{
    private static void TestSession(string folder)
    {
        using var state = new Workspace(Path.Combine(folder, "session"));
        var all = new Hour(20240101, 10, "all");
        var keyboard = all with { Device = "d-000000010abcde12" };
        var next = all with { Day = 20240102 };
        var legacy = new Row(all, new Metrics { Keys = { [1] = new(20) }, Active = 60, ScreenPixels = 30 });
        state.Restore([legacy, new Row(all with { HourOfDay = 11 }, new Metrics { Keys = { [2] = new(5) } })]);
        state.P.Consented = state.P.Enabled = state.P.GroupDevices = true;
        var counter = state.Counter;
        var session = counter.Session;
        counter.Gate(true);
        Summary Live(string device = "all") => state.Stats(Interval.All, true, device);
        counter.Key(keyboard, 1000, 1, 1, false);
        counter.Motion(all, 1100, 2, 8, 0, 0, 4);
        Check(state.Stats(Interval.All).Total.Presses == 26 && Live().Total.Presses == 1 &&
            Live().Total.ScreenPixels == 4 && Live().Total.Active == 1, "session excludes historical and overlapping totals");
        Check(state.Devices().Contains(keyboard.Device) && Live(keyboard.Device).Total.Presses == 1,
            "pending grouped session");
        state.Flush();
        Check(session.OverlapCount == 1 && session.CreatedCount == 1 && counter.Pending.Count == 0,
            "slot ownership is per device");
        Check(state.Devices().Contains(keyboard.Device) && Live(keyboard.Device).Total.Presses == 1 &&
            Live().Total.Presses == 1 && state.Stats(Interval.All).Total.ScreenPixels == 34, "committed live and history");
        var firstDelta = session.OverlappingHours();
        counter.Key(keyboard, 1240, 1, 1, true);
        counter.Key(keyboard, 2000, 1, 1, false);
        counter.Key(keyboard, 2050, 1, 1, true);
        Check(Live().Total.Presses == 2 && Live().Daily.Single().Value.Presses == 2 &&
            Live(keyboard.Device).Total.Keys[1].HeldMS == 290, "pending overlay is applied once after a commit");
        state.Flush();
        Check(firstDelta.Single().Totals.Presses == 1 && Live().Total.Keys[1] == new Stroke(2, HeldMS: 290, Releases: 2)
            && Live().Total.Peak == 2 && Live().Total.Active == 2, "overlap merges hold, peak and active time");

        counter.Key(next, 4000, 1, 7, false);
        counter.Key(next, 4030, 1, 7, true);
        counter.Motion(all, 5000, 2, 2, 0, 0, 3);
        var invalid = all with { HourOfDay = 25 };
        counter.Pending.Add(invalid, new Metrics());
        Reject(state.Flush, "failed session transaction");
        Check(counter.Pending.Count == 3 && session.CreatedCount == 1 && session.OverlapCount == 1 &&
            state.Database.Read(Interval.All, "all").Count() == 2, "rollback retains pending and no partial identifiers");
        counter.Pending.Remove(invalid);
        state.Flush();
        state.DropCache();
        var live = Live();
        Check(session.CreatedCount == 2 && session.OverlapCount == 1 && live.Total.ScreenPixels == 7 &&
            live.Total.Presses == 3 && live.Daily.Count == 2 && state.Stats(Interval.All).Total.Presses == 28,
            "retry commits without adding previous session deltas twice");
        var copy = new LiveSession();
        copy.Load(session.CreatedHours(), session.OverlappingHours());
        var day = Hour.Date(all.Day);
        Check(copy.Read(state.Database, new(day, day), "all").Total.Presses == 2 &&
            copy.Read(state.Database, Interval.All, keyboard.Device).Total.Presses == 2,
            "session snapshot respects date and device");
        state.Delete(new(day, day));
        Check(session.CreatedCount == 1 && session.OverlapCount == 0 && Live().Total.Presses == 1 &&
            !state.Devices().Contains(keyboard.Device), "delete removes both created and overlapping hours");
        counter.Gate(false);
        Reject(() => state.Restore([legacy, legacy]), "failed restore rolls back session");
        Check(Live().Total.Presses == 1, "session survives a failed restore");
        state.Restore([legacy]);
        Check(session.Count == 0 && Live().Total.Presses == 0 && state.Stats(Interval.All).Total.Presses == 20,
            "restore excludes historical data from the new session");
        counter.Gate(true);
        var today = all with { Day = Hour.Number(Workspace.Today) };
        counter.Motion(all, 6000, 1, 10, 0, 0, 7);
        counter.Motion(today, 7000, 1, 10, 0, 0, 8);
        state.P.KeepDays = 7;
        state.ApplyRetention();
        Check(session.Count == 1 && Live().Total.ScreenPixels == 8 && state.Stats(Interval.All).Total.ScreenPixels == 8,
            "retention removes old session cells");

        // Thirty synthetic days at 64 distinct keys per hour. No per-hour metrics stay in memory.
        using var db = new Store(":memory:");
        var longRun = new Counter(new Preferences { Consented = true, Enabled = true });
        longRun.Gate(true);
        var start = new DateTime(2025, 1, 1);
        for (int i = 0; i < 720; i++)
        {
            var slot = Hour.At(start.AddHours(i));
            long tick = i * 3600000L;
            for (int code = 0; code < 64; code++)
            {
                long at = tick + code * 100L;
                longRun.Key(slot, at, 1, code, false);
                longRun.Key(slot, at + 40, 1, code, true);
            }
            longRun.Motion(slot, tick + 6500, 2, 10, 0, 0, 8);
            db.Flush(longRun);
        }
        Check(longRun.Pending.Count == 0 && longRun.Session.CreatedCount == 720 && longRun.Session.OverlapCount == 0,
            "720 committed hours retain identifiers only");
        var totals = longRun.Session.Read(db, Interval.All, "all");
        Check(totals.Daily.Count == 30 && totals.Total.Presses == 720 * 64 && totals.Total.ScreenPixels == 720 * 8 &&
            totals.Total.Keys[12].HeldMS == 720 * 40, "SQLite-backed live summary reconstructs all thirty days");
    }
}
