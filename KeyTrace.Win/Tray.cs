using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using KeyTrace.Core;
using Forms = System.Windows.Forms;
using static KeyTrace.Win.Ui;

namespace KeyTrace.Win;

internal sealed class Tray : IDisposable
{
    private readonly MainWindow main;
    private readonly Workspace state;
    private readonly Icon icon;
    private readonly Forms.NotifyIcon notify;
    private readonly Forms.ContextMenuStrip menu = new();
    private Window? panel;
    private bool notified;
    private string T(string zh, string en) => state.P.T(zh, en);
    private string ActionText => state.Demo ? T("退出示例", "Exit demo") : state.P.Enabled ?
        T("暂停统计", "Pause") : state.P.Consented ? T("恢复统计", "Resume") : T("启用统计", "Enable");
    public Tray(MainWindow main, Workspace state)
    {
        this.main = main;
        this.state = state;
        using var stream = typeof(Tray).Assembly.GetManifestResourceStream("KeyTrace.ico")!;
        icon = new Icon(stream, 32, 32);
        notify = new() { Icon = icon, Text = "KeyTrace", ContextMenuStrip = menu, Visible = true };
        menu.Opening += (_, args) =>
        {
            menu.Items.Clear();
            menu.Items.Add(T("打开键迹", "Open KeyTrace"), null, (_, _) => main.ShowDashboard());
            menu.Items.Add(ActionText, null, (_, _) => main.Toggle());
            menu.Items.Add(T("设置", "Settings"), null, (_, _) => main.ShowDashboard(7));
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(T("退出", "Quit"), null, (_, _) => main.Quit());
            args.Cancel = false;
        };
        notify.MouseClick += (_, e) =>
        {
            // WinForms NotifyIcon mouse arguments do not contain the desktop point.
            if (e.Button == Forms.MouseButtons.Left) OpenPanel(Forms.Cursor.Position);
        };
        notify.BalloonTipClicked += (_, _) => main.ShowDashboard();
    }
    public void NotifyHidden()
    {
        if (notified) return;
        notified = true;
        notify.ShowBalloonTip(2500, "KeyTrace", T("键迹已收起至托盘。右键可暂停或退出。", "Right-click the tray icon to pause or quit."), Forms.ToolTipIcon.Info);
    }
    internal void NotifyLogin() => notify.ShowBalloonTip(3000, "KeyTrace",
        T("登录后已恢复本机统计。右键托盘图标可暂停或退出。",
          "Counting resumed at sign-in. Right-click the tray icon to pause or quit."), Forms.ToolTipIcon.Info);
    private void OpenPanel(System.Drawing.Point click)
    {
        if (panel != null) { panel.Close(); return; }
        var window = CreatePanel();
        panel = window;
        window.Closed += (_, _) => panel = null;
        window.Deactivated += (_, _) => { if (window.IsVisible) window.Close(); };
        Refresh();
        TrayPlacement.Open(window, (ScrollViewer)window.Content, click);
        window.Activate();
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
        return window;
    }
    public void Refresh()
    {
        var p = state.P;
        int speed = state.Counter.Kpm("all", Environment.TickCount64);
        var status = state.Demo ? T("示例", "Demo") :
            state.Counter.Running ? T("统计中", "Active") : T("已暂停", "Paused");
        var date = Workspace.Today;
        var data = state.Stats(new(date, date), device: "all");
        string text = $"KeyTrace · {status}\n{T("按键", "Keys")} {Num(data.Total.Presses)}   {T("点击", "Clicks")} {Num(data.Total.Clicks)}   {speed} KPM";
        if (notify.Text != text) notify.Text = text;
        if (panel is not { } window || window.Content is not ScrollViewer view ||
            window.IsMouseOver && view.Content != null) return;
        view.Content = PanelContent(state, window, main, data, status, ActionText, speed);
    }

    internal static Border PanelContent(Workspace state, Window window, MainWindow main, Summary data,
        string status, string actionText, int speed)
    {
        var p = state.P;
        string T(string zh, string en) => p.T(zh, en);
        Button ActionButton(string title, Action action, bool primary = false) => Btn(title, () =>
        {
            window.Close();
            action();
        }, primary);
        var content = Stack(Between(Txt("KeyTrace", 18, bold: true), Chip(status)), Gap(),
            Pair(Stack(Hint(T("今日按键", "Keys today")), Txt(Num(data.Total.Presses), 24, bold: true)),
                Stack(Hint(T("鼠标点击", "Clicks")), Txt(Num(data.Total.Clicks), 24, bold: true))),
            Gap(8), Between(Txt($"{speed} KPM", 13, Skin.Accent, true), Hint(Time(data.Total.Active))),
            Gap(), new Bars(data.Hours, 52, mini: true), Gap(),
            new KeyboardMap(p, state.Boards.FirstOrDefault(b => b.Id == state.DefaultLayout) ?? state.Board, data.Total, mini: true),
            Rule(), Pair(ActionButton(T("打开键迹", "Open"), () => main.ShowDashboard(), true),
                ActionButton(actionText, main.Toggle), gap: 10), Gap(10),
            Pair(ActionButton(T("设置", "Settings"), () => main.ShowDashboard(7)), ActionButton(T("退出", "Quit"), main.Quit), gap: 10));
        return Card(content, 17);
    }
    public void Dispose()
    {
        panel?.Close();
        notify.Visible = false;
        notify.Dispose();
        menu.Dispose();
        icon.Dispose();
    }
}
