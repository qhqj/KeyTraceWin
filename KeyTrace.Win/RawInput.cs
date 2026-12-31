using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Interop;
using KeyTrace.Core;

namespace KeyTrace.Win;

// WM_INPUT is consumed synchronously. No hooks, message replay, text translation or event queue.
internal sealed partial class RawInput : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Registration
    {
        public ushort Page, Usage;
        public uint Flags;
        public nint Target;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Header
    {
        public uint Type, Size;
        public nint Device, Param;
    }
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct Payload
    {
        [FieldOffset(0)] public ushort ScanOrMouseFlags;
        [FieldOffset(2)] public ushort KeyFlags;
        [FieldOffset(4)] public ushort Buttons;
        [FieldOffset(6)] public ushort VirtualKey;
        [FieldOffset(6)] public short Wheel;
        [FieldOffset(12)] public int RelativeX;
        [FieldOffset(16)] public int RelativeY;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Packet { public Header Header; public Payload Data; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(Registration[] input, uint count, uint size);
    [DllImport("user32.dll")]
    private static extern uint GetRawInputData(nint input, uint command, out Packet packet, ref uint bytes, uint header);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetRawInputDeviceInfo(nint device, uint command, StringBuilder name, ref uint chars);
    [DllImport("user32.dll")] private static extern uint GetDoubleClickTime();
    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceEntry { public nint Device; public uint Type; }
    [DllImport("user32.dll")]
    private static extern uint GetRawInputDeviceList([Out] DeviceEntry[]? entries, ref uint count, uint size);
    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSRegisterSessionNotification(nint window, uint flags);
    [DllImport("wtsapi32.dll")] private static extern bool WTSUnRegisterSessionNotification(nint window);

    private readonly HwndSource window;
    private readonly Counter counter;
    private readonly CursorTravel travel = new();
    public void ExpireCursor(long now) => travel.Expire(now);
    private readonly Preferences options;
    private readonly Dictionary<nint, string> groups = [];
    private readonly bool sessionEvents;
    private bool registered, withMouse, locked, disconnected, asleep;
    public event Action? Changed;
    public event Action? DevicesChanged;
    public event Action<string>? Failed;
    public bool Suspended => locked || disconnected || asleep;
    public bool CheckingLayout { get; set; }
    private static readonly uint HeaderSize = (uint)Marshal.SizeOf<Header>();
    private static readonly uint PacketSize = (uint)Marshal.SizeOf<Packet>();

    public RawInput(HwndSource source, Counter counter, Preferences options)
    {
        window = source;
        this.counter = counter;
        this.options = options;
        counter.DoubleClickMs = (int)GetDoubleClickTime();
        sessionEvents = WTSRegisterSessionNotification(window.Handle, 0);
        window.AddHook(Handle);
    }

    private void Register(bool enable, bool mouse)
    {
        Registration For(ushort usage) => new()
        {
            Page = 1, Usage = usage,
            Flags = enable ? 0x100u | 0x2000u : 1u, // INPUTSINK | DEVNOTIFY, or REMOVE
            Target = enable ? window.Handle : 0
        };
        Registration[] devices = mouse ? [For(6), For(2)] : [For(6)];
        if (!RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf<Registration>()))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        registered = enable;
        withMouse = mouse;
    }
    public void Apply()
    {
        travel.Reset();
        counter.Gate(false);
        groups.Clear();
        if (registered) Register(false, withMouse);
        if (!options.Consented || !options.Enabled || Suspended || CheckingLayout) return;
        if (!sessionEvents) throw new InvalidOperationException(options.T("无法接收锁屏通知，未启动统计。", "Session notifications unavailable."));
        Register(true, options.Mouse);
        counter.Gate(true);
    }
    private void CheckState()
    {
        try { Apply(); }
        catch (Exception e) { options.Enabled = false; Failed?.Invoke(e.Message); }
        if (!Suspended && registered) DevicesChanged?.Invoke();
        Changed?.Invoke();
    }
    private nint Handle(nint hwnd, int message, nint w, nint l, ref bool handled)
    {
        switch (message)
        {
            case 0x00FF when counter.Running: // WM_INPUT, let DefWindowProc perform cleanup
                uint size = PacketSize;
                uint result = GetRawInputData(l, 0x10000003, out var packet, ref size, HeaderSize);
                if (result != uint.MaxValue && result >= HeaderSize + (packet.Header.Type == 1 ? 16 : 24))
                    Process(packet);
                break;
            case 0x007E: // WM_DISPLAYCHANGE
                travel.Reset();
                break;
            case 0x00FE: // WM_INPUT_DEVICE_CHANGE
                travel.Reset();
                if (w == 2)
                {
                    groups.Remove(l);
                    counter.Gate(counter.Running);
                }
                DevicesChanged?.Invoke();
                break;
            case 0x02B1: // WM_WTSSESSION_CHANGE
                switch (w)
                {
                    case 1 or 3: disconnected = false; break;
                    case 2 or 4: disconnected = true; break;
                    case 7: locked = true; break;
                    case 8: locked = false; break;
                    default: return 0;
                }
                CheckState();
                break;
            case 0x0218 when w is 4 or 7 or 18: // suspend / resume
                asleep = w == 4;
                CheckState();
                break;
        }
        return 0;
    }

    // Model grouping retains only the device class and vendor/product pair.
    internal static string Group(string path, bool keyboard)
    {
        var match = Regex.Match(path, @"VID_([A-Fa-f0-9]{4})&PID_([A-Fa-f0-9]{4})", RegexOptions.IgnoreCase);
        return match.Success
            ? $"d-{(keyboard ? "00000001" : "00000002")}{match.Groups[1].Value}{match.Groups[2].Value}".ToLowerInvariant()
            : "all";
    }
    private string Device(nint handle, bool keyboard)
    {
        if (!options.GroupDevices || handle == 0) return "all";
        if (groups.TryGetValue(handle, out string? id)) return id;
        uint chars = 1024;
        var path = new StringBuilder((int)chars);
        return groups[handle] = GetRawInputDeviceInfo(handle, 0x20000007, path, ref chars) == uint.MaxValue
            ? "all" : Group(path.ToString(), keyboard);
    }
    internal static string[] ConnectedModels()
    {
        uint count = 0, size = (uint)Marshal.SizeOf<DeviceEntry>();
        if (GetRawInputDeviceList(null, ref count, size) == uint.MaxValue || count > 4096) return [];
        var devices = new DeviceEntry[count];
        uint actual = GetRawInputDeviceList(devices, ref count, size);
        if (actual == uint.MaxValue) return [];
        HashSet<string> models = [];
        foreach (var device in devices.Take((int)actual).Where(d => d.Type <= 1))
        {
            uint chars = 1024;
            var path = new StringBuilder((int)chars);
            if (GetRawInputDeviceInfo(device.Device, 0x20000007, path, ref chars) == uint.MaxValue) continue;
            string id = Group(path.ToString(), device.Type == 1);
            if (id != "all") models.Add(id);
        }
        return [.. models.Order()];
    }
    private void Process(in Packet packet)
    {
        var source = packet.Header.Device;
        var data = packet.Data;
        long now = Environment.TickCount64;
        var slot = Hour.At(DateTime.Now, Device(source, packet.Header.Type == 1));
        if (packet.Header.Type == 1)
        {
            var code = KeyCodes.Map(data.ScanOrMouseFlags, data.KeyFlags, data.VirtualKey);
            if (code >= 0) counter.Key(slot, now, source, code, (data.KeyFlags & 1) != 0);
        }
        else if (packet.Header.Type == 0 && options.Mouse)
        {
            int flags = data.Buttons;
            if ((flags & 1023) != 0)
                for (int b = 0; b < 5; b++)
                {
                    if ((flags & (1 << (2 * b))) != 0) counter.Button(slot, now, source, b, false);
                    if ((flags & (2 << (2 * b))) != 0) counter.Button(slot, now, source, b, true);
                }
            double distance = 0;
            bool absolute = (data.ScanOrMouseFlags & 1) != 0;
            if (!absolute)
                distance = Math.Sqrt((double)data.RelativeX * data.RelativeX + (double)data.RelativeY * data.RelativeY);
            double? pixels = absolute || distance > 0 ? travel.Sample(source, now) : null;
            counter.Motion(slot, now, source, distance,
                (flags & 0x400) != 0 ? data.Wheel / 120d : 0, (flags & 0x800) != 0 ? data.Wheel / 120d : 0, pixels);
        }
    }
    public void Dispose()
    {
        travel.Reset();
        counter.Gate(false);
        if (registered)
        {
            try { Register(false, withMouse); }
            catch (Win32Exception) { /* The owner window is being destroyed. */ }
        }
        if (sessionEvents) WTSUnRegisterSessionNotification(window.Handle);
        window.RemoveHook(Handle);
    }
}
