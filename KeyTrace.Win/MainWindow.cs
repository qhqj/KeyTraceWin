using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using KeyTrace.Core;
using static KeyTrace.Win.Ui;

namespace KeyTrace.Win;

internal sealed partial class MainWindow : Window
{
    private readonly Workspace state;
    private Preferences P => state.P;
    private Board Board => state.Board;
    private string T(string zh, string en) => P.T(zh, en);
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly List<Action> live = [];
    private readonly bool testing;
    private RegisteredWaitHandle? listener;
    private int releaseId;
    private Tray? tray;
    private bool quitting, stopped, warning, checking;
    private long revision = -1;
    private int lastKpm = -1;
    private DateOnly today = Workspace.Today;
    private Period period = Period.Today;
    private Interval custom = new(Workspace.Today, Workspace.Today);
    private int year = Workspace.Today.Year;
    private int page;
#if KEYTRACE_PROBE
    internal int ProbePage => page;
#endif
    private ScrollViewer? scroll;
    private Summary summary = new();
    private Interval Span => page == 6 ? Interval.Year(year) : Interval.Resolve(period, today, custom);
    private bool Session => period == Period.Session && page != 6;
    private int Kpm => state.Remote?.Speed ?? state.Counter.Kpm(state.Device, Environment.TickCount64);
    private string[] Titles => P.English
        ? ["Overview", "Keyboard", "Mouse", "Shortcuts", "Trends", "Devices", "Year in review", "Settings"]
        : ["概览", "键盘", "鼠标", "快捷键", "历史趋势", "设备管理", "年度报告", "设置"];
    private string[] Periods => P.English
        ? ["Live session", "Today", "Yesterday", "Last 7 days", "Last 30 days", "This week", "This month", "This year", "All time", "Custom dates"]
        : ["实时会话", "今日", "昨日", "最近 7 天", "最近 30 天", "本周", "本月", "本年", "全部时间", "自定义日期"];
    private string RangeText => period == Period.Custom ? $"{custom.Start:yyyy-MM-dd} — {custom.End:yyyy-MM-dd}" : Periods[(int)period];
    private string Status => state.Demo ? T("示例数据", "Demo data") : state.Counter.Running
        ? T("统计中", "Active") : state.Remote?.Suspended == true ? T("系统暂停", "Suspended") :
            P.Consented ? T("已暂停", "Paused") : T("未启用", "Off");

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);
    internal MainWindow(Workspace state, bool testing = false)
    {
        this.state = state;
        this.testing = testing;
        Skin.Set(P);
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Title = T("键迹 · KeyTrace", "KeyTrace");
        var screen = SystemParameters.WorkArea;
        MinWidth = Math.Min(970, screen.Width - 12);
        MinHeight = Math.Min(602, screen.Height - 12);
        Width = Math.Min(1248, screen.Width - 28);
        Height = Math.Min(906, screen.Height - 38);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        WindowFrame.Install(this, true);
        StateChanged += (_, _) => SetMaximizeLabel();
        SourceInitialized += (_, _) =>
        {
            var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)!;
            source.AddHook(FrameMessage);
            TitleTheme();
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) Build();
            else ReleaseView();
        };
    }
    internal void Connect(Selection? lastView)
    {
        if (lastView != null)
        {
            (page, period, custom, year, state.Device) = lastView;
            if (state.Device != "all" && !state.Devices().Contains(state.Device)) state.Device = "all";
        }
        tray = new(this, state);
        tray.PanelClosed += ScheduleRelease;
        if (Entry.Probe)
        {
            ShowActivated = false;
            ShowInTaskbar = false;
            Opacity = 0;
        }
        else DetectLayout();
        timer.Tick += Tick;
        timer.Start();
        listener = ThreadPool.RegisterWaitForSingleObject(state.Remote!.Wake,
            (_, _) => Dispatcher.BeginInvoke(Receive), null, Timeout.Infinite, false);
        Receive();
    }
    private void Receive()
    {
        if (stopped) return;
        Guard(() =>
        {
            var actions = state.Remote!.Send(Operation.Commands).Actions!;
            foreach (var action in actions)
            {
                if (stopped) return;
                switch (action.Kind)
                {
                    case View.Open: ShowDashboard(); break;
                    case View.Launch: ShowDashboard(); OfferStartupMigration(); break;
                    case View.Settings: ShowDashboard(7); break;
                    case View.Panel: tray!.OpenPanel(new(action.X, action.Y)); break;
                    case View.Toggle: Toggle(); break;
                    case View.Quit: Quit(); break;
                }
#if KEYTRACE_PROBE
                MemoryProbe.CheckWindow(this, state, action, tray!);
#endif
            }
            ScheduleRelease();
        });
    }
    private async void ScheduleRelease()
    {
        if (stopped || testing || IsVisible || tray?.IsOpen == true) return;
        int id = ++releaseId;
        await System.Threading.Tasks.Task.Delay(350);
        if (id != releaseId || stopped || IsVisible || tray?.IsOpen == true) return;
        if (checking || warning || Application.Current.Windows.OfType<Window>().Any(w => w.IsVisible))
        {
            ScheduleRelease();
            return;
        }
        Guard(() =>
        {
            var selected = new Selection(page, period, custom, year, state.Device);
            if (!state.Remote!.Send(Operation.Release, lastView: selected).Released) { Receive(); return; }
            quitting = true;
            Stop();
            Application.Current.Shutdown();
        });
    }
    internal void CaptureStateChanged()
    {
        if (stopped) return;
        Guard(() =>
        {
            if (state.Remote == null) state.Flush();
            // A queued lock/resume callback may run after the window was hidden.
            if (IsVisible) Build(true);
            else tray?.Refresh();
        });
    }
    private void TitleTheme()
    {
        int value = Skin.Dark ? 1 : 0;
        DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref value, sizeof(int));
    }
    private void ReleaseView()
    {
        pressedMax = false;
        maximize = null;
        live.Clear();
        System.Windows.Input.FocusManager.SetFocusedElement(this, null);
        Content = null;
        scroll = null;
        summary = new();
        state.DropCache();
    }
    internal void ShowDashboard(int? target = null)
    {
        if (stopped) return;
        if (target.HasValue) page = target.Value;
        if (!IsVisible) Show();
        else if (Content == null || target.HasValue) Build();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (ShowActivated) Activate();
    }
    protected override void OnClosing(CancelEventArgs e)
    {
        if (state.Remote?.Disconnected == true) { base.OnClosing(e); return; }
        if (!testing && !quitting && !stopped && tray != null && (P.Consented || state.Counter.Running))
        {
            e.Cancel = true;
            Hide();
            Guard(() => state.Remote?.Send(Operation.Hidden));
            ScheduleRelease();
            return;
        }
        base.OnClosing(e);
        if (!testing && !quitting) Dispatcher.BeginInvoke(Quit);
    }
    internal void Quit()
    {
        if (quitting) return;
        try { state.Flush(); }
        catch (Exception e)
        {
            if (!Ask(e.Message + "\n\n" + T("未保存的计数将丢失，仍要退出？", "Quit and lose unsaved counts?"))) return;
        }
        state.Remote?.Send(Operation.Quit);
        quitting = true;
        Stop();
        Application.Current.Shutdown();
    }
    internal void Stop()
    {
        if (stopped) return;
        stopped = true;
        timer.Stop();
        tray?.Dispose();
        listener?.Unregister(null);
        if (state.Remote != null) return;
        try { state.Flush(); }
        catch (Exception ex) { if (!quitting) MessageBox.Show(ex.Message, "KeyTrace"); }
    }
    private void Tick(object? sender, EventArgs e)
    {
        if (warning || stopped) return;
        try
        {
            var remote = state.Remote!;
            var old = (state.Counter.Running, P.Enabled, remote.Suspended);
            int devices = remote.DevicesChanged;
            remote.Send(Operation.Refresh);
            if (devices != remote.DevicesChanged) DetectLayout();
            var date = Workspace.Today;
            bool rebuild = today != date || old != (state.Counter.Running, P.Enabled, remote.Suspended);
            if (today.Year == year) year = date.Year;
            today = date;
            if (rebuild) CaptureStateChanged();
            if (!rebuild || IsVisible) tray?.Refresh();
            if (!IsVisible || WindowState == WindowState.Minimized || page == 7) return;
            if (state.Revision != revision || lastKpm != Kpm)
            {
                revision = state.Revision;
                lastKpm = Kpm;
                RefreshCurrent();
            }
        }
        catch (Exception ex)
        {
            if (!Application.Current.Dispatcher.HasShutdownStarted) Error(ex.Message);
        }
    }

    private void RefreshCurrent()
    {
        summary = state.Stats(Span, Session);
        foreach (var next in live.ToArray()) next();
    }
    private void ApplyCapture()
    {
        if (testing) return;
        try
        {
            state.Remote?.Send(Operation.Gate, P, checking);
        }
        catch (Exception ex) { P.Enabled = false; Error(ex.Message); }
    }
    internal void Toggle()
    {
        if (checking) return;
        if (state.Demo) { Demo(false); return; }
        if (!P.Consented)
        {
            ShowDashboard();
            if (!ConfirmConsent()) return;
            P.Consented = true;
            P.QuickSetupSeen = true;
        }
        P.Enabled = !P.Enabled;
        setupResult = null;
        ApplyCapture();
        if (P.Enabled) DetectLayout();
        Guard(() => { state.Save(); state.Flush(); });
        if (IsVisible) Build(true);
        tray?.Refresh();
    }
    private void Demo(bool enabled)
    {
        if (state.Counter.Running) return;
        state.ShowExample(enabled);
        ApplyCapture();
        period = Period.Today;
        year = today.Year;
        page = 0;
        Build();
    }
    private void Guard(Action action)
    {
        try { action(); }
        catch (Exception ex) { Error(ex.Message); }
    }
    private void Error(string message)
    {
        if (state.Remote?.Disconnected == true) return;
#if KEYTRACE_PROBE
        warning = true;
        MemoryProbe.Fail(message);
        Application.Current.Shutdown(1);
#else
        if (warning) return;
        warning = true;
        try { MessageBox.Show(message, T("键迹 · 操作未完成", "KeyTrace · Operation failed"), MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { warning = false; }
#endif
    }
    private bool Ask(string message) => MessageBox.Show(this, message, Title, MessageBoxButton.YesNo,
        MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    private void Save(bool rebuild = true, bool inputChanged = false)
    {
        setupResult = null;
        if (inputChanged) ApplyCapture();
        Guard(state.Save);
        if (rebuild) Build(true);
    }
    internal void Navigate(int target)
    {
        page = target;
        if (page == 5 && P.GroupDevices && !state.Demo && !testing)
            state.Connected = RawInput.ConnectedModels();
        Build();
    }
    private void PickDay(DateOnly date)
    {
        custom = new(date, date);
        period = Period.Custom;
        Navigate(0);
    }
    private void SetPeriod(int index)
    {
        if (index == (int)Period.Custom)
        {
            var range = Dates(custom);
            if (range is null) { Build(); return; }
            custom = range.Value;
        }
        period = (Period)index;
        Build();
    }
    internal void Build(bool keepPosition = false)
    {
        // The screenshot harness explicitly renders pages before it creates an HWND.
        if (stopped || (!IsVisible && (!testing || new WindowInteropHelper(this).Handle != 0))) return;
        var offset = keepPosition ? scroll?.VerticalOffset ?? 0 : 0;
        live.Clear();
        Skin.Set(P);
        if (PresentationSource.FromVisual(this) != null) TitleTheme();
        Title = T("键迹 · KeyTrace", "KeyTrace");
        Icon ??= new BitmapImage(new Uri("pack://application:,,,/KeyTrace;component/Assets/KeyTrace.png"));
        if (page != 7) summary = state.Stats(Span, Session);
        string[] icons = ["grid", "keyboard", "mouse", "shortcut", "trend", "devices", "year", "settings"];
        var logo = new Image { Source = Icon, Width = 43, Height = 43, Margin = new(3, 0, 8, 0) };
        var brand = Line(logo, Txt("KeyTrace", 20, bold: true));
        brand.Height = 74;
        var nav = Stack(Gap(3));
        for (int i = 0; i < icons.Length; i++)
        {
            int target = i;
            if (i == 4) nav.Children.Add(Rule(9));
            bool active = page == i;
            var b = Btn(Titles[i], () => Navigate(target));
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            b.Padding = new(14, 0, 10, 0);
            b.Height = 43;
            b.Margin = new(0, 0, 0, 4);
            b.Background = active ? Skin.Tint : Brushes.Transparent;
            b.Content = Line(Ui.Icon(icons[i], 19, active ? Skin.Accent : Skin.Muted), Space(13),
                Txt(Titles[i], P.English ? 14 : 15, active ? Skin.Accent : Skin.Ink, active));
            nav.Children.Add(b);
        }
        var dot = new System.Windows.Shapes.Ellipse
        {
            Fill = Skin.Get(state.Counter.Running ? "Teal" : state.Demo ? "Purple" : "Orange"),
            Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center
        };
        var status = Line(Space(11), dot, Space(9), Txt(Status, 13, Skin.Muted, true));
        var control = IconButton(state.Demo ? "close" : P.Enabled ? "pause" : "play",
            state.Demo ? T("退出示例", "Exit demo") : P.Enabled ? T("暂停", "Pause") : T("开始统计", "Start"), Toggle);
        var footer = Stack(new Border { Background = Skin.Get("Canvas"), CornerRadius = new(12),
            Padding = new(2, 7, 7, 7), Child = Between(status, control) }, Gap(14));
        var side = new DockPanel();
        DockPanel.SetDock(brand, Dock.Top);
        side.Children.Add(brand);
        DockPanel.SetDock(footer, Dock.Bottom);
        side.Children.Add(footer);
        side.Children.Add(new ScrollViewer { Content = nav, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var sidebar = new Border
        {
            Width = 184, Child = side, Background = Skin.Surface, Padding = new(13, 0, 13, 0),
            BorderBrush = Skin.Edge, BorderThickness = new(0, 0, 1, 0)
        };

        var tools = Line();
        if (state.Demo)
        {
            tools.Children.Add(Btn(T("示例数据  ·  退出", "Demo data  ·  Exit"), () => Demo(false)));
            tools.Children.Add(Space());
        }
        if (page != 7)
        {
            var ids = state.Devices();
            if (ids.Length > 1)
            {
                tools.Children.Add(Choice(ids.Select(state.DeviceName), Math.Max(0, Array.IndexOf(ids, state.Device)), 165, i =>
                {
                    state.Device = ids[i];
                    Build();
                }));
                tools.Children.Add(Space());
            }
            if (page == 6) tools.Children.Add(YearSelector());
            else
            {
                if (period == Period.Custom)
                {
                    tools.Children.Add(Btn(RangeText, () => SetPeriod((int)Period.Custom)));
                    tools.Children.Add(Space());
                }
                tools.Children.Add(Choice(Periods, (int)period, 148, SetPeriod));
            }
        }
        WindowChrome.SetIsHitTestVisibleInChrome(tools, true);
        var separator = new Border { Height = 19, Width = 1, Background = Skin.Edge, Margin = new(16, 0, 12, 0) };
        var heading = Between(Txt(Titles[page], 24, bold: true), Line(tools, separator, CaptionControls()));
        heading.Height = 74;
        heading.Margin = new(26, 0, 0, 0);
        var body = Stack();
        if (page == 0 && !state.Demo && (!P.Consented || !P.QuickSetupSeen))
        {
            body.Children.Add(P.Consented ? UpgradeCard() : QuickStartCard());
            body.Children.Add(Gap(17));
        }
        body.Children.Add(page switch
        {
            0 => Overview(), 1 => KeyboardPage(), 2 => MousePage(), 3 => ShortcutPage(),
            4 => Trends(), 5 => DevicesPage(), 6 => ReportPage(), _ => Settings()
        });
        body.Margin = new(26, 3, 26, 24);
        body.MaxWidth = 1490;
        scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly
        };
        var root = new DockPanel();
        DockPanel.SetDock(sidebar, Dock.Left);
        root.Children.Add(sidebar);
        DockPanel.SetDock(heading, Dock.Top);
        root.Children.Add(heading);
        root.Children.Add(scroll);
        root.Background = Skin.Get("Canvas");
        Content = root;
        if (offset > 0) scroll.ScrollToVerticalOffset(offset);
        tray?.Refresh();
    }
    private UIElement YearSelector() => Line(IconButton("left", T("上一年", "Previous year"), () =>
    {
        if (year > 1900) { year--; Build(true); }
    }), Space(12), Txt(year.ToString(), 17, bold: true), Space(12), IconButton("right", T("下一年", "Next year"), () =>
    {
        if (year < 9999) { year++; Build(true); }
    }));
    private Border Live(Func<UIElement> render)
    {
        var host = new Border { Child = render() };
        live.Add(() => host.Child = render());
        return host;
    }
    private TextBlock Value(Func<string> text, double size = 15)
    {
        var label = Txt(text(), size, bold: true);
        live.Add(() => label.Text = text());
        return label;
    }
}
