using Microsoft.Data.Sqlite;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KeyTrace.Core;

public static class Data
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        MaxDepth = 16
    };
    public static void Write(string path, Action<Stream> write)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                write(file);
                file.Flush(true);
            }
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static void Save<T>(string path, T value) => Write(path, s => JsonSerializer.Serialize(s, value, Json));
    public static Preferences Load(string path)
    {
        if (!File.Exists(path)) return new();
        using var file = File.OpenRead(path);
        if (file.Length > 1024 * 1024) throw new InvalidDataException("Preferences");
        var p = JsonSerializer.Deserialize<Preferences>(file, Json) ?? throw new InvalidDataException();
        if (p.Allowed == null || p.Bindings == null || p.Allowed.Any(id => !Chords.Valid(id)) ||
            p.Idle is < 1 or > 300 || p.SaveSeconds is < 5 or > 3600 || p.KeepDays is < 0 or > 36500 ||
            p.Palette is < 0 or > 3 || p.Values is < 0 or > 2 || p.Legends is < 0 or > 2 ||
            p.Theme is < 0 or > 2 || p.MouseDpi is < 0 or > 100000 || p.CustomColor is not { Length: 7 } ||
            p.CustomColor[0] != '#' || !p.CustomColor.Skip(1).All(char.IsAsciiHexDigit))
            throw new InvalidDataException("Preferences");
        p.Enabled &= p.Consented;
        return p;
    }

    private static bool ValidDevice(string? id) => id == "all" ||
        (id is { Length: 18 } && id.StartsWith("d-", StringComparison.Ordinal) && id.Skip(2).All(char.IsAsciiHexDigit));
    public static void Validate(Row row)
    {
        static bool Count(long n) => n is >= 0 and <= 100_000_000;
        static bool Amount(double n) => n is >= 0 and <= 1e13;
        if (row?.Totals is not { } m || m.Keys == null || m.Shortcuts == null || m.Buttons == null ||
            row.Slot.HourOfDay is < 0 or > 23 || !ValidDevice(row.Slot.Device) ||
            row.Slot.Day < 19000101 || !DateOnly.TryParseExact(row.Slot.Day.ToString(CultureInfo.InvariantCulture),
                "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ||
            !Count(m.Active) || !Count(m.Typing) || !Count(m.Mouse) || !Count(m.Peak) || !Count(m.Longest) ||
            !Count(m.Doubles) || !Count(m.Drags) || !Amount(m.Distance) || !Amount(m.RawDistance) ||
            (m.ScreenPixels is double pixels && !Amount(pixels)) ||
            !Amount(m.Up) || !Amount(m.Down) || !Amount(m.Horizontal) ||
            m.Keys.Any(p => p.Key is < 0 or > 511 || !Count(p.Value.Count) || !Count(p.Value.Repeats) ||
                !Count(p.Value.Releases) || p.Value.HeldMS is < 0 or > 100_000_000_000) ||
            m.Buttons.Any(p => p.Key is < 0 or > 63 || !Count(p.Value)) ||
            m.Shortcuts.Any(p => !Chords.Valid(p.Key) || !Count(p.Value)))
            throw new InvalidDataException("Invalid statistics");
    }
    public static List<Row> ReadArchive(Stream input)
    {
        if (input.Length > 128L * 1024 * 1024) throw new InvalidDataException("Backup > 128 MiB");
        var a = JsonSerializer.Deserialize<Archive>(input, Json);
        if (a is not { Version: 1, Records.Count: <= 400000 }) throw new InvalidDataException("Backup v1");
        HashSet<Hour> seen = [];
        foreach (var row in a.Records)
        {
            Validate(row);
            if (!seen.Add(row.Slot)) throw new InvalidDataException("Duplicate hour");
        }
        return a.Records;
    }
    public static void Csv(Stream output, IEnumerable<Row> rows)
    {
        using var writer = new StreamWriter(output, new UTF8Encoding(true), leaveOpen: true);
        writer.WriteLine("day,hour,device,metric,code,value");
        foreach (var (slot, m) in rows)
        {
            string prefix = $"{slot.Day},{slot.HourOfDay},{slot.Device},";
            void Metric(string name, double amount, int? code = null) =>
                writer.WriteLine(prefix + name + "," + code + "," + amount.ToString("R", CultureInfo.InvariantCulture));
            foreach (var (code, s) in m.Keys.OrderBy(p => p.Key))
            {
                Metric("key", s.Count, code);
                Metric("repeat", s.Repeats, code);
                Metric("held_ms", s.HeldMS, code);
                Metric("releases", s.Releases, code);
            }
            foreach (var (code, n) in m.Buttons) Metric("button", n, code);
            foreach (var (id, n) in m.Shortcuts) Metric("shortcut", n, id);
            Metric("double", m.Doubles);
            Metric("drag", m.Drags);
            Metric("active_s", m.Active);
            Metric("typing_s", m.Typing);
            Metric("mouse_s", m.Mouse);
            Metric("peak_kpm", m.Peak);
            Metric("longest_s", m.Longest);
            Metric("distance_raw", m.RawDistance);
            if (m.ScreenPixels is double pixels) Metric("distance_px", pixels);
            Metric("distance_pt", m.Distance);
            Metric("up", m.Up);
            Metric("down", m.Down);
            Metric("horizontal", m.Horizontal);
        }
    }
}

