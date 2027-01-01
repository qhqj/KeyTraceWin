using System.Runtime.CompilerServices;
using KeyTrace.Core;
using Forms = System.Windows.Forms;

namespace KeyTrace.Win;

internal static class Entry
{
#if KEYTRACE_PROBE
    internal static bool Probe => true;
    internal static string Folder => Environment.GetEnvironmentVariable("KEYTRACE_PROBE_FOLDER")!;
#else
    internal static bool Probe => false;
    internal static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KeyTrace");
#endif
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.FirstOrDefault() is "--check" or "--finish-update" or "--interface") return RunWindow();
        Forms.Application.SetHighDpiMode(Forms.HighDpiMode.PerMonitorV2);
#if KEYTRACE_PROBE
        return args is ["--memory-probe"] ? MemoryProbe.Run() : 1;
#else
        if (args is ["--memory-probe"]) return 1;
        const string id = @"Local\KeyTraceWin.7b3ed82f";
        using var open = new EventWaitHandle(false, EventResetMode.AutoReset, id + ".open");
        using var mutex = new Mutex(false, id, out bool first);
        if (!first) { open.Set(); return 0; }
        try
        {
            using var state = new Workspace(Folder, resident: true);
            using var host = new Resident(state);
            var listener = ThreadPool.RegisterWaitForSingleObject(open, (_, _) =>
            {
                if (!host.IsDisposed) host.BeginInvoke(() => host.Post(new(View.Open)));
            }, null, Timeout.Infinite, false);
            try
            {
                host.Start(args);
                Forms.Application.Run();
            }
            finally { listener.Unregister(null); }
            return 0;
        }
        catch (Exception ex)
        {
            Forms.MessageBox.Show(ex.Message, "KeyTrace · 启动失败", Forms.MessageBoxButtons.OK, Forms.MessageBoxIcon.Error);
            return 1;
        }
#endif
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunWindow()
    {
        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}

// A hidden top-level HWND keeps WM_INPUT, session and power notifications on one thread.
// Never instantiate WPF in this process, including during login and lock/unlock.
internal sealed class Resident : Forms.Form
{
    private readonly Workspace state;
    private readonly RawInput? input;
    private readonly TrayIcon icon;
    private readonly Forms.Timer timer = new() { Interval = 1000 };
    private readonly Queue<ViewAction> commands = new();
    private InterfaceLink? link;
    private Selection? lastView;
    private long lastSave = Environment.TickCount64;
    private DateOnly today = Workspace.Today;
    private bool quitting, checking, warning;
    private int devices;
    internal int? ChildId => link?.Child.Id;

    internal Resident(Workspace state)
    {
        this.state = state;
        ShowInTaskbar = false;
        _ = Handle;
        state.ApplyRetention();
        if (!Entry.Probe)
        {
            input = new(Handle, state.Counter);
            input.DevicesChanged += () => devices++;
            input.Changed += () => Guard(state.Flush);
            input.Failed += message => BeginInvoke(() => Warn(message));
        }
        icon = new(state, page => Post(new(page == 7 ? View.Settings : View.Open)), Toggle, Quit,
            point => Post(new(View.Panel, point.X, point.Y)));
        timer.Tick += (_, _) => Guard(Tick);
    }
    internal void Start(string[] args)
    {
        try { Apply(); }
        catch (Exception e) { state.Warnings.Add(e.Message); }
        timer.Start();
        Guard(icon.Refresh);
        if (args is ["--updated", var job]) _ = UpdateInstaller.CleanAfterRestart(job);
        if (CanStartInTray(args.Contains("--login", StringComparer.OrdinalIgnoreCase), state.P, state.Warnings.Count) && state.Counter.Running)
        {
            if (!Entry.Probe) icon.NotifyLogin();
        }
        else Post(new(args.Length == 0 ? View.Launch : View.Open));
    }
    internal static bool CanStartInTray(bool login, Preferences preferences, int warningCount) =>
        login && preferences.Consented && preferences.Enabled && warningCount == 0;

