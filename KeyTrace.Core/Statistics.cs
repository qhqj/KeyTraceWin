using System.Text.Json.Serialization;

namespace KeyTrace.Core;

// Archive v1 uses the same numeric key codes and civil-hour keys as the macOS app.
public readonly record struct Hour(int Day, int HourOfDay, string Device)
{
    [JsonPropertyName("hour")] public int HourOfDay { get; init; } = HourOfDay;
    public static Hour At(DateTime local, string device = "all") =>
        new(local.Year * 10000 + local.Month * 100 + local.Day, local.Hour, device);
    public static int Number(DateOnly date) => date.Year * 10000 + date.Month * 100 + date.Day;
    public static DateOnly Date(int day) => new(day / 10000, day / 100 % 100, day % 100);
}
public record Row(Hour Slot, Metrics Totals);
public record Archive(int Version, List<Row> Records);

public record struct Stroke(long Count, [property: JsonRequired] long Repeats = 0,
    [property: JsonRequired] long HeldMS = 0, [property: JsonRequired] long Releases = 0)
{
    public static Stroke operator +(Stroke a, Stroke b) =>
        new(a.Count + b.Count, a.Repeats + b.Repeats, a.HeldMS + b.HeldMS, a.Releases + b.Releases);
}

public sealed class Metrics
{
    // Serialize by numeric identifier. Dictionary insertion order could reveal first-use order.
    [JsonRequired] public SortedDictionary<int, Stroke> Keys { get; init; } = [];
    [JsonRequired] public SortedDictionary<int, long> Buttons { get; init; } = [];
    [JsonRequired] public SortedDictionary<int, long> Shortcuts { get; init; } = [];
    [JsonRequired] public long Drags { get; set; }
    [JsonRequired] public long Doubles { get; set; }
    [JsonRequired] public double Distance { get; set; } // Quartz points, if present in a Mac backup
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double RawDistance { get; set; } // Relative Windows mouse counts
    // Null means this hour predates screen travel or no cursor sample was available.
    public double? ScreenPixels { get; set; }
    internal Metrics WithoutPixels()
    {
        var copy = (Metrics)MemberwiseClone();
        copy.ScreenPixels = null;
        return copy;
    }
    [JsonRequired] public double Up { get; set; }
    [JsonRequired] public double Down { get; set; }
    [JsonRequired] public double Horizontal { get; set; }
    [JsonRequired] public long Active { get; set; }
    [JsonRequired] public long Typing { get; set; }
    [JsonRequired] public long Mouse { get; set; }
    [JsonRequired] public long Peak { get; set; }
    [JsonRequired] public long Longest { get; set; }

    [JsonIgnore] public long Presses => Keys.Values.Sum(s => s.Count);
    [JsonIgnore] public long Clicks => Buttons.Values.Sum();
    [JsonIgnore] public long Repeats => Keys.Values.Sum(s => s.Repeats);
    [JsonIgnore] public double Average => Typing == 0 ? 0 : 60.0 * Presses / Typing;
    public long Count(int code) => Keys.GetValueOrDefault(code).Count;

    public void Add(Metrics other)
    {
        foreach (var (k, v) in other.Keys) Keys[k] = Keys.GetValueOrDefault(k) + v;
        foreach (var (k, v) in other.Shortcuts) Shortcuts[k] = Shortcuts.GetValueOrDefault(k) + v;
        foreach (var (k, v) in other.Buttons) Buttons[k] = Buttons.GetValueOrDefault(k) + v;
        Drags += other.Drags;
        Doubles += other.Doubles;
        Distance += other.Distance;
        RawDistance += other.RawDistance;
        if (other.ScreenPixels is double pixels) ScreenPixels = (ScreenPixels ?? 0) + pixels;
        Up += other.Up;
        Down += other.Down;
        Horizontal += other.Horizontal;
        Active += other.Active;
        Typing += other.Typing;
        Mouse += other.Mouse;
        Peak = Math.Max(Peak, other.Peak);
        Longest = Math.Max(Longest, other.Longest);
    }
}

