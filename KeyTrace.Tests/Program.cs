using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KeyTrace.Core;
using KeyTrace.Win;

internal static partial class Program
{
    private static int checks;
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException("Failed: " + name);
        checks++;
    }
    private static void Reject(Action test, string name)
    {
        try { test(); }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or Microsoft.Data.Sqlite.SqliteException)
        { checks++; return; }
        throw new InvalidOperationException("Accepted: " + name);
    }
    [STAThread]
    private static int Main(string[] args)
    {
        string folder = Directory.CreateTempSubdirectory("KeyTrace-Unit-").FullName;
        try
        {
            TestLayout();
            TestCounter();
            TestDates();
            TestStorage(folder);
            TestSession(folder);
            TestTravel(folder);
            TestTray(folder);
            TestUpdates(folder);
            if (args.Contains("--release"))
            {
                var newer = ReleaseChannel.CheckAsync(CancellationToken.None).GetAwaiter().GetResult();
                Console.WriteLine($"Stable GitHub release check OK. Update available: {newer?.Version.ToString() ?? "no"}");
            }
            if (args.Contains("--download-test"))
            {
                var latest = ReleaseChannel.CheckAsync(CancellationToken.None, new Version(0, 0, 0)).GetAwaiter().GetResult()!;
                Console.WriteLine($"Testing download of {latest.FileName} ({latest.Size} bytes)");
                var stage = UpdateInstaller.Create(folder);
                ReleaseChannel.DownloadAsync(latest, stage.Stage, null, CancellationToken.None).GetAwaiter().GetResult();
                Check(UpdateInstaller.InstalledVersion(Path.Combine(stage.Stage, "KeyTrace.exe")) == latest.Version, "downloaded version");
                Console.WriteLine($"Download verified. SHA-256 {latest.Digest}");
                stage.Clean();
            }
            TestDesktopLogic();
            if (args.Contains("--detect")) Console.WriteLine("Layout hint: " + (RawInput.DetectKeyboard() ?? "unidentified"));
            if (!args.Contains("--core")) Visual(folder, args.FirstOrDefault(s => !s.StartsWith("--")), args.Contains("--native"));
            Console.WriteLine($"PASS {checks} checks. No system input collected.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
        finally
        {
            if (Path.GetDirectoryName(folder) == Path.TrimEndingDirectorySeparator(Path.GetTempPath()) &&
                Path.GetFileName(folder).StartsWith("KeyTrace-Unit-")) Directory.Delete(folder, true);
        }
    }

    private static void TestLayout()
    {
        var presets = Board.Presets();
        Check(presets.Count == 12, "12 presets");
        var full = presets.Single(b => b.Id == "full");
        Check(full.Keys.Length == 104 && full.Width > 22, "ANSI geometry");
        foreach (var board in presets)
        {
            board.Validate();
            var clone = Board.Read(new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(board, Data.Json)));
            Check(board.Keys.Length == clone.Keys.Length && board.Name == clone.Name, board.Id);
        }
        var air = presets.Single(b => b.Id == "air01");
        var m = new Metrics { Keys = { [122] = new(2), [259] = new(4), [49] = new(1) } };
        Check(air.Ranking(m).First() == (122, 6) && air.Fingers(m).Sum() == 7, "alias projection");
        Check(m.Presses == 7 && m.Count(122) == 2, "projection leaves raw totals");
        Reject(() => (full with { Keys = [full.Keys[0], full.Keys[0]] }).Validate(), "duplicate codes");
        Reject(() => (full with { Keys = [full.Keys[0], full.Keys[0] with { Code = 431 }] }).Validate(), "overlap");
        var edited = MainWindow.BindPhysicalKey(full, 0, 1);
        Check(edited.Keys.Single(k => k.Code == 1).Text == "A" && edited.Keys.Single(k => k.Code == 0).Text == "S", "physical key swap");
        Check(full.Keys.Single(k => k.Code == 1).Text == "S", "original preset immutable");
        var heat = new HeatScale([0, 1, 7, 10000], false);
        Check(heat.Max == 7 && heat.Level(10000) == 1 && heat.Level(0) == 0, "p95");
        Check(new HeatScale([1, 10, 31], true).Level(1) > .1, "log scale");
        int[] scans = [.. Enumerable.Range(1, 83), 87, 88];
        int[] ext = [0x1C, 0x1D, 0x35, 0x37, 0x38, 0x47, 0x48, 0x49, 0x4B, 0x4D, 0x4F, 0x50, 0x51, 0x52, 0x53, 0x5B, 0x5C, 0x5D];
        HashSet<int> mapped = [.. scans.Select(i => KeyCodes.Map(i, 0, 1)), .. ext.Select(i => KeyCodes.Map(i, 2, 1)), KeyCodes.Map(0x45, 4, 0x13)];
        Check(mapped.SetEquals(full.Keys.Select(k => k.Code)), "all 104 Windows positions");
        Check(KeyCodes.Map(0x1D, 0, 17) == 59 && KeyCodes.Map(0x1D, 2, 17) == 62, "left/right control");
        Check(KeyCodes.Map(0x1C, 2, 13) == 76 && KeyCodes.Map(0x1C, 0, 13) == 36, "numpad Enter");
        Check(KeyCodes.Map(1, 0, 255) == -1, "discard fake key");
        Check(RawInput.Group(@"HID#VID_38EE&PID_0004&MI_00#excluded", true) == "d-0000000138ee0004", "only VID PID and class");
        Check(RawInput.Group("no-model", false) == "all", "unidentified device");
    }

    private static void TestCounter()
    {
        var p = new Preferences();
        var c = new Counter(p);
        var slot = new Hour(20261231, 12, "all");
        void Key(int code, long at, bool up = false) => c.Key(slot, at, 1, code, up);
        c.Gate(true);
        Key(1, 20);
        c.Button(slot, 10, 0, 0, false);
        Check(!c.Running && c.Pending.Count == 0, "first run gated");
        p.Consented = p.Enabled = true;
        c.Gate(true);
        Key(0, 1100);
        Key(0, 1200);
        p.Repeats = true;
        Key(0, 1300);
        Key(0, 1420, true);
        var m = c.Pending[slot];
        Check(m.Keys[0] == new Stroke(1, 1, 320, 1), "repeats and hold");
        Check(c.Kpm("all", 60000) == 1 && c.Kpm("all", 61000) == 0, "rolling 60 seconds");
        Key(59, 70000); Key(8, 70200); Key(8, 70400, true);
        Check(m.Shortcuts.Count == 0, "chords default off");
        p.Shortcuts = true;
        Key(8, 71000); Key(8, 71500, true);
        Key(56, 72000); Key(8, 72500); Key(8, 72600, true);
        Check(m.Shortcuts.Single().Key == Chords.Id(8, Chords.Ctrl) && m.Shortcuts.Single().Value == 1, "exact combination");
        Check(!Chords.Valid(Chords.Id(49, Chords.Shift)), "shift alone invalid");
        c.Gate(false);
        var n = m.Presses;
        Key(1, 73000);
        Check(m.Presses == n && c.Kpm("all", 74000) == 0, "pause");
        c.Gate(true);
        Key(8, 75000);
        Check(m.Shortcuts.Single().Value == 1, "pause clears held modifiers");
        c.Button(slot, 75100, 1, 0, false);
        c.Button(slot, 75200, 1, 0, true);
        c.Button(slot, 75350, 1, 0, false);
        c.Motion(slot, 75380, 1, 10, 2, -3);
        c.Motion(slot, 75400, 1, 4, -1, 1);
        Check(m.Clicks == 2 && m.Doubles == 1 && m.Drags == 1, "double click and single drag");
        Check(m.Up == 2 && m.Down == 1 && m.Horizontal == 4 && m.RawDistance == 14, "wheel and motion");
        p.Mouse = false;
        c.Button(slot, 75440, 1, 2, false);
        Check(m.Clicks == 2, "mouse disabled");
        p.GroupDevices = true;
        var d = slot with { Device = "d-000000011234abcd" };
        c.Key(d, 76000, 2, 8, false);
        Check(m.Presses == n + 2 && c.Pending[d].Presses == 1, "device aggregation and simultaneous same key");
        Check(c.Session.Count == 0 && c.Pending[slot].Active > 0, "unsaved metrics reside only in pending");
        var c2 = new Counter(p);
        c2.Gate(true);
        foreach (int sec in new[] { 0, 2, 9, 48 }) c2.Key(slot, sec * 1000, 1, sec, false);
        Check(c2.Pending[slot].Active == 11 && c2.Pending[slot].Longest == 10, "idle spans");
    }

    private static void TestDates()
    {
        var d = new DateOnly(2024, 3, 1);
        var week = Interval.Resolve(Period.Week, d, default);
        Check(week.Start == new DateOnly(2024, 2, 26) && week.Days == 5, "Monday and leap day");
        Check(week.Previous!.Value.End == week.Start.AddDays(-1) && week.Previous.Value.Days == 5, "equal interval");
        Check(Interval.Year(2024).Days == 366 && Interval.All.Previous == null, "calendar range");
        var s = new Summary();
        foreach (int day in new[] { 20240228, 20240229, 20240301, 20240308 }) s.Include(new(day, 3, "all"), new() { Active = 1, Keys = { [0] = new(1) } });
        Check(s.Streak() == 3 && s.Weekdays[4] == 2 && s.Hours[3] == 4, "streak, weekdays and hours");
    }

    private static void TestStorage(string folder)
    {
        string file = Path.Combine(folder, "test.sqlite");
        var slot = new Hour(20240612, 18, "all");
        var p = new Preferences { Consented = true, Enabled = true };
        var c = new Counter(p);
        c.Gate(true);
        c.Key(slot, 1100, 1, 49, false);
        using (var a = new Store(file))
        {
            a.Flush(c);
            Check(c.Pending.Count == 0 && c.Session.Read(a, Interval.All, "all").Total.Presses == 1, "flush preserves session");
            c.Key(slot, 1300, 1, 49, true);
            c.Key(slot, 2200, 1, 1, false);
            a.Flush(c);
        }
        using var store = new Store(file);
        var records = store.Read(Interval.All).ToList();
        Check(records.Single().Totals.Presses == 2 && records[0].Totals.Keys[49].HeldMS == 200, "reopen and merge same hour");
        var archive = new Archive(1, records);
        var json = JsonSerializer.Serialize(archive, Data.Json);
        Check(json.IndexOf("\"1\":", StringComparison.Ordinal) < json.IndexOf("\"49\":", StringComparison.Ordinal), "key ordering independent of press order");
        Check(json.Contains("\"hour\":18") && json.Contains("\"heldMS\":200") && !json.Contains("hourOfDay"), "v1 field names");
        var roundtrip = Data.ReadArchive(new MemoryStream(Encoding.UTF8.GetBytes(json)));
        Check(roundtrip.Count == 1 && roundtrip[0].Slot == slot, "archive round trip");
        const string swift = """{"version":1,"records":[{"slot":{"day":20240101,"hour":15,"device":"all"},"totals":{"keys":{"8":{"count":4,"repeats":3,"releases":2,"heldMS":250}},"buttons":{"0":9},"shortcuts":{"520":4},"distance":35.2,"active":4,"typing":1,"mouse":4,"peak":1,"longest":1,"drags":0,"doubles":0,"up":0,"down":0,"horizontal":0}}]}""";
        var sample = Data.ReadArchive(new MemoryStream(Encoding.UTF8.GetBytes(swift))).Single();
        Check(sample.Totals.Presses == 4 && sample.Totals.Distance == 35.2 && sample.Totals.RawDistance == 0, "Swift schema");
        Reject(() => Data.ReadArchive(new MemoryStream(Encoding.UTF8.GetBytes(swift.Replace("20240101", "20240231")))), "bad date");
        Reject(() => Data.ReadArchive(new MemoryStream(Encoding.UTF8.GetBytes(swift.Replace("\"peak\":1,", "")))), "missing metric");
        Reject(() => Data.ReadArchive(new MemoryStream(Encoding.UTF8.GetBytes(swift.Replace("\"peak\":1,", "\"peak\":1,\"peak\":2,")))), "duplicate field");
        Reject(() => Data.ReadArchive(new MemoryStream(Encoding.UTF8.GetBytes(swift.Replace("\"count\":4", "\"count\":-1")))), "negative count");
        Reject(() => Data.ReadArchive(new MemoryStream(Encoding.UTF8.GetBytes(swift.Replace("\"all\"", "\"=NOW()\"")))), "unsafe device");
        Reject(() => store.Restore([sample, sample]), "SQL rollback on duplicate");
        Check(store.Read(Interval.All).Single().Slot == slot, "old records survive failed restore");
        store.Restore([sample]);
        Check(store.Read(Interval.All).Single().Totals.Presses == 4, "valid restore");
        using var stream = new MemoryStream();
        Data.Csv(stream, store.Read(Interval.All));
        Check(Encoding.UTF8.GetString(stream.ToArray()).Contains("20240101,15,all,key,8,4"), "CSV");
        Check(store.Delete(Interval.Year(2024)) == 1 && !store.Read(Interval.All).Any(), "delete range");

        using var state = new Workspace(folder);
        state.ShowExample(true);
        Check(state.Stats(Interval.All).Total.Presses > 0 && !state.Counter.Running && !state.Database.Read(Interval.All).Any(), "demo isolated");
        state.ShowExample(false);
        Check(state.Stats(Interval.All).Total.Presses == 0, "exit demo");
        state.P.Enabled = state.P.Consented = true;
        state.Counter.Gate(true);
        state.Counter.Key(slot, 2200, 1, 1, false);
        Check(state.Stats(Interval.All).Total.Presses == 1 && state.Stats(Interval.All).Total.Presses == 1, "pending overlay once");
        state.Flush();
        state.Counter.Key(slot, 2300, 1, 0, false);
        Check(state.Stats(Interval.All).Daily.Values.Single().Presses == 2 && state.Stats(Interval.All).Total.Presses == 2, "cached daily overlay");
        state.Delete(Interval.All);
        Check(state.Counter.Session.Count == 0, "delete removes session");
    }

    private static void Visual(string folder, string? output, bool native)
    {
        // Pumping real HWND messages must never start the production single-instance/profile logic.
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources = new ResourceDictionary { Source = new Uri("/KeyTrace;component/Styles.xaml", UriKind.Relative) };
        TestSetup(folder);
        if (output != null) Directory.CreateDirectory(output);
        using var state = new Workspace(Path.Combine(folder, "visual"));
        state.P.Theme = 1;
        var w = new MainWindow(state, testing: true) { Width = 1240, Height = 888, ShowInTaskbar = false };
        void Shot(string name, int width = 1240, int height = 860)
        {
            var root = (FrameworkElement)w.Content;
            root.Width = width;
            root.Height = height;
            root.BackgroundIfPanel();
            var bitmap = Export.Render(root, 1);
            Check(bitmap.PixelWidth == width && bitmap.PixelHeight == height, name);
            if (output != null) Data.Write(Path.Combine(output, name + ".png"), s => Export.Png(bitmap, s));
        }
        state.P.Consented = true;
        w.Navigate(0);
        Shot("upgrade");
        state.P.AutoLayout = true;
        state.DetectedLayout = "tkl";
        w.Navigate(5);
        Shot("match-tkl");
        w.Navigate(7);
        Shot("updates", 1240, 670);
        state.P.AutoLayout = state.P.Consented = false;
        state.DetectedLayout = null;
        w.Navigate(0);
        Shot("welcome");
        var demo = Tree((FrameworkElement)w.Content).OfType<Button>().Single(b => b.Content as string == "查看示例");
        demo.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(state.Demo && !state.Counter.Running, "demo button");
        for (int i = 0; i < 8; i++) { w.Navigate(i); Shot("page-" + i); }
        w.Navigate(4);
        Shot("today-trends");
        var period = Tree((FrameworkElement)w.Content).OfType<ComboBox>().First();
        period.SelectedIndex = (int)Period.ThirtyDays;
        Shot("trends", 1240, 1090);
        Check(Tree((FrameworkElement)w.Content).OfType<ComboBox>().First().SelectedIndex == (int)Period.ThirtyDays, "period selection");
        Tree((FrameworkElement)w.Content).OfType<ComboBox>().First().SelectedIndex = (int)Period.Today;
        foreach (var board in state.Boards)
        {
            state.P.Board = board.Id;
            w.Navigate(0);
            Shot("layout-" + board.Id, 970, 730);
        }
        state.P.Board = "air01";
        state.P.Legends = 2;
        state.P.English = true;
        state.P.Theme = 2;
        for (int i = 0; i < 8; i++) { w.Navigate(i); Shot("dark-" + i, 1160, 912); }
        state.P.Board = "full";
        state.P.Theme = 1;
        state.P.English = false;
        w.Navigate(0);
        var heat = Export.Render(w.Printable(false), 3);
        Check(heat.PixelWidth == 3300, "3x export");
        w.Navigate(6);
        var report = Export.Render(w.Printable(true), 3);
        using var pdf = new MemoryStream();
        Export.Pdf(report, pdf);
        Check(pdf.Length > 10_000 && Encoding.ASCII.GetString(pdf.ToArray()[..8]) == "%PDF-1.4", "PDF export");
        if (output != null)
        {
            File.WriteAllBytes(Path.Combine(output, "year.pdf"), pdf.ToArray());
            Data.Write(Path.Combine(output, "heat.png"), s => Export.Png(heat, s));
        }
        w.Close();
        if (native) NativeWindows(folder, output);
        app.Shutdown();
    }
    private static void BackgroundIfPanel(this FrameworkElement root)
    {
        if (root is Panel panel) panel.Background = Skin.Get("Canvas");
    }
    private static IEnumerable<DependencyObject> Tree(DependencyObject element)
    {
        yield return element;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            foreach (var child in Tree(VisualTreeHelper.GetChild(element, i))) yield return child;
    }
}
