using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using KeyTrace.Core;
using KeyTrace.Win;
using RectPx = System.Drawing.Rectangle;
using PointPx = System.Drawing.Point;
using SizePx = System.Drawing.Size;

internal static partial class Program
{
    private static void TestDesktopLogic()
    {
        RectPx screen = new(0, 0, 1920, 1080);
        RectPx work = new(0, 0, 1920, 1032);
        SizePx panel = new(354, 412);
        var lowerRight = TrayPlacement.Place(screen, work, new(1870, 1056), panel, 1);
        Check(lowerRight.Bottom == 1022 && lowerRight.Right == 1910, "bottom-right stays above taskbar");
        var nearClock = TrayPlacement.Place(screen, work, new(1620, 1050), panel, 1);
        Check(nearClock.X == 1620 - 177 && nearClock.Bottom == 1022, "follows tray click");
        var overflow = TrayPlacement.Place(screen, work, new(1852, 891), panel, 1);
        Check(overflow.Bottom < 891 && work.Contains(overflow), "hidden icon flyout");
        Check(TrayPlacement.Place(screen, screen, new(1888, 1065), panel, 1).Bottom < 1050, "auto-hidden taskbar");
        Check(TrayPlacement.Place(screen, new(0, 48, 1920, 1032), new(1850, 20), panel, 1).Top == 58, "top taskbar");
        Check(TrayPlacement.Place(screen, new(60, 0, 1860, 1080), new(31, 995), panel, 1).Left == 70, "left taskbar");
        Check(TrayPlacement.Place(screen, new(0, 0, 1860, 1080), new(1900, 998), panel, 1).Right == 1850, "right taskbar");
        var secondary = new RectPx(-2560, -360, 2560, 1440);
        var usable = new RectPx(-2560, -360, 2560, 1368);
        foreach (double scale in new[] { 1d, 1.25, 1.5, 1.75, 2, 2.5 })
        {
            var actual = TrayPlacement.Place(secondary, usable, new(-40, 1040),
                new((int)(354 * scale), (int)(434 * scale)), scale);
            Check(usable.Contains(actual) && actual.Bottom == usable.Bottom - Math.Ceiling(10 * scale) && actual.Right < 0, $"secondary {scale}");
        }
        var tiny = new RectPx(0, 0, 320, 300);
        var small = TrayPlacement.Place(tiny, tiny, new(299, 296), panel, 2);
        Check(tiny.Contains(small) && small.Width == 280 && small.Height == 260, "oversized panel fits");
        var flyout = TrayPlacement.Place(screen, work, new(1734, 430), new(710, 916), 2);
        Check(flyout.Right < 1734 && work.Contains(flyout), "move aside for flyout");

        Check(RawInput.MatchKeyboard([("AKKO Air 01", 104), ("Generic", 101)]) == "air01", "product name wins");
        Check(RawInput.MatchKeyboard([("USB", 87), ("USB", 87)]) == "tkl", "combined keyboards");
        Check(RawInput.MatchKeyboard([("USB", 87), ("HID", 108)]) == null, "ambiguity keeps layout");
        Check(RawInput.MatchKeyboard([("Generic keyboard", 101)]) == null, "unknown geometry");
        Check(RawInput.MatchKeyboard([("TKL", 101), ("Air 01", 84)]) == null, "conflicting products");
        Check(RawInput.MatchKeyboard([("84-key", 101)]) == "compact", "descriptive name");
        Check(RawInput.MatchKeyboard([("VK 87 Max V2", 101), ("VK 87 Max V2", 104), ("Mouse", 104)]) == "tkl",
            "VK keyboard with multiple HID interfaces");
        Check(RawInput.MatchKeyboard([("Receiver 87", 101)]) == null, "an arbitrary model digit is not a layout");

        var trial = new MouseTrial();
        trial.Add(1, -3150, 0, 700);
        Check(!trial.Settled(1899) && trial.Settled(1900), "calibration standstill threshold");
        Check(trial.Result() == 800, "800 DPI from ten cm");
        trial.Add(2, 10, 0, 2000);
        Check(trial.Mixed && trial.Result() == 0, "mixed mice rejected");
        trial = new MouseTrial();
        trial.Add(1, 0, 6300, 0);
        Check(trial.Result() == 1600, "vertical movement");
        trial.Add(1, 0, -3000, 100);
        Check(trial.Result() == 0, "round trip rejected");
        trial = new MouseTrial();
        trial.Add(1, 3, -2, 10);
        Check(!trial.Moving && trial.Result() == 0, "ignore jitter");
    }