public sealed class Store : IDisposable
{
    private readonly SqliteConnection db;
    public Store(string path, bool openExisting = false)
    {
        db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Pooling = false, DefaultTimeout = 3,
            Mode = openExisting ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadWriteCreate
        }.ToString());
        db.Open();
        try
        {
            using var command = db.CreateCommand();
            command.CommandText = "PRAGMA user_version";
            if (Convert.ToInt64(command.ExecuteScalar()) > 1) throw new InvalidDataException("Newer database");
            command.CommandText = """
                PRAGMA synchronous=FULL;
                PRAGMA secure_delete=ON;
                PRAGMA temp_store=MEMORY;
                PRAGMA cache_size=-1024;
                """;
            command.ExecuteNonQuery();
            // The resident owns schema creation. Opening a panel must not write the database header.
            if (openExisting) return;
            command.CommandText = """
                PRAGMA journal_mode=DELETE;
                CREATE TABLE IF NOT EXISTS hours (
                    day INTEGER NOT NULL, hour INTEGER NOT NULL, device TEXT NOT NULL,
                    totals TEXT NOT NULL, PRIMARY KEY(day,hour,device)
                ) WITHOUT ROWID;
                CREATE TABLE IF NOT EXISTS cursor_pixels (
                    day INTEGER NOT NULL, hour INTEGER NOT NULL, device TEXT NOT NULL,
                    pixels REAL NOT NULL, PRIMARY KEY(day,hour,device)
                ) WITHOUT ROWID;
                CREATE TRIGGER IF NOT EXISTS delete_cursor_pixels AFTER DELETE ON hours BEGIN
                    DELETE FROM cursor_pixels WHERE day=OLD.day AND hour=OLD.hour AND device=OLD.device;
                END;
                PRAGMA user_version=1;
                """;
            command.ExecuteNonQuery();
        }
        catch { db.Dispose(); throw; }
    }
    public void Dispose() => db.Dispose();
    public string[] Devices()
    {
        using var command = db.CreateCommand();
        command.CommandText = "SELECT DISTINCT device FROM hours WHERE device <> 'all' ORDER BY device";
        using var reader = command.ExecuteReader();
        List<string> ids = [];
        while (reader.Read()) ids.Add(reader.GetString(0));
        return [.. ids];
    }
    public IEnumerable<Row> Read(Interval span, string? device = null)
    {
        using var command = db.CreateCommand();
        command.CommandText = "SELECT day,hour,device,totals,pixels FROM hours LEFT JOIN cursor_pixels USING(day,hour,device) WHERE day BETWEEN @a AND @b"
            + (device != null ? " AND device=@d" : "") + " ORDER BY day,hour,device";
        command.Parameters.AddWithValue("@a", Hour.Number(span.Start));
        command.Parameters.AddWithValue("@b", Hour.Number(span.End));
        if (device != null) command.Parameters.AddWithValue("@d", device);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var row = new Row(new(reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2)),
                JsonSerializer.Deserialize<Metrics>(reader.GetString(3), Data.Json)!);
            if (!reader.IsDBNull(4)) row.Totals.ScreenPixels = reader.GetDouble(4);
            Data.Validate(row);
            yield return row;
        }
    }
    public void Flush(Counter counter)
    {
        if (counter.Pending.Count == 0) return;
        var inserted = new HashSet<Hour>();
        Write(counter.Pending.Select(p => new Row(p.Key, p.Value)), false, inserted);
        // Publish the session changes only after the transaction has committed.
        counter.Session.Committed(counter.Pending, inserted);
        counter.Pending.Clear();
    }
    public void Restore(IEnumerable<Row> rows) => Write(rows, true);
    private void Write(IEnumerable<Row> rows, bool replace, HashSet<Hour>? inserted = null)
    {
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        if (replace)
        {
            cmd.CommandText = "DELETE FROM hours";
            cmd.ExecuteNonQuery();
        }
        var day = cmd.Parameters.Add("@a", SqliteType.Integer);
        var hour = cmd.Parameters.Add("@h", SqliteType.Integer);
        var device = cmd.Parameters.Add("@d", SqliteType.Text);
        var content = cmd.Parameters.Add("@m", SqliteType.Text);
        var pixels = cmd.Parameters.Add("@px", SqliteType.Real);
        foreach (var (slot, value) in rows)
        {
            day.Value = slot.Day;
            hour.Value = slot.HourOfDay;
            device.Value = slot.Device;
            var total = value;
            if (!replace)
            {
                cmd.CommandText = "SELECT totals,pixels FROM hours LEFT JOIN cursor_pixels USING(day,hour,device) WHERE day=@a AND hour=@h AND device=@d";
                using var previous = cmd.ExecuteReader();
                if (previous.Read())
                {
                    total = JsonSerializer.Deserialize<Metrics>(previous.GetString(0), Data.Json)!;
                    if (!previous.IsDBNull(1)) total.ScreenPixels = previous.GetDouble(1);
                    total.Add(value);
                }
                else inserted!.Add(slot);
            }
            Data.Validate(new(slot, total));
            content.Value = JsonSerializer.Serialize(total.WithoutPixels(), Data.Json);
            // v1.1 writes four positional columns and rejects unknown JSON fields. Keep both intact.
            cmd.CommandText = replace ? "INSERT INTO hours VALUES(@a,@h,@d,@m)" :
                "INSERT OR REPLACE INTO hours VALUES(@a,@h,@d,@m)";
            cmd.ExecuteNonQuery();
            if (total.ScreenPixels is double px)
            {
                pixels.Value = px;
                cmd.CommandText = "INSERT OR REPLACE INTO cursor_pixels VALUES(@a,@h,@d,@px)";
                cmd.ExecuteNonQuery();
            }
        }
        tx.Commit();
    }
    public int Delete(Interval span)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM hours WHERE day BETWEEN @a AND @b";
        cmd.Parameters.AddWithValue("@a", Hour.Number(span.Start));
        cmd.Parameters.AddWithValue("@b", Hour.Number(span.End));
        return cmd.ExecuteNonQuery();
    }
}

