using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using static KeyTrace.Win.Ui;

namespace KeyTrace.Win;

internal static class WindowFrame
{
    internal static void Install(Window window, bool resizable)
    {
        window.WindowStyle = WindowStyle.None;
        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            UseAeroCaptionButtons = false,
            GlassFrameThickness = new(0),
            CornerRadius = new(0),
            ResizeBorderThickness = new(resizable ? 6 : 0),
            CaptionHeight = resizable ? 62 : 46
        });
        window.SourceInitialized += (_, _) =>
        {
            int corners = 2; // DWMWCP_ROUND on Windows 11
            DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, 33, ref corners, sizeof(int));
        };
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);

    internal static Button Caption(string id, string symbol, string label, Action invoke)
    {
        var button = new Button
        {
            Name = id, Content = symbol, ToolTip = label,
            Style = (Style)Application.Current.FindResource("CaptionControl")
        };
        button.Click += (_, _) => invoke();
        AutomationProperties.SetName(button, label);
        AutomationProperties.SetAutomationId(button, id);
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        return button;
    }

    internal static UIElement DialogBar(Window dialog, string close)
    {
        var heading = Between(Txt(dialog.Title, 14, bold: true), Caption("CloseWindow", "\uE8BB", close, dialog.Close));
        return new Border { Child = heading, Height = 48, Padding = new(22, 0, 9, 0),
            BorderBrush = Skin.Edge, BorderThickness = new(0, 0, 0, 1), Background = Skin.Surface };
    }
}

internal sealed partial class MainWindow
{
    private Button? maximize;
    private bool pressedMax;

    private void SetMaximizeLabel()
    {
        if (maximize == null) return;
        bool restore = WindowState == WindowState.Maximized;
        string text = restore ? T("还原", "Restore") : T("最大化", "Maximize");
        maximize.Content = restore ? "\uE923" : "\uE922";
        maximize.ToolTip = text;
        AutomationProperties.SetName(maximize, text);
    }

    private void ToggleMaximize()
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }

    private UIElement CaptionControls()
    {
        var minimize = WindowFrame.Caption("MinimizeWindow", "\uE921", T("最小化", "Minimize"), () => SystemCommands.MinimizeWindow(this));
        maximize = WindowFrame.Caption("MaximizeWindow", "\uE922", "", ToggleMaximize);
        SetMaximizeLabel();
        var close = WindowFrame.Caption("CloseWindow", "\uE8BB",
            P.Consented ? T("关闭到托盘", "Close to tray") : T("关闭", "Close"), Close);
        return new Border
        {
            Child = Line(minimize, Space(2), maximize, Space(2), close), Padding = new(3, 2, 3, 2),
            VerticalAlignment = VerticalAlignment.Center, Background = Skin.Surface,
            CornerRadius = new(12), Margin = new(0, 0, 18, 0)
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public System.Drawing.Point Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct MouseTracking
    {
        public uint Size, Flags;
        public nint Window;
        public uint HoverTime;
    }
    [DllImport("user32.dll")] private static extern bool TrackMouseEvent(ref MouseTracking tracking);
    private const int MaxButton = 9;
    private nint FrameMessage(nint hwnd, int message, nint w, nint l, ref bool handled)
    {
        if (message == 0x24 && l != 0) // WM_GETMINMAXINFO
        {
            var monitor = System.Windows.Forms.Screen.FromHandle(hwnd);
            var area = monitor.WorkingArea;
            var bounds = monitor.Bounds;
            var info = Marshal.PtrToStructure<MinMaxInfo>(l);
            info.MaxPosition = new(area.Left - bounds.Left, area.Top - bounds.Top);
            info.MaxSize = new(area.Width, area.Height);
            Marshal.StructureToPtr(info, l, false);
            // WPF still applies the MinWidth and MinHeight constraints.
        }
        if (maximize is not { IsVisible: true } button || PresentationSource.FromVisual(button) == null) return 0;
        switch (message)
        {
            case 0x84: // WM_NCHITTEST, keep the Windows 11 snap target on the custom button.
                var at = button.PointFromScreen(new(unchecked((short)(long)l), unchecked((short)((long)l >> 16))));
                if (!new Rect(button.RenderSize).Contains(at)) break;
                handled = true;
                return MaxButton;
            case 0xA0 when w == MaxButton: // WM_NCMOUSEMOVE
                if (button.Tag == null)
                {
                    var tracking = new MouseTracking { Size = (uint)Marshal.SizeOf<MouseTracking>(), Flags = 0x12, Window = hwnd };
                    TrackMouseEvent(ref tracking);
                    button.Tag = "Hover";
                }
                break;
            case 0xA1 when w == MaxButton: // WM_NCLBUTTONDOWN
                pressedMax = true;
                button.Tag = "Pressed";
                handled = true;
                break;
            case 0xA2 when w == MaxButton:
                handled = true;
                if (pressedMax) ToggleMaximize();
                pressedMax = false;
                button.Tag = null;
                break;
            case 0x2A2: // WM_NCMOUSELEAVE
            case 0x1F: // WM_CANCELMODE
                pressedMax = false;
                button.Tag = null;
                break;
        }
        return 0;
    }
}
