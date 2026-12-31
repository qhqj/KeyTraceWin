using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
    private RawInput? input;
    private Tray? tray;
    private bool quitting, stopped, warning, checking;
    private long lastSave = Environment.TickCount64, revision = -1;
    private int lastKpm = -1;
    private DateOnly today = Workspace.Today;
    private Period period = Period.Today;
    private Interval custom = new(Workspace.Today, Workspace.Today);
    private int year = Workspace.Today.Year;
    private int page;
    private ScrollViewer scroll = new();
    private Summary summary = new();
    private Interval Span => page == 6 ? Interval.Year(year) : Interval.Resolve(period, today, custom);
    private bool Session => period == Period.Session && page != 6;
    private int Kpm => state.Counter.Kpm(state.Device, Environment.TickCount64);
    private string[] Titles => P.English
        ? ["Overview", "Keyboard", "Mouse", "Shortcuts", "Trends", "Devices", "Year in review", "Settings"]
        : ["概览", "键盘", "鼠标", "快捷键", "历史趋势", "设备管理", "年度报告", "设置"];
    private string[] Periods => P.English
        ? ["Live session", "Today", "Yesterday", "Last 7 days", "Last 30 days", "This week", "This month", "This year", "All time", "Custom dates"]
        : ["实时会话", "今日", "昨日", "最近 7 天", "最近 30 天", "本周", "本月", "本年", "全部时间", "自定义日期"];
    private string RangeText => period == Period.Custom ? $"{custom.Start:yyyy-MM-dd} — {custom.End:yyyy-MM-dd}" : Periods[(int)period];
    private string Status => state.Demo ? T("示例数据", "Demo data") : state.Counter.Running
        ? T("统计中", "Active") : input?.Suspended == true ? T("系统暂停", "Suspended") :
            P.Consented ? T("已暂停", "Paused") : T("未启用", "Off");

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int value, int size);
    internal MainWindow(Workspace state, bool testing = false)
    {
        this.state = state;
        this.testing = testing;
        Skin.Set(P);
        Style = (Style)Application.Current.FindResource(typeof(Window));
        Title = T("键迹 · KeyTrace", "KeyTrace");
        Icon = new BitmapImage(new Uri("pack://application:,,,/KeyTrace;component/Assets/KeyTrace.png"));
        var screen = SystemParameters.WorkArea;
        MinWidth = Math.Min(970, screen.Width - 12);
        MinHeight = Math.Min(602, screen.Height - 12);
        Width = Math.Min(1248, screen.Width - 28);
        Height = Math.Min(906, screen.Height - 38);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        SourceInitialized += (_, _) =>
        {
            TitleTheme();
            if (testing) return;
            input = new((HwndSource)PresentationSource.FromVisual(this)!, state.Counter, P);
            input.Changed += () => Dispatcher.BeginInvoke(() => Guard(() => { state.Flush(); Build(); }));
            input.Failed += message => Dispatcher.BeginInvoke(() => Error(message));
            tray = new(this, state);
            ApplyCapture();
            Build();
            timer.Tick += Tick;
            timer.Start();
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible && !testing) ReleaseView(); };
        Build();
    }
    private void TitleTheme()
    {
        int value = Skin.Dark ? 1 : 0;
        DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref value, sizeof(int));
    }
    private void ReleaseView()
    {
        live.Clear();
        Content = null;
        scroll = new();
        summary = new();
        state.DropCache();
    }
    internal void ShowDashboard(int? target = null)
    {
        if (target.HasValue) page = target.Value;
        if (Content == null || target.HasValue) Build();
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!testing && !quitting && tray != null && (P.Consented || state.Counter.Running))
        {
            e.Cancel = true;
            Hide();
            tray.NotifyHidden();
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
        input?.Dispose();
        try { state.Flush(); }
        catch (Exception ex) { if (!quitting) MessageBox.Show(ex.Message, "KeyTrace"); }
    }
    private void Tick(object? sender, EventArgs e)
    {
        if (warning || stopped) return;
        try
        {
            var date = Workspace.Today;
            if (today != date)
            {
                if (today.Year == year) year = date.Year;
                today = date;
                state.ApplyRetention();
                if (IsVisible) Build();
            }
            if (Environment.TickCount64 - lastSave >= P.SaveSeconds * 1000L)
            {
                state.Flush();
                lastSave = Environment.TickCount64;
            }
            tray?.Refresh();
            if (!IsVisible || WindowState == WindowState.Minimized || page == 7) return;
            if (state.Counter.Revision != revision || lastKpm != Kpm)
            {
                revision = state.Counter.Revision;
                lastKpm = Kpm;
                RefreshCurrent();
            }
        }
        catch (Exception ex)
        {
            P.Enabled = false;
            ApplyCapture();
            lastSave = Environment.TickCount64;
            Error(ex.Message);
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
            if (input == null) return;
            input.CheckingLayout = checking || state.Demo;
            input.Apply();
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
        }
        P.Enabled = !P.Enabled;
        ApplyCapture();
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
        if (warning) return;
        warning = true;
        try { MessageBox.Show(message, T("键迹 · 操作未完成", "KeyTrace · Operation failed"), MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally { warning = false; }
    }
    private bool Ask(string message) => MessageBox.Show(this, message, Title, MessageBoxButton.YesNo,
        MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
    private void Save(bool rebuild = true, bool inputChanged = false)
    {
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
        var offset = keepPosition ? scroll.VerticalOffset : 0;
        live.Clear();
        Skin.Set(P);
        if (PresentationSource.FromVisual(this) != null) TitleTheme();
        Title = T("键迹 · KeyTrace", "KeyTrace");
        if (page != 7) summary = state.Stats(Span, Session);
        string[] icons = ["grid", "keyboard", "mouse", "shortcut", "trend", "devices", "year", "settings"];
        var logo = new Image { Source = Icon, Width = 46, Height = 46, Margin = new(1, 0, 9, 0) };
        var brand = Line(logo, Stack(Txt("KeyTrace", 20, bold: true), Txt("键迹", 12, Skin.Muted)));
        brand.Margin = new(6, 20, 0, 23);
        var nav = Stack(brand);
        for (int i = 0; i < icons.Length; i++)
        {
            int target = i;
            bool active = page == i;
            var b = Btn(Titles[i], () => Navigate(target));
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            b.Padding = new(14, 0, 10, 0);
            b.Height = 44;
            b.Margin = new(0, 0, 0, 4);
            b.Background = active ? Skin.Tint : Brushes.Transparent;
            b.Content = Line(Ui.Icon(icons[i], 19, active ? Skin.Accent : Skin.Muted), Space(14),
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
        var footer = Stack(Rule(12), Between(status, control), Gap(17));
        var side = new DockPanel();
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
        var heading = Between(Txt(Titles[page], 27, bold: true), tools);
        var body = Stack(heading, Gap(20));
        if (page == 0 && !P.Consented && !state.Demo)
        {
            var banner = Between(Stack(Txt(T("统计尚未启用", "Counting is off"), 14, Skin.Accent, true), Gap(3),
                Hint(T("只在本机保存每小时的汇总数据。可先用示例数据浏览。", "Hourly totals stay on this PC. You can explore a demo first."))),
                Line(Btn(T("查看示例", "Try demo"), () => Demo(true)), Space(), Btn(T("启用统计", "Enable"), Toggle, true)));
            body.Children.Add(new Border { Child = banner, Padding = new(17, 12, 17, 12), Background = Skin.Tint, CornerRadius = new(12) });
            body.Children.Add(Gap(17));
        }
        body.Children.Add(page switch
        {
            0 => Overview(), 1 => KeyboardPage(), 2 => MousePage(), 3 => ShortcutPage(),
            4 => Trends(), 5 => DevicesPage(), 6 => ReportPage(), _ => Settings()
        });
        body.Margin = new(26, 21, 26, 24);
        body.MaxWidth = 1490;
        scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly
        };
        var root = new DockPanel();
        DockPanel.SetDock(sidebar, Dock.Left);
        root.Children.Add(sidebar);
        root.Children.Add(scroll);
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
