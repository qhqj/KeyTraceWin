using System.Windows;
using System.Windows.Controls;
using static KeyTrace.Win.Ui;

namespace KeyTrace.Win;

internal sealed partial class MainWindow
{
#if KEYTRACE_PORTABLE
    private static bool Portable => true;
#else
    private static bool Portable => false;
#endif
    private void OfferStartupMigrationCore()
    {
        if (testing || !Portable || !StartupShortcut.Exists ||
            !StartupShortcut.IsOlderCopy(StartupShortcut.Location)) return;
        if (Ask(T("登录自启仍指向旧版键迹。将已有的自启快捷方式切换到当前版本？\n\n",
                  "Your sign-in shortcut still opens an older copy. Point it to this version?\n\n") + Environment.ProcessPath))
            Login(true);
    }
    internal void OfferStartupMigration() => Guard(OfferStartupMigrationCore);

    private UIElement UpdateCard()
    {
        var check = Btn(T("检查更新", "Check for updates"), Updates);
        check.IsEnabled = !state.Demo;
        return Card(Field(T("软件更新", "Software update") + $"     v{ReleaseChannel.Current}",
            check, T("只在点击后连接 GitHub。更新时保留统计、设置和登录自启路径。",
                "Only contacts GitHub on request. Updates keep your history, preferences and sign-in path.")));
    }

    private void Updates()
    {
        if (testing || state.Demo || stopped || checking) return;
        var dialog = Dialog(T("软件更新", "Software update"), 498);
        var status = Hint(T("正在检查 GitHub 上的最新稳定版…", "Checking GitHub for the latest stable release…"), 14);
        var title = Txt($"KeyTrace   v{ReleaseChannel.Current}", 19, bold: true);
        var bar = new ProgressBar { Height = 5, IsIndeterminate = true, Minimum = 0, Maximum = 100, Foreground = Skin.Accent };
        var cancel = Btn(T("关闭", "Close"), dialog.Close);
        cancel.IsCancel = true;
        var install = Btn(T("更新并重启", "Update and restart"), () => { }, true);
        install.Visibility = Visibility.Collapsed;
        var buttons = Line(cancel, Space(), install);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        Fill(dialog, Stack(title, Gap(12), status, Gap(16), bar, Gap(18), buttons));
        var cts = new CancellationTokenSource();
        var token = cts.Token;
        dialog.Closed += (_, _) => { cts.Cancel(); cts.Dispose(); };
        WindowsRelease? next = null;
        void Failed(Exception error)
        {
            if (token.IsCancellationRequested || stopped) return;
            bar.Visibility = install.Visibility = Visibility.Collapsed;
            cancel.Content = T("关闭", "Close");
            title.Text = T("更新未完成", "Update incomplete");
            status.Text = error switch
            {
                InvalidDataException or System.Text.Json.JsonException or KeyNotFoundException or FormatException =>
                    T("版本或下载包校验失败，已停止更新。", "The release or package failed verification."),
                UnauthorizedAccessException =>
                    T("程序文件夹不可写，请将键迹放到可写的本地文件夹。", "Move KeyTrace to a writable local folder."),
                System.Net.Http.HttpRequestException or OperationCanceledException =>
                    T("无法连接 GitHub，请检查网络或稍后重试。", "Could not reach GitHub. Try again later."),
                _ => error.Message
            };
        }
        dialog.Loaded += async (_, _) =>
        {
            try
            {
                next = await ReleaseChannel.CheckAsync(token);
                if (token.IsCancellationRequested || stopped) return;
                bar.Visibility = Visibility.Collapsed;
                if (next == null)
                {
                    status.Text = T("已是最新稳定版。", "You have the latest stable version.");
                    return;
                }
                title.Text = $"v{ReleaseChannel.Current}    →    v{next.Version}";
                if (!Portable ||
                    UpdateInstaller.InstalledVersion(Environment.ProcessPath!) != ReleaseChannel.Current)
                {
                    status.Text = T("仅正式发布的单文件版 KeyTrace.exe 支持应用内更新。", "In-app installation requires the published single-file KeyTrace.exe.");
                    return;
                }
                status.Text = T($"将从 GitHub 下载 {next.Size / 1048576d:N1} MB，校验后保存当前统计并重启。历史、设置和自启路径会保留。",
                    $"Download {next.Size / 1048576d:N1} MB from GitHub, verify the package, save and restart. Your history, preferences and sign-in path stay in place.");
                install.Visibility = Visibility.Visible;
            }
            catch (Exception ex) { Failed(ex); }
        };
        install.Click += async (_, _) =>
        {
            if (next == null || stopped || checking || !install.IsEnabled) return;
            install.IsEnabled = false;
            cancel.Content = T("取消", "Cancel");
            bar.Visibility = Visibility.Visible;
            bar.IsIndeterminate = false;
            status.Text = T("正在下载…", "Downloading…");
            UpdateInstaller? attempt = null;
            try
            {
                attempt = UpdateInstaller.Create(AppContext.BaseDirectory);
                var progress = new Progress<int>(n =>
                {
                    if (token.IsCancellationRequested) return;
                    bar.Value = n;
                    status.Text = n < 100 ? T($"正在下载  {n}%", $"Downloading  {n}%") :
                        T("正在校验下载包…", "Verifying the download…");
                });
                await ReleaseChannel.DownloadAsync(next, attempt.Stage, progress, token);
                if (token.IsCancellationRequested || stopped || quitting) return;
                if (checking || state.Demo) throw new InvalidOperationException(T("请先退出测量或示例。", "Finish calibration or exit the demo first."));
                // The resident waits for this window process before releasing the installed EXE.
                attempt.HandOff(next, state.Flush, state.Remote?.HostId);
                attempt = null;
                state.Remote?.Send(Operation.Quit);
                quitting = true;
                Stop();
                Application.Current.Shutdown();
            }
            catch (Exception ex) { Failed(ex); }
            finally
            {
                try { attempt?.Clean(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        };
        dialog.ShowDialog();
    }
}
