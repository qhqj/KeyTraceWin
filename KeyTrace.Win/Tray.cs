using System.Windows;
using System.Windows.Controls;
using KeyTrace.Core;
using static KeyTrace.Win.Ui;

namespace KeyTrace.Win;

internal sealed class Tray : IDisposable
{
    private readonly MainWindow main;
    private readonly Workspace state;
    private Window? panel;
    private Action<Summary?, int>? updatePanel;
    private (DateOnly Day, string Status, string Action, string Layout) panelInfo;
    private long panelRevision;
    private int panelSpeed;

    internal event Action? PanelClosed;
    internal bool IsOpen => panel != null;
#if KEYTRACE_PROBE
    internal void ClosePanel() => panel?.Close();
#endif
    public Tray(MainWindow main, Workspace state)
    {
        this.main = main;
        this.state = state;
    }

    internal void OpenPanel(System.Drawing.Point click)
    {
        if (panel != null) { panel.Close(); return; }
        var window = CreatePanel();
        panel = window;
        window.Closed += (_, _) =>
        {
            panel = null;
            updatePanel = null;
            window.Content = null;
            if (!main.IsVisible) state.DropCache();
            PanelClosed?.Invoke();
        };
        window.Deactivated += (_, _) => { if (window.IsVisible) window.Close(); };
        Refresh();
        TrayPlacement.Open(window, (ScrollViewer)window.Content, click);
        if (window.ShowActivated) window.Activate();
    }
    internal static Window CreatePanel()
    {
        var window = new Window
        {
            Width = 354, Height = 100, WindowStyle = WindowStyle.None, Background = Skin.Surface,
            ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, Topmost = true,
            WindowStartupLocation = WindowStartupLocation.Manual, Title = "KeyTrace",
            Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }
        };
        window.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) window.Close(); };
        if (Entry.Probe) { window.Opacity = 0; window.ShowActivated = false; window.Topmost = false; }
        return window;
    }
    public void Refresh()
    {
        if (panel is not { Content: ScrollViewer view } window) return;
        var date = Workspace.Today;
        var status = TrayIcon.StatusText(state, state.Demo);
        var action = TrayIcon.ToggleText(state, state.Demo);
        var info = (date, status, action, state.DefaultLayout);
        int speed = state.Remote?.AllSpeed ?? state.Counter.Kpm("all", Environment.TickCount64);
        bool rebuild = updatePanel == null || panelInfo != info;
        bool changed = panelRevision != state.Revision;
        if (!rebuild && !changed && speed == panelSpeed) return;
        Summary Today() => state.Stats(new(date, date), device: "all");
        if (rebuild)
            view.Content = PanelContent(state, window, main, Today(), status, action, speed, out updatePanel);
        else
            updatePanel!(changed ? Today() : null, speed);
        panelInfo = info;
        panelRevision = state.Revision;
        panelSpeed = speed;
    }

    internal static Border PanelContent(Workspace state, Window window, MainWindow main, Summary data,
        string status, string actionText, int speed) =>
        PanelContent(state, window, main, data, status, actionText, speed, out _);

    private static Border PanelContent(Workspace state, Window window, MainWindow main, Summary data,
        string status, string actionText, int speed, out Action<Summary?, int> update)
    {
        var p = state.P;
        string T(string zh, string en) => p.T(zh, en);
        Button ActionButton(string title, Action action, bool primary = false) => Btn(title, () =>
        {
            window.Close();
            action();
        }, primary);
        var keys = Txt(Num(data.Total.Presses), 24, bold: true);
        var clicks = Txt(Num(data.Total.Clicks), 24, bold: true);
        var rate = Txt($"{speed} KPM", 13, Skin.Accent, true);
        var active = Hint(Time(data.Total.Active));
        var hours = new Bars(data.Hours, 52, mini: true);
        var board = state.Boards.FirstOrDefault(b => b.Id == state.DefaultLayout) ?? state.Board;
        var keyboard = new KeyboardMap(p, board, data.Total, mini: true);
        update = (next, kpm) =>
        {
            rate.Text = $"{kpm} KPM";
            if (next == null) return;
            keys.Text = Num(next.Total.Presses);
            clicks.Text = Num(next.Total.Clicks);
            active.Text = Time(next.Total.Active);
            hours.Update(next.Hours);
            keyboard.Update(next.Total);
        };
        var content = Stack(Between(Txt("KeyTrace", 18, bold: true), Chip(status)), Gap(),
            Pair(Stack(Hint(T("今日按键", "Keys today")), keys),
                Stack(Hint(T("鼠标点击", "Clicks")), clicks)),
            Gap(8), Between(rate, active), Gap(), hours, Gap(), keyboard,
            Rule(), Pair(ActionButton(T("打开键迹", "Open"), () => main.ShowDashboard(), true),
                ActionButton(actionText, main.Toggle), gap: 10), Gap(10),
            Pair(ActionButton(T("设置", "Settings"), () => main.ShowDashboard(7)), ActionButton(T("退出", "Quit"), main.Quit), gap: 10));
        return Card(content, 17);
    }
    public void Dispose()
    {
        panel?.Close();
    }
}
