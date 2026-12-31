namespace KeyTrace.Core;

// Only the UI dispatcher calls this counter. A flush clears pending totals only after COMMIT.
public sealed class Counter(Preferences options)
{
    private sealed class Activity
    {
        private readonly int[] bins = new int[60];
        private long second = -1, latest = -1, lastKey = -1, lastMouse = -1;
        private int sum, lastDay;
        private long run;
        public int Rate(long now, bool press = false)
        {
            if (second < 0 || now - second >= 60 || now < second)
            {
                Array.Clear(bins);
                sum = 0;
            }
            else for (long i = second + 1; i <= now; i++)
            {
                sum -= bins[i % 60];
                bins[i % 60] = 0;
            }
            second = now;
            if (press) { bins[now % 60]++; sum++; }
            return sum;
        }
        public void Note(Metrics m, int day, long now, bool mouse, int idle, bool press)
        {
            if (press) m.Peak = Math.Max(m.Peak, Rate(now, true));
            long before = mouse ? lastMouse : lastKey;
            if (now == before) return;
            long Span(long previous) => previous < 0 || now < previous || now - previous > idle ? 1 : now - previous;
            m.Active += Span(latest);
            latest = now;
            if (mouse)
            {
                m.Mouse += Span(before);
                lastMouse = now;
            }
            else
            {
                m.Typing += Span(before);
                run = before >= 0 && day == lastDay && now - before <= idle ? run + Span(before) : 1;
                lastDay = day;
                lastKey = now;
                m.Longest = Math.Max(m.Longest, run);
            }
        }
    }

    private readonly Dictionary<(nint Source, int Code), long> held = [];
    private readonly Dictionary<(nint Source, int Button), double> down = [];
    private readonly Dictionary<(nint Source, int Button), (long Tick, double Motion)> clicks = [];
    private readonly Dictionary<string, Activity> activity = [];
    public Dictionary<Hour, Metrics> Pending { get; } = [];
    public Dictionary<Hour, Metrics> Session { get; } = [];
    public bool Running { get; private set; }
    public long Revision { get; private set; }
    public int DoubleClickMs { get; set; } = 500;

    public void Gate(bool enabled)
    {
        Running = enabled && options.Consented && options.Enabled;
        held.Clear();
        down.Clear();
        clicks.Clear();
        activity.Clear();
        Revision++;
    }
    public int Kpm(string device, long tick) =>
        activity.TryGetValue(device, out var stream) ? stream.Rate(tick / 1000) : 0;

    private static Metrics Cell(Dictionary<Hour, Metrics> table, Hour hour)
    {
        if (!table.TryGetValue(hour, out var m)) table[hour] = m = new();
        return m;
    }

    private void Tally(Hour slot, long tick, bool mouse, bool press, bool release, Action<Metrics> update)
    {
        void Apply(Hour hour)
        {
            if (!activity.TryGetValue(hour.Device, out var stream)) activity[hour.Device] = stream = new();
            var m = Cell(Pending, hour);
            var live = Cell(Session, hour);
            if (!release)
            {
                var (a, k, p) = (m.Active, m.Typing, m.Mouse);
                stream.Note(m, hour.Day, tick / 1000, mouse, options.Idle, press);
                live.Active += m.Active - a;
                live.Typing += m.Typing - k;
                live.Mouse += m.Mouse - p;
                live.Peak = Math.Max(live.Peak, m.Peak);
                live.Longest = Math.Max(live.Longest, m.Longest);
            }
            update(m);
            update(live);
        }
        Apply(slot with { Device = "all" });
        if (options.GroupDevices && slot.Device != "all") Apply(slot);
        Revision++;
    }

    public void Key(Hour slot, long tick, nint source, int code, bool released)
    {
        if (!Running || code is < 0 or > 510) return;
        var id = (source, code);
        Stroke delta;
        int chord = -1;
        if (released)
        {
            if (!held.Remove(id, out var since)) return;
            delta = new(0, HeldMS: Math.Clamp(tick - since, 0, 86_400_000), Releases: 1);
        }
        else if (!held.TryAdd(id, tick))
        {
            if (!options.Repeats) return;
            delta = new(0, Repeats: 1);
        }
        else
        {
            delta = new(1);
            if (options.Shortcuts && Chords.Modifier(code) == 0)
            {
                int flags = 0;
                foreach (var key in held.Keys) flags |= Chords.Modifier(key.Code);
                int combo = Chords.Id(code, flags);
                if (Chords.Valid(combo) && options.Allowed.Contains(combo)) chord = combo;
            }
        }
        Tally(slot, tick, false, delta.Count == 1, released, m =>
        {
            m.Keys[code] = m.Keys.GetValueOrDefault(code) + delta;
            if (chord != -1) m.Shortcuts[chord] = m.Shortcuts.GetValueOrDefault(chord) + 1;
        });
    }

    public void Button(Hour slot, long tick, nint source, int button, bool released)
    {
        if (!Running || !options.Mouse || button is < 0 or > 4) return;
        var id = (source, button);
        if (released) { down.Remove(id); return; }
        down[id] = 0;
        bool twice = clicks.Remove(id, out var last) && tick >= last.Tick &&
            tick - last.Tick <= DoubleClickMs && last.Motion < 8;
        if (!twice) clicks[id] = (tick, 0);
        Tally(slot, tick, true, false, false, m =>
        {
            m.Buttons[button] = m.Buttons.GetValueOrDefault(button) + 1;
            if (twice) m.Doubles++;
        });
    }

    public void Motion(Hour slot, long tick, nint source, double distance, double vertical, double horizontal,
        double? screenPixels = null)
    {
        if (!Running || !options.Mouse || !double.IsFinite(distance + vertical + horizontal) ||
            distance < 0 || (screenPixels is double px && (!double.IsFinite(px) || px < 0)) ||
            (distance == 0 && vertical == 0 && horizontal == 0 && !(screenPixels > 0))) return;
        int drags = 0;
        if (distance > 0 && (down.Count > 0 || clicks.Count > 0))
        {
            for (var b = 0; b < 5; b++)
            {
                var id = (source, b);
                if (down.TryGetValue(id, out var d))
                {
                    down[id] = d + distance;
                    if (d < 6 && down[id] >= 6) drags++;
                }
                if (clicks.TryGetValue(id, out var c))
                {
                    if (tick - c.Tick > DoubleClickMs || c.Motion + distance >= 8) clicks.Remove(id);
                    else clicks[id] = (c.Tick, c.Motion + distance);
                }
            }
        }
        Tally(slot, tick, true, false, false, m =>
        {
            m.RawDistance += distance;
            if (screenPixels is double pixels) m.ScreenPixels = (m.ScreenPixels ?? 0) + pixels;
            m.Drags += drags;
            m.Up += Math.Max(vertical, 0);
            m.Down += Math.Max(-vertical, 0);
            m.Horizontal += Math.Abs(horizontal);
        });
    }
}