    private static void TestSetup(string folder)
    {
        var legacy = Path.Combine(folder, "legacy.json");
        File.WriteAllText(legacy, """{"consented":true,"enabled":false,"mouseDpi":1200,"board":"air01","bindings":{"d-000000011234abcd":"tkl"}}""");
        var upgraded = Data.Load(legacy);
        Check(upgraded.Board == "air01" && !upgraded.AutoLayout && !upgraded.QuickSetupSeen && upgraded.MouseDpi == 1200 &&
            upgraded.Bindings["d-000000011234abcd"] == "tkl", "v1.0 settings survive upgrade");
        Check(!Resident.CanStartInTray(true, upgraded, 0), "paused login stays visible");
        upgraded.Enabled = true;
        Check(Resident.CanStartInTray(true, upgraded, 0), "authorized active sign-in");
        Check(!Resident.CanStartInTray(false, upgraded, 0), "ordinary launch shows dashboard");
        Check(!Resident.CanStartInTray(true, upgraded, 1), "startup warning stays visible");
        upgraded.Consented = false;
        Check(!Resident.CanStartInTray(true, upgraded, 0), "no consent, no tray startup");
        using var state = new Workspace(Path.Combine(folder, "quick"));
        var w = new MainWindow(state, testing: true) { ShowInTaskbar = false };
        w.Opacity = 0;
        w.ShowActivated = false;
        if (!Resident.CanStartInTray(true, state.P, 0)) w.Show();
        w.UpdateLayout();
        Check(!state.P.Consented && !state.Counter.Running, "login argument does not authorize counting");
        var root = (FrameworkElement)w.Content;
        var button = Tree(root).OfType<Button>().Single(b => AutomationProperties.GetName(b) == "同意并一键启用");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(state.P.Consented && state.P.Enabled && state.P.Mouse && state.P.AutoLayout && !state.P.Shortcuts &&
              !state.P.GroupDevices && !state.Counter.Running, "one click setup, no registration in test");
        state.DetectedLayout = "compact";
        Check(state.Board.Id == "compact", "automatic layout selected");
        state.Assign(state.Boards.Single(b => b.Id == "tkl"));
        Check(state.Board.Id == "tkl" && !state.P.AutoLayout && state.P.ManualLayout, "manual override");
        state.P.MouseDpi = 1600;
        w.Navigate(7);
        w.UpdateLayout();
        Tree((FrameworkElement)w.Content).OfType<Button>().Single(b => AutomationProperties.GetName(b) == "一键开启")
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(state.Board.Id == "tkl" && state.P.MouseDpi == 1600 && !state.P.AutoLayout, "respect prior manual choices");
        w.Toggle();
        var p = Data.Load(Path.Combine(state.Folder, "preferences.json"));
        Check(p.Consented && !p.Enabled && p.QuickSetupSeen, "saved pause survives restart");
        void UpgradeAction(string action)
        {
            state.P.QuickSetupSeen = false;
            w.Navigate(0);
            w.UpdateLayout();
            Tree((FrameworkElement)w.Content).OfType<Button>().Single(b => AutomationProperties.GetName(b) == action)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        UpgradeAction("不再提示");
        Check(state.P.QuickSetupSeen && !state.P.Enabled, "dismiss upgrade without resuming");
        UpgradeAction("一键开启");
        Check(state.P.QuickSetupSeen && state.P.Enabled && state.Board.Id == "tkl" && !state.P.AutoLayout,
            "enable from overview after upgrade");
        w.Close();
    }

    [DllImport("user32.dll")] private static extern nint SendMessage(nint window, int message, nint w, nint l);
    private static void Pump() => Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, () => { });