public enum Period { Session, Today, Yesterday, SevenDays, ThirtyDays, Week, Month, Year, All, Custom }
public readonly record struct Interval(DateOnly Start, DateOnly End)
{
    public static Interval All => new(new(1900, 1, 1), DateOnly.MaxValue);
    public static Interval Year(int year) => new(new(year, 1, 1), new(year, 12, 31));
    public static Interval Ordered(DateOnly a, DateOnly b) => a <= b ? new(a, b) : new(b, a);
    public static Interval Resolve(Period period, DateOnly today, Interval custom) => period switch
    {
        Period.Yesterday => new(today.AddDays(-1), today.AddDays(-1)),
        Period.SevenDays => new(today.AddDays(-6), today),
        Period.ThirtyDays => new(today.AddDays(-29), today),
        Period.Week => new(today.AddDays(-((int)today.DayOfWeek + 6) % 7), today),
        Period.Month => new(new(today.Year, today.Month, 1), today),
        Period.Year => new(new(today.Year, 1, 1), today),
        Period.All or Period.Session => All,
        Period.Custom => custom,
        _ => new(today, today)
    };
    [JsonIgnore] public int Days => End.DayNumber - Start.DayNumber + 1;
    [JsonIgnore] public Interval? Previous => Start.DayNumber - Days < All.Start.DayNumber
        ? null : new(Start.AddDays(-Days), Start.AddDays(-1));
    public bool Covers(int day) => Hour.Number(Start) <= day && day <= Hour.Number(End);
}

public sealed class Summary
{
    public Metrics Total { get; } = new();
    public long[] Hours { get; } = new long[24];
    public long[] Clicks { get; } = new long[24];
    public long[] Active { get; } = new long[24];
    public long[] Weekdays { get; } = new long[7];
    public SortedDictionary<DateOnly, Metrics> Daily { get; } = [];
    // Only days receiving a pending update need a deep copy.
    public Summary WithPending(IEnumerable<KeyValuePair<Hour, Metrics>> changes)
    {
        var copy = new Summary();
        copy.Total.Add(Total);
        Hours.CopyTo(copy.Hours, 0);
        Clicks.CopyTo(copy.Clicks, 0);
        Active.CopyTo(copy.Active, 0);
        Weekdays.CopyTo(copy.Weekdays, 0);
        foreach (var pair in Daily) copy.Daily.Add(pair.Key, pair.Value);
        foreach (var (slot, m) in changes)
        {
            var day = Hour.Date(slot.Day);
            if (Daily.TryGetValue(day, out var old) && ReferenceEquals(copy.Daily[day], old))
            {
                copy.Daily[day] = new();
                copy.Daily[day].Add(old);
            }
            copy.Include(slot, m);
        }
        return copy;
    }
    public void Include(Hour slot, Metrics data)
    {
        Total.Add(data);
        var day = Hour.Date(slot.Day);
        if (!Daily.TryGetValue(day, out var aggregate)) Daily[day] = aggregate = new();
        aggregate.Add(data);
        var hits = data.Presses;
        Hours[slot.HourOfDay] += hits;
        Clicks[slot.HourOfDay] += data.Clicks;
        Active[slot.HourOfDay] += data.Active;
        Weekdays[((int)day.DayOfWeek + 6) % 7] += hits;
    }
    public int Streak()
    {
        int best = 0, run = 0, previous = -2;
        foreach (var (date, m) in Daily)
        {
            if (m.Active <= 0) continue;
            run = date.DayNumber == previous + 1 ? run + 1 : 1;
            best = Math.Max(run, best);
            previous = date.DayNumber;
        }
        return best;
    }
}

public static class Chords
{
    public const int Win = 1, Ctrl = 2, Alt = 4, Shift = 8;
    public static int Modifier(int code) => code switch
    {
        55 or 54 => Win, 59 or 62 => Ctrl, 58 or 61 => Alt, 56 or 60 => Shift, _ => 0
    };
    public static int Id(int code, int flags) => flags * 512 + code;
    public static bool Valid(int id) =>
        id / 512 is >= 1 and <= 15 && (id / 512 & 7) != 0 && id % 512 < 256 && Modifier(id % 512) == 0;
    public static HashSet<int> Defaults() => [.. new[] { 8, 9, 7, 6, 1, 0, 3, 13 }.Select(c => Id(c, Ctrl)), Id(48, Alt), Id(14, Win)];
}

public sealed class Preferences
{
    public bool English { get; set; }
    public bool Consented { get; set; }
    public bool Enabled { get; set; }
    public bool Mouse { get; set; } = true;
    public bool Repeats { get; set; }
    public bool Shortcuts { get; set; }
    public bool GroupDevices { get; set; }
    public HashSet<int> Allowed { get; set; } = Chords.Defaults();
    public int Idle { get; set; } = 15;
    public int SaveSeconds { get; set; } = 60;
    public int KeepDays { get; set; }
    public string Board { get; set; } = "full";
    public bool AutoLayout { get; set; }
    public bool ManualLayout { get; set; }
    public bool QuickSetupSeen { get; set; }
    public Dictionary<string, string> Bindings { get; set; } = [];
    public int Theme { get; set; }
    public int Palette { get; set; }
    public string CustomColor { get; set; } = "#326AC1";
    public bool Logarithmic { get; set; } = true;
    public int Legends { get; set; } = 1;
    public int Values { get; set; } = 1;
    public int MouseDpi { get; set; }
    public string T(string zh, string en) => English ? en : zh;
}
