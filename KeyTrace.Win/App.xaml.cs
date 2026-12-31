using System.Windows;
using System.Windows.Threading;
using KeyTrace.Core;

namespace KeyTrace.Win;

public partial class App : Application
{
    private Mutex? mutex;
    private EventWaitHandle? open;
    private RegisteredWaitHandle? listener;
    private Workspace? state;
    private MainWindow? window;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Exercise bundled WPF resources and native SQLite without touching an existing session.
        if (e.Args is ["--check"] || e.Args.FirstOrDefault() == "--finish-update")
        {
            try
            {
                using var database = new Store(":memory:");
                Skin.Set(new Preferences { Theme = 1 });
                var ready = FindResource("CaptionControl") is Style && FindResource(typeof(Window)) is Style
                    && Board.Presets().Any(b => b.Id == "tkl") && !database.Read(Interval.All).Any();
                if (ready && e.Args[0] == "--finish-update")
                    ready = e.Args is [_, var nonce, var pid] && UpdateInstaller.Finish(nonce, pid);
                Shutdown(ready ? 0 : 1);
            }
            catch (Exception ex)
            {
                if (e.Args[0] == "--finish-update")
                    MessageBox.Show(ex.Message, "KeyTrace · 更新未完成 / Update failed", MessageBoxButton.OK, MessageBoxImage.Warning);
                Shutdown(1);
            }
            return;
        }
        const string id = @"Local\KeyTraceWin.7b3ed82f";
        open = new EventWaitHandle(false, EventResetMode.AutoReset, id + ".open");
        mutex = new Mutex(false, id, out bool first);
        if (!first)
        {
            open.Set();
            Shutdown();
            return;
        }
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KeyTrace");
            state = new Workspace(folder);
            state.ApplyRetention();
            window = new MainWindow(state);
            MainWindow = window;
            window.Start(e.Args.Contains("--login", StringComparer.OrdinalIgnoreCase));
            listener = ThreadPool.RegisterWaitForSingleObject(open, (_, _) =>
                Dispatcher.BeginInvoke(() => window.ShowDashboard()), null, Timeout.Infinite, false);
            if (state.Warnings.Count > 0) MessageBox.Show(window, string.Join("\n", state.Warnings), "KeyTrace",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            if (e.Args is ["--updated", var job]) _ = UpdateInstaller.CleanAfterRestart(job);
            else if (e.Args.Length == 0) window.OfferStartupMigration();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "KeyTrace · 启动失败", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }
    protected override void OnExit(ExitEventArgs e)
    {
        listener?.Unregister(null);
        window?.Stop();
        state?.Dispose();
        open?.Dispose();
        mutex?.Dispose();
        base.OnExit(e);
    }
}