// SQLite owns the complete totals for hours created by this run. If a slot already
// existed at launch, only this session's increments belong in the live view.
public sealed class LiveSession
{
    private readonly HashSet<Hour> created = [];
    private readonly Dictionary<Hour, Metrics> overlaps = [];
    public int CreatedCount => created.Count;
    public int OverlapCount => overlaps.Count;
    public int Count => CreatedCount + OverlapCount;

    internal void Committed(Dictionary<Hour, Metrics> pending, HashSet<Hour> inserted)
    {
        created.UnionWith(inserted);
        foreach (var (slot, delta) in pending)
        {
            if (created.Contains(slot)) continue;
            if (!overlaps.TryGetValue(slot, out var live)) overlaps[slot] = live = new();
            live.Add(delta);
        }
    }

    public void Erase(Interval span)
    {
        created.RemoveWhere(slot => span.Covers(slot.Day));
        foreach (var slot in overlaps.Keys.Where(slot => span.Covers(slot.Day)).ToArray()) overlaps.Remove(slot);
    }

    public void Clear()
    {
        created.Clear();
        overlaps.Clear();
    }

    // Snapshots are requested only while a separate view needs the live session.
    public Hour[] CreatedHours() => [.. created];
    public Row[] OverlappingHours() => overlaps.Select(pair =>
    {
        var copy = new Metrics();
        copy.Add(pair.Value);
        return new Row(pair.Key, copy);
    }).ToArray();
    public void Load(Hour[] createdHours, Row[] overlappingHours)
    {
        Clear();
        created.UnionWith(createdHours);
        foreach (var row in overlappingHours)
        {
            if (created.Contains(row.Slot)) throw new InvalidDataException("Overlapping live session hours");
            overlaps.Add(row.Slot, row.Totals);
        }
    }

    // The caller overlays still-pending data exactly once after this committed summary.
    public Summary Read(Store store, Interval span, string device)
    {
        var summary = new Summary();
        int first = int.MaxValue, last = int.MinValue;
        foreach (var slot in created)
        {
            if (slot.Device != device || !span.Covers(slot.Day)) continue;
            first = Math.Min(first, slot.Day);
            last = Math.Max(last, slot.Day);
        }
        if (first <= last)
            foreach (var row in store.Read(new(Hour.Date(first), Hour.Date(last)), device))
                if (created.Contains(row.Slot)) summary.Include(row.Slot, row.Totals);
        foreach (var (slot, delta) in overlaps)
            if (slot.Device == device && span.Covers(slot.Day)) summary.Include(slot, delta);
        return summary;
    }
}
