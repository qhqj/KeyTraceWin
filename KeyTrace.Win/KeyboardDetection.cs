using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace KeyTrace.Win;

internal sealed partial class RawInput
{
    // RID_DEVICE_INFO has an eight-byte header followed by a 24-byte union.
    [StructLayout(LayoutKind.Explicit, Size = 32)]
    private struct DeviceInfo
    {
        [FieldOffset(0)] internal uint Size;
        [FieldOffset(4)] internal uint Type;
        [FieldOffset(28)] internal uint KeyCount;
    }

    [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")]
    private static extern uint ReadInfo(nint device, uint command, ref DeviceInfo info, ref uint size);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security,
        uint disposition, uint flags, nint template);
    [DllImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetProductString(SafeFileHandle device, [Out] byte[] buffer, uint length);

    private static string Product(nint handle)
    {
        uint chars = 1024;
        var path = new StringBuilder((int)chars);
        if (GetRawInputDeviceInfo(handle, 0x20000007, path, ref chars) == uint.MaxValue ||
            !path.ToString().StartsWith(@"\\?\HID#", StringComparison.OrdinalIgnoreCase)) return "";
        // Zero requested access. Only ask the HID driver for a product description.
        using var file = CreateFile(path.ToString(), 0, 3, 0, 3, 0, 0);
        var buffer = new byte[512];
        return !file.IsInvalid && HidD_GetProductString(file, buffer, (uint)buffer.Length)
            ? Encoding.Unicode.GetString(buffer).TrimEnd('\0') : "";
    }

    private static string? LayoutByCount(uint count) => count switch
    {
        61 => "sixty", 68 => "sixtyfive", 84 => "compact", 87 => "tkl",
        100 => "ninety", 104 => "full", 108 => "extra", _ => null
    };

    internal static string? MatchKeyboard(IEnumerable<(string Product, uint Keys)> keyboards)
    {
        HashSet<string> byName = [], byCount = [];
        foreach (var (product, count) in keyboards)
        {
            string name = product.ToLowerInvariant();
            if (Regex.IsMatch(name, @"\bair[ _-]?01\b")) byName.Add("air01");
            else if (Regex.IsMatch(name, @"\b(tkl|tenkeyless|vk[ _-]?87)\b")) byName.Add("tkl");
            else if (Regex.Match(name, @"\b(61|68|84|87|100|104|108)[ -]?keys?\b") is { Success: true } match)
                byName.Add(LayoutByCount(uint.Parse(match.Groups[1].Value))!);
            else if (LayoutByCount(count) is { } board) byCount.Add(board);
        }
        var candidates = byName.Count == 0 ? byCount : byName;
        return candidates.Count == 1 ? candidates.First() : null;
    }

    internal static string? DetectKeyboard()
    {
        uint count = 0, size = (uint)Marshal.SizeOf<DeviceEntry>();
        if (GetRawInputDeviceList(null, ref count, size) == uint.MaxValue || count > 4096) return null;
        var devices = new DeviceEntry[count];
        uint actual = GetRawInputDeviceList(devices, ref count, size);
        if (actual == uint.MaxValue) return null;
        var descriptions = new List<(string, uint)>();
        foreach (var keyboard in devices.Take((int)actual).Where(d => d.Type == 1))
        {
            uint bytes = (uint)Marshal.SizeOf<DeviceInfo>();
            var info = new DeviceInfo { Size = bytes };
            if (ReadInfo(keyboard.Device, 0x2000000b, ref info, ref bytes) == uint.MaxValue || info.Type != 1) continue;
            descriptions.Add((Product(keyboard.Device), info.KeyCount));
        }
        return MatchKeyboard(descriptions);
    }
}
