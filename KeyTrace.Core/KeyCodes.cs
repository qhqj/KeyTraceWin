namespace KeyTrace.Core;

public static class KeyCodes
{
    // Set 1 physical positions -> KeyTrace layout IDs. No conversion to typed characters.
    private static readonly int[] Base =
    [
        -1, 53, 18, 19, 20, 21, 23, 22, 26, 28, 25, 29, 27, 24, 51, 48,
        12, 13, 14, 15, 17, 16, 32, 34, 31, 35, 33, 30, 36, 59, 0, 1,
        2, 3, 5, 4, 38, 40, 37, 41, 39, 50, 56, 42, 6, 7, 8, 9,
        11, 45, 46, 43, 47, 44, 60, 67, 58, 49, 57, 122, 120, 99, 118, 96,
        97, 98, 100, 101, 109, 71, 107, 89, 91, 92, 78, 86, 87, 88, 69, 83,
        84, 85, 82, 65, -1, -1, 10, 103, 111
    ];
    private static readonly Lazy<Dictionary<int, string>> Labels = new(() => Board.Presets()
        .OrderByDescending(b => b.Id == "full").SelectMany(b => b.Keys)
        .GroupBy(k => k.Code).ToDictionary(g => g.Key, g => g.First().Text));
    public static bool IsNumpad(int code) => code is 65 or 67 or 69 or 71 or 75 or 76 or 78 or 81
        or (>= 82 and <= 89) or 91 or 92;
    public static string Fallback(int code) => code switch
    {
        256 => "Vol +", 257 => "Vol −", 263 => "Mute", 272 => "Play", 273 => "Next", 274 => "Prev",
        _ => Labels.Value.GetValueOrDefault(code, $"#{code}")
    };
    public static int Map(int scan, int flags, int vk)
    {
        if (vk is 0 or >= 255 || scan == 255) return -1;
        if (vk == 0x13) return 113;
        if (vk == 0x2C) return 105;
        if ((flags & 4) != 0) return -1;
        if ((flags & 2) == 0 && scan > 0 && scan < Base.Length) return Base[scan];
        if ((flags & 2) != 0)
        {
            int extended = scan switch
            {
                0x1C => 76, 0x1D => 62, 0x35 => 75, 0x37 => 105, 0x38 => 61,
                0x47 => 115, 0x48 => 126, 0x49 => 116, 0x4B => 123, 0x4D => 124,
                0x4F => 119, 0x50 => 125, 0x51 => 121, 0x52 => 114, 0x53 => 117,
                0x5B => 55, 0x5C => 54, 0x5D => 110, _ => -1
            };
            if (extended >= 0) return extended;
        }
        return vk switch
        {
            0x90 => 71, 0x91 => 107, 0xAD => 263, 0xAE => 257, 0xAF => 256,
            0xB0 => 273, 0xB1 => 274, 0xB3 => 272, 0x7F => 106, 0x80 => 64, 0x81 => 79,
            0x82 => 80, 0x83 => 90, 0x15 => 104, 0x1D => 102,
            _ => scan switch { 0x73 => 94, 0x7D => 93, _ => -1 }
        };
    }
}
