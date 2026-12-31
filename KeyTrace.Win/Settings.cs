using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using KeyTrace.Core;
using Forms = System.Windows.Forms;
using static KeyTrace.Win.Ui;

namespace KeyTrace.Win;

internal sealed partial class MainWindow
{
    private static UIElement Field(string label, UIElement control, string? caption = null)
    {
        var text = Stack(Txt(label, 14));
        if (caption != null) { text.Children.Add(Gap(3)); text.Children.Add(Hint(caption, 12)); }
        text.Margin = new(0, 0, 15, 0);
        var row = Between(text, control);
        row.MinHeight = 33;
        text.VerticalAlignment = VerticalAlignment.Center;
        return row;
    }
    private static StackPanel Fields(params UIElement[] fields)
    {
        var items = Stack();
        foreach (var f in fields)
        {
            if (items.Children.Count > 0) items.Children.Add(Rule(10));
            items.Children.Add(f);
        }
        return items;
    }
    private UIElement Settings()
    {
        var idle = new[] { 5, 10, 15, 30, 60, 120 };
        var save = new[] { 10, 30, 60, 120, 300 };
        var keep = new[] { 0, 7, 30, 90, 180, 365, 730 };
        var palette = Choice(P.English ? ["Ocean", "Jade", "Iris", "Custom"] : ["海蓝", "青绿", "鸢紫", "自定义"], P.Palette, 142,
            i => { P.Palette = i; Save(); });
        var swatch = Btn(" ", PickColor);
        swatch.Background = Skin.Heat;
        swatch.Width = 36;
        swatch.ToolTip = T("选择热力颜色", "Choose heat color");
        var general = Section(T("通用", "General"), Fields(
            Field(T("语言", "Language"), Choice(["简体中文", "English"], P.English ? 1 : 0, 190,
                i => { P.English = i == 1; Save(); })),
            Field(T("外观", "Appearance"), Choice(P.English ? ["System", "Light", "Dark"] : ["跟随系统", "浅色", "深色"],
                P.Theme, 190, i => { P.Theme = i; Save(); })),
            Field(T("热力图配色", "Heatmap color"), Line(swatch, Space(12), palette)),
            Field(T("热力图刻度", "Heat scale"), Segment(P.English ? ["Linear", "Logarithmic"] : ["线性", "对数"],
                P.Logarithmic ? 1 : 0, i => { P.Logarithmic = i == 1; Save(); })),
            RealOnly(Field(T("登录时打开键迹", "Open at sign-in"), Switch(!testing && File.Exists(StartupFile), T("登录启动", "Open at sign-in"), Login),
                T("在当前用户的启动文件夹中创建可见快捷方式。", "Adds a shortcut in your Windows Startup folder.")))));
        var collection = Section(T("统计与隐私", "Counting and privacy"), Fields(
            Field(Status, Btn(state.Demo ? T("退出示例", "Exit demo") : P.Enabled ? T("暂停统计", "Pause") : T("启用统计", "Enable"), Toggle, true),
                T("关闭窗口后可在系统托盘暂停或退出。输入敏感信息前请暂停。", "Use the system tray to pause or quit. Pause before sensitive input.")),
            Field(T("统计鼠标", "Mouse statistics"), Switch(P.Mouse, T("统计鼠标", "Mouse"), b => { P.Mouse = b; Save(inputChanged: true); })),
            Field(T("单独统计自动重复", "Count auto-repeat separately"), Switch(P.Repeats, T("自动重复", "Repeats"), b => { P.Repeats = b; Save(false); })),
            Field(T("空闲判定", "Idle threshold"), Choice(idle.Select(n => $"{n} s"), Array.IndexOf(idle, P.Idle), 132,
                i => { P.Idle = idle[i]; Save(false); })),
            Field(T("自动保存", "Save interval"), Choice(save.Select(n => $"{n} s"), Array.IndexOf(save, P.SaveSeconds), 132,
                i => { P.SaveSeconds = save[i]; Save(false); })),
            RealOnly(Field(T("数据保留期限", "Retention"), Choice(keep.Select(n => n == 0 ? T("永久", "Forever") : $"{n} {T("天", "days")}"),
                Array.IndexOf(keep, P.KeepDays), 132, i =>
                {
                    if (keep[i] == 0 || Ask(T($"将删除最近 {keep[i]} 天以外的旧统计，确定继续？", $"Delete statistics older than {keep[i]} days?")))
                    {
                        P.KeepDays = keep[i];
                        Guard(() => { state.Save(); state.ApplyRetention(); });
                    }
                    Build(true);
                })))));
        var backup = Section(T("数据管理", "Data management"), Fields(
            Field(T("导出全部设备的小时统计", "All devices and hours"), Line(
                Btn(T("备份 JSON", "Backup JSON"), () => ExportData(false)), Space(), Btn(T("导出 CSV", "Export CSV"), () => ExportData(true))),
                T("备份不含布局和设置。文件未额外加密。", "Layouts and settings are separate. Files are unencrypted.")),
            Field(T("恢复备份", "Restore backup"), Btn(T("选择 JSON", "Choose JSON"), RestoreBackup),
                T("先校验文件，再暂停统计并替换所有设备的数据。", "Validates first, pauses counting and replaces all statistics.")),
            Field(T("清除统计", "Delete statistics"), Line(Btn(T("指定日期", "Date range"), () => DeleteRange(false)),
                Space(), Btn(T("清空全部统计", "Delete all hours"), () => DeleteRange(true))),
                T("适用于全部设备，保留布局和偏好设置。", "All devices. Layouts and preferences are retained.")),
            Field(T("本机目录", "Local folder"), Btn(T("打开文件夹", "Open folder"), () => Guard(() =>
                Process.Start(new ProcessStartInfo(state.Folder) { UseShellExecute = true }))), state.Folder)));
        backup.IsEnabled = !state.Demo;
        var about = Fields(Field("KeyTrace   ·   Windows    1.0.0", Line(
                P.Consented && !state.Demo ? Btn(T("撤回同意", "Withdraw consent"), Withdraw) : Space(0), Space(),
                Btn(T("退出程序", "Quit"), Quit)),
                T("MIT 开源  ·  运行时离线  ·  数据仅存本机", "MIT license  ·  Offline  ·  Local storage")));
        var content = Stack(general, Gap(16), collection, Gap(16), backup, Gap(16), Card(about));
        if (!state.Counter.Running && !state.Demo)
        {
            content.Children.Add(Gap());
            content.Children.Add(Btn(T("浏览示例数据", "Explore demo data"), () => Demo(true)));
        }
        return content;
    }
    private UIElement RealOnly(UIElement control)
    {
        control.IsEnabled = !state.Demo;
        return control;
    }
    private void PickColor()
    {
        var color = Skin.Heat.Color;
        using var dialog = new Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(color.R, color.G, color.B) };
        if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
        P.CustomColor = $"#{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}";
        P.Palette = 3;
        Save();
    }
    private static string StartupFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "KeyTrace for Windows.lnk");
    private void Login(bool enabled)
    {
        if (testing) return;
        Guard(() =>
        {
            if (enabled)
            {
                var shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true)!)!;
                dynamic shortcut = ((dynamic)shell).CreateShortcut(StartupFile);
                shortcut.TargetPath = Environment.ProcessPath!;
                shortcut.Description = "KeyTrace for Windows";
                shortcut.WorkingDirectory = AppContext.BaseDirectory;
                shortcut.Save();
            }
            else File.Delete(StartupFile);
        });
        Build(true);
    }
    private void Withdraw()
    {
        if (!Ask(T("停止统计并撤回同意？现有数据将保留。", "Stop and withdraw consent? Existing statistics will be kept."))) return;
        P.Enabled = P.Consented = false;
        ApplyCapture();
        Guard(() => { state.Save(); state.Flush(); });
        Build(true);
    }
    private void ExportData(bool csv) => Guard(() =>
    {
        if (state.Demo) return;
        string? path = SaveAs("KeyTrace-" + DateTime.Now.ToString("yyyyMMdd-HHmm"), csv ? "csv" : "json");
        if (path == null) return;
        state.Flush();
        var rows = state.Database.Read(Interval.All);
        if (csv) Data.Write(path, s => Data.Csv(s, rows));
        else Data.Save(path, new Archive(1, rows.ToList()));
    });
    private void RestoreBackup() => Guard(() =>
    {
        if (state.Demo || OpenJson() is not { } path) return;
        List<Row> rows;
        using (var file = File.OpenRead(path)) rows = Data.ReadArchive(file);
        if (rows.Count == 0) throw new InvalidDataException(T("备份为空。", "Backup is empty."));
        if (!Ask(T($"用 {Num(rows.Count)} 条小时汇总替换全部历史？请先备份。恢复后将保持暂停。",
            $"Replace all data with {Num(rows.Count)} hourly records? Back up first. Counting will stay paused."))) return;
        P.Enabled = false;
        ApplyCapture();
        state.Save();
        state.Restore(rows);
        Build(true);
        MessageBox.Show(this, T("恢复已完成。", "Backup restored."), Title);
    });
    private void DeleteRange(bool all) => Guard(() =>
    {
        if (state.Demo) return;
        Interval? span = all ? Interval.All : Dates(new(today, today));
        if (span == null) return;
        var label = all ? T("全部日期", "All dates") : $"{span.Value.Start:yyyy-MM-dd} — {span.Value.End:yyyy-MM-dd}";
        if (!Ask(label + "\n" + T("永久删除所有设备在这些日期的统计？此操作无法撤销。",
            "Delete this period for all devices? This cannot be undone."))) return;
        state.Delete(span.Value);
        state.Device = "all";
        Build(true);
    });
}