    protected override void WndProc(ref Forms.Message m)
    {
        input?.Handle(m.Msg, m.WParam, m.LParam);
        if (m.Msg == 0x0016 && m.WParam != 0) Guard(state.Flush); // WM_ENDSESSION
        base.WndProc(ref m);
    }
    private void Apply()
    {
        try
        {
            if (input == null) state.Counter.Gate(!checking);
            else
            {
                input.CheckingLayout = checking;
                input.Apply();
            }
        }
        catch { state.P.Enabled = false; throw; }
    }
    private void Tick()
    {
        long now = Environment.TickCount64;
        input?.ExpireCursor(now);
        if (today != Workspace.Today)
        {
            today = Workspace.Today;
            state.ApplyRetention();
        }
        if (now - lastSave >= state.P.SaveSeconds * 1000L)
        {
            lastSave = now;
            state.Flush();
        }
        icon.Refresh();
    }
    private void Toggle()
    {
        if (link != null || !state.P.Consented) { Post(new(View.Toggle)); return; }
        Guard(() =>
        {
            state.P.Enabled = !state.P.Enabled;
            Apply();
            state.Save();
            state.Flush();
            icon.Refresh();
        });
    }
    private void Quit()
    {
        if (link != null) { Post(new(View.Quit)); return; }
        try { state.Flush(); }
        catch (Exception e)
        {
            if (Forms.MessageBox.Show(e.Message + "\n\n" + state.P.T("未保存的计数将丢失，仍要退出？", "Quit and lose unsaved counts?"),
                "KeyTrace", Forms.MessageBoxButtons.YesNo, Forms.MessageBoxIcon.Warning, Forms.MessageBoxDefaultButton.Button2)
                != Forms.DialogResult.Yes) return;
        }
        Forms.Application.ExitThread();
    }
    internal void Post(ViewAction action)
    {
        if (quitting) return;
        commands.Enqueue(action);
        if (link?.Closing != true) OpenInterface();
    }
    private void OpenInterface()
    {
        if (link != null) { link.Signal(); return; }
        try
        {
            link = new();
            _ = link.Serve(this);
        }
        catch (Exception e) { commands.Clear(); Warn(e.Message); }
    }
    internal Snapshot Dispatch(Request request)
    {
        ViewAction[]? actions = null;
        string[]? warnings = null;
        switch (request.Kind)
        {
            case Operation.Stamp:
#if KEYTRACE_PROBE
                if (MemoryProbe.FlushOnRead) state.Flush();
#endif
                return new() { Epoch = state.Epoch };
            case Operation.Hello:
                warnings = state.Warnings.ToArray();
                state.Warnings.Clear();
                break;
            case Operation.Commands:
                actions = commands.ToArray();
                commands.Clear();
                break;
            case Operation.Save:
                state.Counter.Options = request.Options ?? throw new InvalidDataException();
                state.Save();
                break;
            case Operation.Gate:
                state.Counter.Options = request.Options ?? throw new InvalidDataException();
                checking = request.Checking || request.Demo;
                icon.Preview = request.Demo;
                Apply();
                icon.Refresh();
                break;
            case Operation.Flush: state.Flush(); break;
            case Operation.Delete: state.Delete(request.Range ?? throw new InvalidDataException()); break;
            case Operation.Restored:
                if (state.P.Enabled || state.Counter.Running) throw new InvalidOperationException();
                state.ResetHistory();
                break;
            case Operation.Hidden:
                if (!Entry.Probe) icon.NotifyHidden();
                return new();
            case Operation.Release:
                if (commands.Count == 0)
                {
                    lastView = request.Demo || !state.P.Consented ? null : request.LastView;
                    link!.Closing = true;
                }
                return new() { Released = link!.Closing };
            case Operation.Quit:
                quitting = link!.Closing = true;
                state.Counter.Gate(false);
                return new();
        }
        var count = state.Counter;
        var now = Environment.TickCount64;
        bool committed = state.Epoch != request.Epoch;
        return new()
        {
            Options = request.Kind == Operation.Hello ? state.P : null,
            LastView = request.Kind == Operation.Hello ? lastView : null,
            Warnings = warnings, Actions = actions, Enabled = state.P.Enabled,
            Suspended = input?.Suspended == true, DevicesChanged = devices, Running = count.Running,
            Speed = count.Kpm(request.Device, now), AllSpeed = count.Kpm("all", now),
            Epoch = state.Epoch, Revision = count.Revision,
            Pending = committed || request.Revision != count.Revision
                ? count.Pending.Select(p => new Row(p.Key, p.Value)).ToArray() : null,
            Created = committed ? count.Session.CreatedHours() : null,
            Overlapping = committed ? count.Session.OverlappingHours() : null
        };
    }
    internal void Disconnected(InterfaceLink sender, string? error)
    {
        if (sender != link) return;
        link.Dispose();
        link = null;
        if (quitting) { Forms.Application.ExitThread(); return; }
        if (checking)
        {
            checking = icon.Preview = false;
            Guard(Apply);
        }
        if (error != null)
        {
            commands.Clear();
            Warn(error);
        }
        if (commands.Count != 0) OpenInterface();
    }
    private void Guard(Action action)
    {
        if (warning) return;
        try { action(); }
        catch (Exception ex)
        {
            state.P.Enabled = false;
            try { Apply(); }
            catch { state.Counter.Gate(false); }
            Warn(ex.Message);
        }
    }
    private void Warn(string message)
    {
        if (warning) return;
        warning = true;
        try
        {
#if KEYTRACE_PROBE
            MemoryProbe.Fail(message);
#else
            Forms.MessageBox.Show(message, "KeyTrace", Forms.MessageBoxButtons.OK, Forms.MessageBoxIcon.Warning);
#endif
        }
        finally { warning = false; }
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing && !IsDisposed)
        {
            timer.Dispose();
            link?.Dispose();
            input?.Dispose();
            icon?.Dispose();
            try { state?.Flush(); }
            catch (Exception e) { Warn(e.Message); }
        }
        base.Dispose(disposing);
    }
}
