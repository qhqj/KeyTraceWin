using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using static KeyTrace.Win.Ui;

namespace KeyTrace.Win;

internal sealed class MouseTrial
{
    private nint? source;
    private double dx, dy, length;
    private long lastMotion;
    public bool Mixed { get; private set; }
    public bool Moving => length >= 12;
    public bool Settled(long now) => Moving && now - lastMotion >= 1200;
    public void Add(nint device, int x, int y, long now)
    {
        if (x == 0 && y == 0) return;
        source ??= device;
        if (source != device) { Mixed = true; return; }
        dx += x;
        dy += y;
        length += Math.Sqrt((double)x * x + (double)y * y);
        lastMotion = now;
    }
    public int Result()
    {
        // Net relative counts across a 10 cm reference stroke. Reject a return trip or a bent path.
        var displacement = Math.Sqrt(dx * dx + dy * dy);
        double dpi = displacement * 2.54 / 10;
        if (Mixed || displacement < .90 * length || dpi is < 50 or > 100000) return 0;
        return (int)Math.Round(dpi);
    }
}

internal sealed partial class RawInput
{
    // This short foreground registration is used only after the main registration is removed.
    internal sealed class TrialRegistration : IDisposable
    {
        private readonly HwndSource window;
        private readonly MouseTrial trial;
        private bool registered;

        internal TrialRegistration(HwndSource window, MouseTrial trial)
        {
            this.window = window;
            this.trial = trial;
            window.AddHook(Receive);
            if (!RegisterRawInputDevices([new() { Page = 1, Usage = 2, Target = window.Handle }],
                1, (uint)Marshal.SizeOf<Registration>()))
            {
                var error = new Win32Exception(Marshal.GetLastWin32Error());
                window.RemoveHook(Receive);
                throw error;
            }
            registered = true;
        }
        private nint Receive(nint hwnd, int message, nint w, nint l, ref bool handled)
        {
            if (message != 0x00FF || w != 0 || !registered) return 0;
            uint size = PacketSize;
            if (GetRawInputData(l, 0x10000003, out var packet, ref size, HeaderSize) == PacketSize &&
                packet.Header.Type == 0 && (packet.Data.ScanOrMouseFlags & 1) == 0)
                trial.Add(packet.Header.Device, packet.Data.RelativeX, packet.Data.RelativeY, Environment.TickCount64);
            return 0;
        }
        public void Dispose()
        {
            if (!registered) return;
            registered = false;
            RegisterRawInputDevices([new() { Page = 1, Usage = 2, Flags = 1 }], 1, (uint)Marshal.SizeOf<Registration>());
            window.RemoveHook(Receive);
        }
    }
}

internal sealed partial class MainWindow
{
    private void Calibration()
    {
        var dialog = Dialog(T("鼠标校准", "Mouse calibration"), 504);
        var field = new TextBox { Text = P.MouseDpi.ToString(), Width = 115, MaxLength = 6 };
        string guide = T("可直接填写鼠标驱动里的当前 DPI。也可点「开始测量」，沿直尺平移 10 厘米并停住，读数会自动填入。",
            "Enter the current DPI from your mouse software, or click Start, move straight for 10 cm along a ruler and stop.");
        var status = Hint(state.Demo ? T("退出示例后可开始测量。", "Exit the demo to start measuring.") : guide, 14);
        var clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        RawInput.TrialRegistration? registration = null;
        var trial = new MouseTrial();
        long started = 0;
        string begin = T("开始测量", "Start measurement");
        var start = Btn(begin, () => { }, true);
        start.IsEnabled = !testing && !state.Demo;
        void Finish(string text)
        {
            clock.Stop();
            registration?.Dispose();
            registration = null;
            status.Text = text;
            field.IsEnabled = true;
            start.Content = begin;
        }
        start.Click += (_, _) =>
        {
            if (registration != null) { Finish(guide); return; }
            if (testing || state.Demo || !dialog.IsActive || state.Remote?.Suspended == true) return;
            trial = new MouseTrial();
            try { registration = new((HwndSource)PresentationSource.FromVisual(dialog)!, trial); }
            catch (Win32Exception ex) { Finish(ex.Message); return; }
            started = Environment.TickCount64;
            start.Content = T("取消测量", "Cancel measurement");
            status.Text = T("现在沿直线平移 10 厘米，然后停住。", "Move 10 cm in a straight line, then stop.");
            field.IsEnabled = false;
            clock.Start();
        };
        clock.Tick += (_, _) =>
        {
            var now = Environment.TickCount64;
            if (trial.Mixed) Finish(T("检测到多个设备，请只移动一只鼠标。", "Multiple devices moved. Use just one mouse."));
            else if (now - started > 30000) Finish(T("测量超时，请重试或手动填写 DPI。", "Timed out. Retry or enter the DPI manually."));
            else if (trial.Settled(now))
            {
                int dpi = trial.Result();
                if (dpi == 0)
                    Finish(T("距离太短或方向变化过大，请重试。", "Movement was short or changed direction. Try again."));
                else
                {
                    field.Text = dpi.ToString();
                    Finish(T($"测得约 {dpi:N0} DPI。若确实移动了 10 厘米，请保存。",
                        $"About {dpi:N0} DPI. Save if you moved exactly 10 cm."));
                }
            }
        };
        dialog.Deactivated += (_, _) =>
        {
            if (registration != null) Finish(T("测量已取消，窗口需要保持在前台。", "Cancelled. Keep the window in focus."));
        };
        dialog.Closing += (_, _) => Finish(guide);
        Fill(dialog, Stack(Line(Ui.Icon("mouse", 22, Skin.Accent), Space(), Txt(T("估算桌面移动距离", "Estimate on-desk distance"), 19, bold: true)),
            Gap(12), status, Gap(), start, Rule(17),
            Between(Txt(T("鼠标 DPI", "Mouse DPI")), field), Gap(10),
            Hint(T("也可手动填写。0 表示不换算。此数值用于所有鼠标的距离估算，校准期间不计入日常统计。",
                "Or enter it manually. Zero disables conversion. This value applies to all mice. Daily counting pauses during calibration.")),
            Gap(20), Actions(dialog, T("保存", "Save"), () =>
            {
                if (registration != null) return false;
                if (!int.TryParse(field.Text, out var dpi) || dpi is < 0 or > 100000)
                    throw new InvalidDataException("DPI  0 – 100000");
                P.MouseDpi = dpi;
                return true;
            })));
        checking = true;
        ApplyCapture();
        try { if (dialog.ShowDialog() == true) Save(false); }
        finally { Finish(guide); checking = false; ApplyCapture(); Build(true); }
    }
}
