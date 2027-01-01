using KeyTrace.Core;

namespace KeyTrace.Win;

internal sealed partial class Workspace : IDisposable
{
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);
    public string Folder { get; }
    private string SettingsPath => Path.Combine(Folder, "preferences.json");
    public Preferences P => Counter.Options;
    public ResidentLink? Remote { get; set; }
    public long Epoch { get; private set; }
    public long Revision => Remote?.Revision ?? Counter.Revision;
    public Store Database { get; }
    public Counter Counter { get; }
    public List<Board> Boards { get; }
    public List<string> Warnings { get; } = [];
    public string Device { get; set; } = "all";
    public string? DetectedLayout { get; set; }
    public string DefaultLayout => P.AutoLayout && !Demo ? DetectedLayout ?? P.Board : P.Board;
    public Board Board => Boards.FirstOrDefault(b => b.Id == P.Bindings.GetValueOrDefault(Device, DefaultLayout))
        ?? Boards.Single(b => b.Id == "full");
    private readonly Dictionary<(Interval, string, bool), Summary> cache = [];
    private List<Row>? examples;
    public string[] Connected { get; set; } = [];
    public bool Demo => examples != null;

    public Workspace(string folder, bool resident = false, Preferences? initial = null)
    {
        Folder = folder;
        Directory.CreateDirectory(folder);
        try { Counter = new(initial ?? Data.Load(SettingsPath)); }
        catch (Exception e)
        {
            Warnings.Add(e.Message);
            File.Move(SettingsPath, SettingsPath + "." + DateTime.Now.Ticks + ".bak");
            Counter = new(new());
        }
        Database = new(Path.Combine(Folder, "statistics.sqlite"), openExisting: initial != null);
        Boards = resident ? [] : Board.Presets();
        if (resident) return;
        var layouts = Path.Combine(Folder, "Layouts");
        if (!Directory.Exists(layouts)) return;
        foreach (var file in Directory.EnumerateFiles(layouts, "*.json").Order())
        {
            try
            {
                using var input = File.OpenRead(file);
                var board = Board.Read(input);
                if (Boards.All(b => b.Id != board.Id)) Boards.Add(board);
            }
            catch (Exception e) { Warnings.Add($"{Path.GetFileName(file)} · {e.Message}"); }
        }
    }
    public void Dispose()
    {
        Remote?.Dispose();
        Database.Dispose();
    }
    public void Save()
    {
        if (Remote != null) Remote.Send(Operation.Save, P);
        else Data.Save(SettingsPath, P);
    }
    public void Assign(Board board)
    {
        if (Device == "all")
        {
            P.Board = board.Id;
            P.ManualLayout = true;
            P.AutoLayout = false;
        }
        else P.Bindings[Device] = board.Id;
        Save();
    }
    public void AddBoard(Board board)
    {
        board = board with { Id = Guid.NewGuid().ToString("N") };
        board.Validate();
        string layouts = Path.Combine(Folder, "Layouts");
        Directory.CreateDirectory(layouts);
        Data.Save(Path.Combine(layouts, board.Id + ".json"), board);
        Boards.Add(board);
        Assign(board);
    }
    public void Flush()
    {
        if (Remote != null) { Remote.Send(Operation.Flush); return; }
        if (Counter.Pending.Count == 0) return;
        var trayCommit = PendingTrayCommit();
        Database.Flush(Counter);
        Epoch++;
        ApplyTrayCommit(trayCommit);
        cache.Clear();
    }
    public void Delete(Interval span)
    {
        if (Remote != null) { Remote.Send(Operation.Delete, range: span); return; }
        Flush();
        Database.Delete(span);
        Epoch++;
        Counter.Session.Erase(span);
        InvalidateTray();
        Counter.Gate(Counter.Running);
        cache.Clear();
    }
    public void ApplyRetention()
    {
        if (P.KeepDays > 0) Delete(new(Interval.All.Start, Today.AddDays(-P.KeepDays)));
    }
    public void Restore(List<Row> rows)
    {
        if (Counter.Running || Demo) throw new InvalidOperationException();
        Flush();
        Database.Restore(rows);
        Remote?.Send(Operation.Restored);
        Device = "all";
        ResetHistory();
    }
    internal void ResetHistory()
    {
        Epoch++;
        InvalidateTray();
        Counter.Session.Clear();
        cache.Clear();
    }

    public string[] Devices() => Demo ? ["all"] : ["all", .. Database.Devices()
        .Concat(P.GroupDevices ? Connected : [])
        .Concat(Counter.Pending.Keys.Select(k => k.Device)).Where(d => d != "all").Distinct().Order()];
    public string DeviceName(string id) => id == "all" ? P.T("全部设备", "All devices") :
        (id.StartsWith("d-00000001") ? P.T("键盘", "Keyboard") :
            id.StartsWith("d-00000002") ? P.T("鼠标", "Mouse") : P.T("设备", "Device")) + $"  {id[^8..^4]}:{id[^4..]}";
    public void DropCache() => cache.Clear();
    public Summary Stats(Interval span, bool session = false, string? device = null)
    {
        device ??= Device;
        bool live = session && !Demo;
        Summary? result;
        while (!cache.TryGetValue((span, device, live), out result))
        {
            if (cache.Count >= 8) cache.Clear();
            result = live ? Counter.Session.Read(Database, span, device) : new Summary();
            if (!live)
                foreach (var row in Rows(span, device)) result.Include(row.Slot, row.Totals);
            // A resident commit during the SQLite read would count the same pending hour twice.
            if (!Demo && Remote != null && Remote.Send(Operation.Stamp).Epoch != Remote.Epoch)
            {
                Remote.Send(Operation.Refresh);
                continue;
            }
            cache[(span, device, live)] = result;
            break;
        }
        if (Demo || Counter.Pending.Count == 0) return result;
        return result.WithPending(Counter.Pending.Where(p => p.Key.Device == device && span.Covers(p.Key.Day)));
    }
    public IEnumerable<Row> Rows(Interval span, string? device = null) => examples == null
        ? Database.Read(span, device)
        : examples.Where(r => span.Covers(r.Slot.Day) && (device == null || r.Slot.Device == device));
    public void ShowExample(bool enabled)
    {
        if (Counter.Running) throw new InvalidOperationException();
        Device = "all";
        cache.Clear();
        examples = enabled ? ExampleData.Create(Today) : null;
        InvalidateTray();
    }
}

