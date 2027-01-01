using System.Windows;
using KeyTrace.Core;

namespace KeyTrace.Win;

public partial class App : Application
{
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
        if (e.Args is not ["--interface", var key] || !Guid.TryParseExact(key, "N", out var id))
        {
            Shutdown(1);
            return;
        }
        try
        {
            state = new Workspace(Entry.Folder, initial: new());
            state.Remote = new(id, state);
            var hello = state.Remote.Send(Operation.Hello);
            window = new MainWindow(state);
            MainWindow = window;
            window.Connect(hello.LastView);
            if (state.Warnings.Count > 0)
                MessageBox.Show(string.Join("\n", state.Warnings), "KeyTrace", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
#if KEYTRACE_PROBE
            MemoryProbe.Fail(ex.ToString());
#else
            MessageBox.Show(ex.Message, "KeyTrace · 启动失败", MessageBoxButton.OK, MessageBoxImage.Error);
#endif
            Shutdown(1);
        }
    }
    protected override void OnExit(ExitEventArgs e)
    {
        window?.Stop();
        state?.Dispose();
        base.OnExit(e);
    }
}
