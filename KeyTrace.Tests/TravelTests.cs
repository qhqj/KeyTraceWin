using System.Text;
using KeyTrace.Core;
using KeyTrace.Win;
using Microsoft.Data.Sqlite;

internal static partial class Program
{
    private static void TestTravel(string folder)
    {
        var travel = new CursorTravel();
        Check(travel.Step(1, 100, new(-2, -3)) == 0, "no first jump");
        Check(travel.Step(1, 101, new(1, 1)) == 5, "physical pixel distance across monitors");
        Check(travel.Step(1, 104, new(1, 1)) == 0, "clamped cursor");
        Check(travel.Step(1, 105, new(-2, -3)) == 5, "return trip adds distance");
        Check(travel.Step(2, 110, new(700, 500)) == 0 && travel.Step(2, 112, new(700, 507)) == 7, "mouse switch");
        Check(travel.Step(2, 3112, new(100, 0)) == 0, "expiry");
        Check(travel.Step(2, 3115, null) == null && travel.Step(2, 3119, new(500, 2)) == 0, "read failure");
        travel.Reset();
        Check(travel.Step(2, 3122, new(1, 1)) == 0, "pause clears cursor");

        var p = new Preferences { Consented = true, Enabled = true, GroupDevices = true };
        var count = new Counter(p);
        var device = new Hour(20240707, 13, "d-000000001234abcd");
        var all = device with { Device = "all" };
        count.Motion(device, 1, 1, 5, 0, 0, 25);
        Check(count.Pending.Count == 0, "no pixels before consent gate");
        count.Gate(true);
        count.Motion(device, 2, 1, 0, 0, 0, 15);
        count.Motion(device, 3, 1, 90, 0, 0, 0);
        count.Motion(device, 4, 1, 0, 0, 0, double.NaN);
        count.Motion(device, 5, 1, 0, 0, 0, -16);
        p.Mouse = false;
        count.Motion(device, 6, 1, 0, 0, 0, 3);
        p.Mouse = true;
        Check(count.Pending[all].RawDistance == 90 && count.Pending[all].ScreenPixels == 15 &&
              count.Pending[device].ScreenPixels == 15, "raw and pixels independent, no duplicates");
        string file = Path.Combine(folder, "old.sqlite");
        using (var old = new SqliteConnection($"Data Source={file};Pooling=False"))
        {
            old.Open();
            using var insert = old.CreateCommand();
            insert.CommandText = """
                CREATE TABLE hours (day INTEGER NOT NULL,hour INTEGER NOT NULL,device TEXT NOT NULL,
                    totals TEXT NOT NULL,PRIMARY KEY(day,hour,device)) WITHOUT ROWID;
                PRAGMA user_version=1;
                INSERT INTO hours VALUES(20240707,13,'all',@old);
                """;
            insert.Parameters.AddWithValue("@old", System.Text.Json.JsonSerializer.Serialize(new Metrics { RawDistance = 75 }, Data.Json));
            insert.ExecuteNonQuery();
        }
        using (var database = new Store(file))
        {
            Check(database.Read(Interval.All).Single().Totals.ScreenPixels == null, "old hours have no pixel samples");
            database.Flush(count);
            count.Motion(device, 12, 1, 5, 0, 0, 5);
            database.Flush(count);
        }
        using (var database = new Store(file))
        {
            var oldAndNew = database.Read(Interval.All, "all").Single();
            Check(oldAndNew.Totals.ScreenPixels == 20 && oldAndNew.Totals.RawDistance == 170, "preserve old counts and merge pixels");
            var json = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new Archive(1, [oldAndNew]), Data.Json);
            var records = Data.ReadArchive(new MemoryStream(json));
            Check(records.Single().Totals.ScreenPixels == 20, "pixel backup roundtrip");
            using var csv = new MemoryStream();
            Data.Csv(csv, records);
            Check(Encoding.UTF8.GetString(csv.ToArray()).Contains("distance_px,,20"), "px in CSV");
            Reject(() => Data.Validate(new Row(all, new Metrics { ScreenPixels = -2 })), "negative pixels");
            database.Restore(records);
            var total = new Summary();
            total.Include(all, database.Read(Interval.All).Single().Totals);
            Check(total.WithPending([new(all, new Metrics { ScreenPixels = 3 })]).Total.ScreenPixels == 23 &&
                total.Total.ScreenPixels == 20, "pixel summary overlay");
        }
        using var legacy = new SqliteConnection($"Data Source={file};Pooling=False");
        legacy.Open();
        using var cmd = legacy.CreateCommand();
        cmd.CommandText = "SELECT totals FROM hours";
        Check(!((string)cmd.ExecuteScalar()!).Contains("screenPixels"), "legacy strict JSON preserved");
        cmd.CommandText = "DELETE FROM hours; SELECT COUNT(*) FROM cursor_pixels";
        Check(Convert.ToInt32(cmd.ExecuteScalar()) == 0, "deleting statistics clears pixels too");
    }
}