// Example statistics are generated directly as aggregates. No input messages are sent.
internal static class ExampleData
{
    public static List<Row> Create(DateOnly today)
    {
        var random = new Random(871);
        List<Row> rows = [];
        int[] codes = [49, 14, 8, 1, 0, 45, 31, 51, 9, 59, 36, 17, 2, 32, 38, 15, 4, 34, 3,
            11, 40, 37, 12, 13, 5, 6, 7, 16, 46, 35, 48, 56, 60, 18, 19, 20, 21, 23, 22,
            26, 28, 25, 29, 41, 43, 47, 44, 39, 123, 124, 125, 126, 55, 58, 53, 122, 96, 27, 24, 116, 121, 115, 117, 114, 119];
        for (int offset = 0; offset < 365; offset++)
        {
            var day = today.AddDays(-offset);
            if (offset > 0 && random.Next(7) == 0) continue;
            foreach (int hour in new[] { 8, 9, 10, 11, 13, 14, 15, 16, 17, 19, 20, 21, 22 })
            {
                if (offset > 0 && random.Next(5) == 0) continue;
                var scale = (hour is 8 or 13 or 19 or 22 ? .24 : 1) * (.3 + random.NextDouble());
                var m = new Metrics
                {
                    Peak = random.Next(42, 165), Active = (int)(1230 * scale), Mouse = (int)(610 * scale),
                    Typing = (int)(940 * scale), Longest = (int)(270 * scale), RawDistance = 150000 * scale,
                    ScreenPixels = Math.Round(127000 * scale),
                    Up = (int)(98 * scale), Down = (int)(167 * scale), Horizontal = (int)(11 * scale),
                    Drags = random.Next(9, 26), Doubles = random.Next(3, 9)
                };
                for (int i = 0; i < codes.Length; i++)
                {
                    var n = (int)(scale * random.Next(55, 205) / Math.Pow(i + 1, 1.07));
                    if (n > 0) m.Keys[codes[i]] = new(n, n / 10, n * random.Next(48, 190), n);
                }
                for (int i = 0; i < 5; i++) m.Buttons[i] = (long)(176 * scale / Math.Pow(4, i));
                foreach (int id in Chords.Defaults().Take(6)) m.Shortcuts[id] = random.Next(1, 9);
                rows.Add(new(new(Hour.Number(day), hour, "all"), m));
            }
        }
        return rows;
    }
}
