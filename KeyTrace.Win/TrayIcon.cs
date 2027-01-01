using System.Drawing;
using System.Globalization;
using Forms = System.Windows.Forms;

namespace KeyTrace.Win;

// Keep the resident notification icon independent of any WPF window or visual tree.
internal sealed class TrayIcon : IDisposable
{
    private readonly Workspace state;
    private readonly Icon icon;
    private readonly Forms.NotifyIcon notify;
    private readonly Forms.ContextMenuStrip menu = new();
    private (long Presses, long Clicks, int Speed, string Status, bool Preview)? lastTip;
    private bool notified, disposed;
    private string T(string zh, string en) => state.P.T(zh, en);
    public bool Preview { get; set; }
    public string ActionText => ToggleText(state, Preview || state.Demo);
    public string Status => StatusText(state, Preview || state.Demo);
    public int Speed => state.Counter.Kpm("all", Environment.TickCount64);
    internal static string ToggleText(Workspace state, bool demo) =>
        demo ? state.P.T("退出示例", "Exit demo") : state.P.Enabled ?
        state.P.T("暂停统计", "Pause") : state.P.Consented ? state.P.T("恢复统计", "Resume") : state.P.T("启用统计", "Enable");
    internal static string StatusText(Workspace state, bool demo) => demo ? state.P.T("示例", "Demo") :
        state.Counter.Running ? state.P.T("统计中", "Active") : state.P.T("已暂停", "Paused");

    public TrayIcon(Workspace state, Action<int?> show, Action toggle, Action quit, Action<Point> panelClick)
    {
        this.state = state;
        using var stream = typeof(TrayIcon).Assembly.GetManifestResourceStream("KeyTrace.ico")!;
        icon = new Icon(stream, 32, 32);
        var open = menu.Items.Add("", null, (_, _) => show(null));
        var action = menu.Items.Add("", null, (_, _) => toggle());
        var settings = menu.Items.Add("", null, (_, _) => show(7));
        menu.Items.Add(new Forms.ToolStripSeparator());
        var exit = menu.Items.Add("", null, (_, _) => quit());
        menu.Opening += (_, _) =>
        {
            open.Text = T("打开键迹", "Open KeyTrace");
            action.Text = ActionText;
            settings.Text = T("设置", "Settings");
            exit.Text = T("退出", "Quit");
        };
        notify = new() { Icon = icon, Text = "KeyTrace", ContextMenuStrip = menu, Visible = !Entry.Probe };
        notify.MouseClick += (_, e) =>
        {
            // WinForms NotifyIcon mouse arguments do not contain the desktop point.
            if (e.Button == Forms.MouseButtons.Left) panelClick(Forms.Cursor.Position);
        };
        notify.BalloonTipClicked += (_, _) => show(null);
    }

    public void NotifyHidden()
    {
        if (notified) return;
        notified = true;
        notify.ShowBalloonTip(2500, "KeyTrace", T("键迹已收起至托盘。右键可暂停或退出。", "Right-click the tray icon to pause or quit."), Forms.ToolTipIcon.Info);
    }
    public void NotifyLogin() => notify.ShowBalloonTip(3000, "KeyTrace",
        T("登录后已恢复本机统计。右键托盘图标可暂停或退出。",
          "Counting resumed at sign-in. Right-click the tray icon to pause or quit."), Forms.ToolTipIcon.Info);

    public void Refresh()
    {
        if (disposed) return;
        var (keys, clicks) = Preview ? (0L, 0L) : state.TrayTotals(Workspace.Today);
        int speed = Preview ? 0 : Speed;
        string status = Status;
        var tip = (keys, clicks, speed, status, Preview);
        if (lastTip == tip) return;
        notify.Text = Preview ? $"KeyTrace · {status}" : string.Create(CultureInfo.InvariantCulture,
            $"KeyTrace · {status}\n{T("按键", "Keys")} {keys:N0}   {T("点击", "Clicks")} {clicks:N0}   {speed} KPM");
        lastTip = tip;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        notify.Visible = false;
        notify.ContextMenuStrip = null;
        notify.Dispose();
        menu.Dispose();
        icon.Dispose();
    }
}
