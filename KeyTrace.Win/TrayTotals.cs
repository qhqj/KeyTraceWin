using KeyTrace.Core;

namespace KeyTrace.Win;

internal sealed partial class Workspace
{
    // The notification tooltip needs two numbers, not a deep copy of today's heatmap.
    // A day switch or destructive change reloads the committed baseline once.
    private int trayDay;
    private long trayRevision = -1;
    private (long Presses, long Clicks) traySaved, trayPending;

    internal (long Presses, long Clicks) TrayTotals(DateOnly date)
    {
        int day = Hour.Number(date);
        if (day != trayDay)
        {
            long keys = 0, clicks = 0;
            foreach (var row in Rows(new(date, date), "all"))
            {
                keys += row.Totals.Presses;
                clicks += row.Totals.Clicks;
            }
            traySaved = (keys, clicks);
            trayDay = day;
            trayRevision = -1;
        }
        var pending = PendingTrayCommit();
        return (traySaved.Presses + pending.Presses, traySaved.Clicks + pending.Clicks);
    }

    private (long Presses, long Clicks) PendingTrayCommit()
    {
        if (trayDay == 0 || Demo || Counter.Pending.Count == 0) return default;
        if (trayRevision == Counter.Revision) return trayPending;
        long keys = 0, clicks = 0;
        foreach (var (hour, totals) in Counter.Pending)
        {
            if (hour.Day != trayDay || hour.Device != "all") continue;
            keys += totals.Presses;
            clicks += totals.Clicks;
        }
        trayRevision = Counter.Revision;
        return trayPending = (keys, clicks);
    }

    // Only run after SQLite commits. On failure the pending counts remain available for retry.
    private void ApplyTrayCommit((long Presses, long Clicks) delta)
    {
        traySaved.Presses += delta.Presses;
        traySaved.Clicks += delta.Clicks;
        trayRevision = -1;
    }

    internal void InvalidateTray()
    {
        trayDay = 0;
        trayRevision = -1;
        traySaved = trayPending = default;
    }
}
