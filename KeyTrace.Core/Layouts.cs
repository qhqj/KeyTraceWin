using System.Text.Json;
using System.Text.Json.Serialization;

namespace KeyTrace.Core;

public record Cap(int Code, string Label, double X, double Y, double W, double H, int Finger,
    string? Win = null, int[]? Aliases = null, string? Alternate = null, bool? Firmware = null)
{
    [JsonIgnore] public string Text => Win ?? (Code == 50 && Label == "~" ? "`" : Label);
    public string Legend(int style)
    {
        if (style == 0) return "";
        const string basic = "`1234567890-=[]\\;',./";
        const string shifted = "~!@#$%^&*()_+{}|:\"<>?";
        if (style == 2 && Text.Length == 1 && !KeyCodes.IsNumpad(Code) && basic.IndexOf(Text[0]) is int i && i >= 0)
            return $"{Text} {shifted[i]}";
        return Text;
    }
    public Stroke StrokeIn(Metrics m)
    {
        var s = m.Keys.GetValueOrDefault(Code);
        if (Aliases != null) foreach (var alias in Aliases) s += m.Keys.GetValueOrDefault(alias);
        return s;
    }
}
public record Board(string Id, string Name, Cap[] Keys)
{
    [JsonIgnore] public double Width => Keys.Max(k => k.X + k.W);
    [JsonIgnore] public double Height => Keys.Max(k => k.Y + k.H);

    public static List<Board> Presets()
    {
        var lib = typeof(Board).Assembly;
        return lib.GetManifestResourceNames().Where(n => n.EndsWith(".json")).Order()
            .Select(n =>
            {
                using var input = lib.GetManifestResourceStream(n)!;
                return Read(input);
            }).ToList();
    }

    public static Board Read(Stream input)
    {
        if (input.Length > 256 * 1024) throw new InvalidDataException("Layout > 256 KiB");
        var board = JsonSerializer.Deserialize<Board>(input, Data.Json) ?? throw new InvalidDataException();
        board.Validate();
        return board;
    }
    public void Validate()
    {
        static bool LabelOk(string? s, int length) => !string.IsNullOrWhiteSpace(s) &&
            s.Length <= length && !s.Any(char.IsControl);
        if (!LabelOk(Name, 64) || !LabelOk(Id, 80) || Keys is not { Length: > 0 and <= 180 })
            throw new InvalidDataException("Layout");
        HashSet<int> used = [];
        for (var i = 0; i < Keys.Length; i++)
        {
            var k = Keys[i];
            if (k is null || k.Code is < 0 or > 511 || !used.Add(k.Code) || !LabelOk(k.Label, 18) ||
                (k.Win != null && !LabelOk(k.Win, 18)) || k.Finger is < 0 or > 9 ||
                k.X is not (>= 0 and <= 40) || k.Y is not (>= 0 and <= 14) ||
                k.W is not (>= .4 and <= 12) || k.H is not (>= .4 and <= 6) ||
                k.Aliases?.Length > 12 || k.Alternate?.Length > 48 ||
                k.Aliases?.Any(c => c is < 0 or > 511 || !used.Add(c)) == true)
                throw new InvalidDataException($"Key #{i + 1}");
            for (int j = 0; j < i; j++)
            {
                var o = Keys[j];
                if (Math.Min(k.X + k.W, o.X + o.W) - Math.Max(k.X, o.X) > .001 &&
                    Math.Min(k.Y + k.H, o.Y + o.H) - Math.Max(k.Y, o.Y) > .001)
                    throw new InvalidDataException($"Overlap #{o.Code} / #{k.Code}");
            }
        }
    }
    public long[] Fingers(Metrics m)
    {
        long[] result = new long[10];
        foreach (var cap in Keys) result[cap.Finger] += cap.StrokeIn(m).Count;
        return result;
    }
    public IEnumerable<(int Code, long Count)> Ranking(Metrics m)
    {
        var counts = m.Keys.ToDictionary(p => p.Key, p => p.Value.Count);
        foreach (var k in Keys.Where(k => k.Aliases != null))
            foreach (var alias in k.Aliases!)
                if (counts.Remove(alias, out long n)) counts[k.Code] = counts.GetValueOrDefault(k.Code) + n;
        return counts.Where(p => p.Value > 0).OrderByDescending(p => p.Value).ThenBy(p => p.Key)
            .Select(p => (p.Key, p.Value));
    }
    public string Label(int code)
    {
        var name = Keys.FirstOrDefault(k => k.Code == code)?.Text ?? KeyCodes.Fallback(code);
        if (KeyCodes.IsNumpad(code) && code != 71) return "Num " + name;
        return code switch
        {
            55 or 56 or 58 or 59 => "L " + name,
            54 or 60 or 61 or 62 => "R " + name,
            _ => name
        };
    }
    public string Chord(int id)
    {
        int flags = id / 512;
        return ((flags & 2) != 0 ? "Ctrl + " : "") + ((flags & 4) != 0 ? "Alt + " : "")
            + ((flags & 8) != 0 ? "Shift + " : "") + ((flags & 1) != 0 ? "Win + " : "") + Label(id % 512);
    }
}
public sealed class HeatScale(IEnumerable<long> counts, bool logarithmic)
{
    private static double Threshold(IEnumerable<long> counts)
    {
        var sorted = counts.Where(n => n > 0).Order().ToArray();
        return sorted.Length == 0 ? 1 : sorted[(int)((sorted.Length - 1) * .95)];
    }
    public double Max { get; } = Threshold(counts);
    public double Level(long count) => count <= 0 ? 0 :
        Math.Min(1, logarithmic ? Math.Log(1 + count) / Math.Log(1 + Max) : count / Max);
}
