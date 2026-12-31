using System.Windows;
using System.Windows.Threading;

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
            window.Show();
            listener = ThreadPool.RegisterWaitForSingleObject(open, (_, _) =>
                Dispatcher.BeginInvoke(() => window.ShowDashboard()), null, Timeout.Infinite, false);
            if (state.Warnings.Count > 0) MessageBox.Show(window, string.Join("\n", state.Warnings), "KeyTrace",
                MessageBoxButton.OK, MessageBoxImage.Warning);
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
