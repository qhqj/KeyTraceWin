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
            if (e.Button == Forms.MouseButtons.Left) OpenPanel();
        };
        notify.BalloonTipClicked += (_, _) => main.ShowDashboard();
    }
    public void NotifyHidden()
    {
        if (notified) return;
        notified = true;
        notify.ShowBalloonTip(2500, "KeyTrace", T("键迹已收起至托盘。右键可暂停或退出。", "Right-click the tray icon to pause or quit."), Forms.ToolTipIcon.Info);
    }
    private void OpenPanel()
    {
        if (panel != null) { panel.Close(); return; }
        var window = new Window
        {
            Width = 354, SizeToContent = SizeToContent.Height, WindowStyle = WindowStyle.None,
            ShowInTaskbar = false, ResizeMode = ResizeMode.NoResize, Topmost = true,
            WindowStartupLocation = WindowStartupLocation.Manual, Title = "KeyTrace"
        };
        panel = window;
        window.Closed += (_, _) => panel = null;
        window.Deactivated += (_, _) => { if (window.IsVisible) window.Close(); };
        window.PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Escape) window.Close(); };
        Refresh();
        window.Measure(new System.Windows.Size(354, double.PositiveInfinity));
        var screen = SystemParameters.WorkArea;
        window.Left = screen.Right - window.Width - 10;
        window.Top = screen.Bottom - window.DesiredSize.Height - 10;
        window.Show();
        window.Activate();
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
        if (panel is not { } window) return;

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
            new KeyboardMap(p, state.Boards.FirstOrDefault(b => b.Id == p.Board) ?? state.Board, data.Total, mini: true),
            Rule(), Pair(ActionButton(T("打开键迹", "Open"), () => main.ShowDashboard(), true),
                ActionButton(ActionText, main.Toggle), gap: 10), Gap(10),
            Between(ActionButton(T("设置", "Settings"), () => main.ShowDashboard(7)), ActionButton(T("退出", "Quit"), main.Quit)));
        if (!window.IsMouseOver || window.Content == null) window.Content = Card(content, 17);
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