    // Keep local references to the page out of the lifetime test's stack frame.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference ShowAndHide(MainWindow window)
    {
        window.Show();
        Pump();
        window.Navigate(2);
        Pump();
        var page = (FrameworkElement)window.Content;
        Check(Tree(page).OfType<TextBlock>().Any(t => t.Text == "光标移动距离"), "mouse page appears on demand");
        var focus = Tree(page).OfType<Button>().First();
        System.Windows.Input.FocusManager.SetFocusedElement(window, focus);
        // The delayed capture-change notification should observe the hidden state at dispatch.
        window.Dispatcher.BeginInvoke(window.CaptureStateChanged);
        window.Hide();
        Pump();
        Check(System.Windows.Input.FocusManager.GetFocusedElement(window) == null, "hidden window releases logical focus");
        return new WeakReference(page);
    }

    private static void TestHiddenDashboard(string folder)
    {
        using var state = new Workspace(Path.Combine(folder, "hidden-dashboard"));
        state.P.Consented = state.P.Enabled = state.P.QuickSetupSeen = true;
        state.P.Theme = 1;
        state.Counter.Gate(true); // Synthetic counter only. No Raw Input, real login shortcut or tray.
        var window = new MainWindow(state, testing: true) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        Check(window.Content == null, "no dashboard built in constructor");
        new WindowInteropHelper(window).EnsureHandle();
        Pump();
        Check(new WindowInteropHelper(window).Handle != 0 && !window.IsVisible && window.Content == null,
            "creating a window handle does not allocate a hidden dashboard");
        state.Counter.Motion(Hour.At(DateTime.Now), 1000, 1, 10, 0, 0, 5);
        window.CaptureStateChanged();
        Check(window.Content == null && state.Counter.Pending.Count == 0 &&
            state.Database.Read(Interval.All).Single().Totals.ScreenPixels == 5,
            "session transition flushes without creating a dashboard");
        var oldPage = ShowAndHide(window);
        window.Build(true);
        Check(!window.IsVisible && window.Content == null && state.Counter.Running, "late notifications cannot rebuild hidden pages");
        state.P.English = true;
        state.P.Theme = 2;
        window.Show();
        Pump();
        Check(Skin.Dark && window.Content is FrameworkElement page && Tree(page).OfType<TextBlock>().Any(t => t.Text == "Cursor travel"),
            "reopen rebuilds the last page in the current theme and language");
        window.Hide();
        Pump();
        // Only the test collects to check reachability. Production never forces a collection.
        for (int i = 0; i < 3 && oldPage.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Pump();
        }
        Check(!oldPage.IsAlive && window.Content == null, "discarded dashboard can be collected while HWND stays alive");
        window.Close();
    }

    // Optional native smoke checks. No NotifyIcon, input registration, real user profile or real startup folder.
    private static void NativeWindows(string folder, string? output)
    {
        TestHiddenDashboard(folder);
        var link = Path.Combine(folder, "test-login.lnk");
        StartupShortcut.Set(link, true, Environment.ProcessPath!);
        Check(File.Exists(link) && File.ReadAllBytes(link).Length > 60, "create disposable link");
        object shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
        object shortcut = ((dynamic)shell).CreateShortcut(link);
        try
        {
            Check((string)((dynamic)shortcut).Arguments == "--login" &&
                  string.Equals((string)((dynamic)shortcut).TargetPath, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase),
                  "startup target and argument");
        }
        finally { Marshal.FinalReleaseComObject(shortcut); Marshal.FinalReleaseComObject(shell); }
        StartupShortcut.Set(link, true, Environment.ProcessPath!);
        StartupShortcut.Set(link, false, Environment.ProcessPath!);
        Check(!File.Exists(link), "remove disposable link");

        using var state = new Workspace(Path.Combine(folder, "native"));
        state.P.Theme = 1;
        state.ShowExample(true);
        var window = new MainWindow(state, true) { ShowActivated = false, ShowInTaskbar = false, Opacity = 0 };
        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        Check(hwnd != 0 && HwndSource.FromHwnd(hwnd) != null && !window.IsVisible, "hidden sign-in window");
        window.Show();
        Pump();
        Check(hwnd == new WindowInteropHelper(window).Handle, "reuse hidden window on open");
        var root = (FrameworkElement)window.Content;
        var buttons = Tree(root).OfType<Button>().Where(b => b.Name.EndsWith("Window")).ToDictionary(b => b.Name);
        Check(buttons.Count == 3 && window.WindowStyle == WindowStyle.None, "custom caption buttons");
        nint Hit(FrameworkElement target, double x, double y)
        {
            var point = target.PointToScreen(new(x, y));
            return SendMessage(hwnd, 0x84, 0, (int)point.Y << 16 | ((int)point.X & 0xffff));
        }
        Check(Hit(root, 400, 35) == 2, "caption drag region");
        Check(Hit(buttons["CloseWindow"], 15, 15) == 1, "clickable close");
        Check(Hit(buttons["MaximizeWindow"], 15, 15) == 9, "snap hit target");
        var screen = System.Windows.Forms.Screen.FromHandle(hwnd);
        var work = screen.WorkingArea;
        SendMessage(hwnd, 0xA1, 9, 0);
        SendMessage(hwnd, 0xA2, 9, 0);
        Pump();
        var max = TrayPlacement.Bounds(hwnd);
        Console.WriteLine($"Monitor {screen.Bounds} work {work} maximized {max}");
        Check(window.WindowState == WindowState.Maximized, "maximize");
        Check(Math.Abs(max.Bottom - work.Bottom) <= 1 && Math.Abs(max.Right - work.Right) <= 1, "maximize respects taskbar");
        Check(AutomationProperties.GetName(buttons["MaximizeWindow"]) == "还原", "restore label");
        void Click(string name)
        {
            buttons[name].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
        }
        Click("MaximizeWindow");
        Check(window.WindowState == WindowState.Normal, "restore");
        Click("MinimizeWindow");
        Check(window.WindowState == WindowState.Minimized, "minimize");
        window.WindowState = WindowState.Normal;
        Pump();
        var tray = Tray.CreatePanel();
        tray.ShowActivated = false;
        tray.Opacity = 0;
        var view = (ScrollViewer)tray.Content;
        var today = Workspace.Today;
        view.Content = Tray.PanelContent(state, tray, window, state.Stats(new(today, today)), "示例", "退出示例", 0);
        var anchor = new PointPx(screen.Bounds.Right - 48, screen.Bounds.Bottom - 12);
        TrayPlacement.Open(tray, view, anchor);
        Pump();
        var rect = TrayPlacement.Bounds(new WindowInteropHelper(tray).Handle);
        Console.WriteLine($"Tray {rect}, content {view.ExtentHeight:F0} viewport {view.ViewportHeight:F0}");
        Check(work.Contains(rect) && rect.Height > 250 && rect.Bottom <= work.Bottom - 8, "actual tray placement");
        Check(view.ViewportHeight + 1 >= view.ExtentHeight || view.ComputedVerticalScrollBarVisibility == Visibility.Visible, "reachable tray actions");
        if (output != null)
        {
            view.Width = view.ActualWidth;
            var bitmap = Export.Render(view, 1);
            Data.Write(Path.Combine(output, "tray.png"), s => Export.Png(bitmap, s));
        }
        tray.Close();
        Click("CloseWindow");
        Check(!window.IsVisible, "close");
    }
}
