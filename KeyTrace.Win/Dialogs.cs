using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using KeyTrace.Core;
using Microsoft.Win32;
using static KeyTrace.Win.Ui;

namespace KeyTrace.Win;

internal sealed partial class MainWindow
{
    private string? SaveAs(string name, string extension)
    {
        var dialog = new SaveFileDialog
        {
            Title = T("导出", "Export"), FileName = name + "." + extension,
            AddExtension = true, OverwritePrompt = true,
            Filter = $"{extension.ToUpperInvariant()} (*.{extension})|*.{extension}", DefaultExt = "." + extension
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }
    private string? OpenJson()
    {
        var dialog = new OpenFileDialog { Filter = "JSON (*.json)|*.json", CheckFileExists = true };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }
    private Window Dialog(string title, double width) => new()
    {
        Title = title, Owner = this, ShowInTaskbar = false, Icon = Icon,
        Width = Math.Min(width, SystemParameters.WorkArea.Width - 24),
        MaxHeight = SystemParameters.WorkArea.Height - 40, SizeToContent = SizeToContent.Height,
        WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
        Style = (Style)Application.Current.FindResource(typeof(Window)), Background = Skin.Surface
    };
    private static void Fill(Window dialog, UIElement body)
    {
        dialog.Content = new ScrollViewer
        {
            Content = new Border { Child = body, Padding = new(24) },
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
    }
    private UIElement Actions(Window dialog, string label, Func<bool>? ok = null)
    {
        var cancel = Btn(T("取消", "Cancel"), dialog.Close);
        cancel.IsCancel = true;
        var accept = Btn(label, () =>
        {
            try { if (ok?.Invoke() != false) dialog.DialogResult = true; }
            catch (Exception e) { MessageBox.Show(dialog, e.Message, "KeyTrace", MessageBoxButton.OK, MessageBoxImage.Warning); }
        }, true);
        var line = Line(cancel, Space(), accept);
        line.HorizontalAlignment = HorizontalAlignment.Right;
        return line;
    }
    private bool ConfirmConsent()
    {
        var dialog = Dialog(T("启用本机统计", "Enable local counting"), 540);
        Fill(dialog, Stack(Line(Ui.Icon("shield", 24, Skin.Accent), Space(),
                Txt(T("启用键盘和鼠标统计", "Enable keyboard and mouse statistics"), 19, bold: true)),
            Gap(17), Hint(T("启用后，键迹会在你使用其他应用时统计按键频次、按住时长、点击、滚动和相对移动量。鼠标可单独关闭，快捷键和设备分组默认关闭。",
                "While you use other apps, KeyTrace counts keys, hold time, clicks, scrolls and relative movement. Mouse counting can be disabled. Shortcut and device grouping are off by default."), 14),
            Gap(), Hint(T("按本地小时汇总，不保存文本、输入顺序、剪贴板、窗口标题或坐标。数据库和导出文件未额外加密，稀疏的频次仍可能透露习惯。",
                "Only hourly aggregates are kept. No text, input order, clipboard, window titles or coordinates. The database and exports are unencrypted. Sparse counts may reveal habits."), 14),
            Gap(), Hint(T("Windows 无法可靠识别所有密码框，敏感操作前请先暂停。关闭窗口后仍会在托盘运行，下次启动会沿用上次的启用或暂停状态。",
                "Sensitive fields can contribute counts. Pause before entering secrets. Closing the window keeps the tray active. Your running or paused state carries over to the next launch."), 14),
            Gap(22), Actions(dialog, T("同意并启用", "Agree and enable"))));
        return dialog.ShowDialog() == true;
    }
    private Interval? Dates(Interval initial)
    {
        var dialog = Dialog(T("日期区间", "Date range"), 470);
        DatePicker Picker(DateOnly date) => new()
        {
            SelectedDate = date.ToDateTime(TimeOnly.MinValue), DisplayDateStart = new DateTime(1900, 1, 1),
            Height = 34, VerticalContentAlignment = VerticalAlignment.Center, Foreground = Brushes.Black,
            Background = Brushes.White
        };
        var start = Picker(initial.Start);
        var end = Picker(initial.End);
        Fill(dialog, Stack(Pair(Stack(Hint(T("开始日期", "Start")), Gap(5), start),
            Stack(Hint(T("结束日期", "End")), Gap(5), end)), Gap(20),
            Actions(dialog, T("确定", "Apply"), () => start.SelectedDate != null && end.SelectedDate != null)));
        if (dialog.ShowDialog() != true) return null;
        return Interval.Ordered(DateOnly.FromDateTime(start.SelectedDate!.Value), DateOnly.FromDateTime(end.SelectedDate!.Value));
    }
    private void Calibration()
    {
        var dialog = Dialog(T("鼠标校准", "Mouse calibration"), 406);
        var field = new TextBox { Text = P.MouseDpi.ToString() };
        Fill(dialog, Stack(Hint(T("填写鼠标 DPI，填 0 关闭换算。", "Set the mouse DPI, or 0 to turn off conversion.")), Gap(), field, Gap(18),
            Actions(dialog, T("保存", "Save"), () =>
            {
                if (!int.TryParse(field.Text, out var dpi) || dpi is < 0 or > 100000)
                    throw new InvalidDataException("DPI  0 – 100000");
                P.MouseDpi = dpi;
                return true;
            })));
        if (dialog.ShowDialog() == true) Save();
    }
    private void AddShortcut()
    {
        var dialog = Dialog(T("指定快捷键", "Add a shortcut"), 460);
        var modifiers = new[] { "Win", "Ctrl", "Alt", "Shift" }.Select((name, i) =>
            new CheckBox { Content = name, IsChecked = i == 1, Margin = new(0, 0, 10, 0) }).ToArray();
        var keys = Board.Keys.Where(k => k.Code < 256 && Chords.Modifier(k.Code) == 0 && k.Firmware != true)
            .OrderBy(k => Board.Label(k.Code)).ToArray();
        var pick = Choice(keys.Select(k => Board.Label(k.Code)), 0, 174, _ => { });
        Fill(dialog, Stack(Hint(T("至少选择 Ctrl、Alt、Win 中的一个修饰键。", "Choose at least one of Ctrl, Alt or Win.")),
            Gap(), Line(modifiers), Gap(), Between(Txt(T("按键", "Key")), pick), Gap(22),
            Actions(dialog, T("添加", "Add"), () =>
            {
                int flags = 0;
                for (int i = 0; i < modifiers.Length; i++) if (modifiers[i].IsChecked == true) flags |= 1 << i;
                if (pick.SelectedIndex < 0) throw new InvalidDataException(T("请选择按键", "Select a key"));
                int id = Chords.Id(keys[pick.SelectedIndex].Code, flags);
                if (!Chords.Valid(id)) throw new InvalidDataException("Ctrl / Alt / Win");
                P.Allowed.Add(id);
                return true;
            })));
        if (dialog.ShowDialog() == true) Save();
    }

    private void Details(Cap key)
    {
        var dialog = Dialog(Board.Label(key.Code), 628);
        var stroke = key.StrokeIn(M);
        var days = summary.Daily.TakeLast(30).ToArray();
        var history = days.Length == 0 ? (UIElement)Hint(T("所选时段暂无记录。", "No history in this period.")) :
            new Bars(days.Select(d => key.StrokeIn(d.Value).Count).ToArray(), 138,
                days.Select(d => d.Key.ToString("MM/dd")).ToArray());
        Fill(dialog, Stack(Between(Txt(Board.Label(key.Code), 24, bold: true), Chip(RangeText)), Gap(15),
            Pair(Facts((T("按下次数", "Presses"), Num(stroke.Count)),
                    (T("占比", "Share"), Ratio(stroke.Count, M.Presses))),
                Facts((T("平均按住", "Avg. hold"), stroke.Releases == 0 ? "—" : $"{stroke.HeldMS / stroke.Releases} ms"),
                    (T("自动重复", "Repeats"), Num(stroke.Repeats))), gap: 34),
            Rule(16), Txt(T("按键历史 · 最近 30 个有记录的日期", "History · Last 30 recorded days"), 14, bold: true),
            Gap(10), history, Gap(20), Between(Btn(T("自定义键帽", "Customize key"), () =>
            {
                dialog.Close();
                EditOne(key);
            }), Btn(T("关闭", "Close"), dialog.Close, true))));
        dialog.ShowDialog();
    }
    private void EditOne(Cap key)
    {
        var dialog = Dialog(T("另存布局", "Save a new layout"), 496);
        var layout = new TextBox { Text = Board.Name + T(" · 自定义", " · Custom"), MaxLength = 64 };
        var label = new TextBox { Text = key.Text, MaxLength = 18 };
        TextBox Field(double value) => new() { Text = value.ToString(CultureInfo.InvariantCulture) };
        var code = Field(key.Code);
        var x = Field(key.X); var y = Field(key.Y);
        var w = Field(key.W); var h = Field(key.H);
        string[] fingers = P.English ? ["Left pinky", "Left ring", "Left middle", "Left index", "Left thumb", "Right thumb", "Right index", "Right middle", "Right ring", "Right pinky"] :
            ["左小指", "左无名指", "左中指", "左食指", "左拇指", "右拇指", "右食指", "右中指", "右无名指", "右小指"];
        var finger = Choice(fingers, key.Finger, 172, _ => { });
        UIElement FieldRow(string name, UIElement field) => Stack(Hint(name), Gap(5), field);
        double Number(TextBox f) => double.Parse(f.Text, CultureInfo.InvariantCulture);
        Fill(dialog, Stack(FieldRow(T("新布局名称", "Layout name"), layout), Gap(),
            Pair(FieldRow(T("键帽文字", "Legend"), label), FieldRow(T("键码", "KeyTrace code"), code)), Gap(),
            Pair(FieldRow("X", x), FieldRow("Y", y)), Gap(),
            Pair(FieldRow(T("宽度", "Width"), w), FieldRow(T("高度", "Height"), h)), Gap(),
            Between(Txt(T("指法", "Finger")), finger), Gap(16),
            Hint(T("以标准键宽为单位。若要互换键位，请使用设备管理中的实物核对。", "Units are key widths. To swap keys, use the physical layout check in Devices.")),
            Gap(), Actions(dialog, T("保存并使用", "Save and use"), () =>
            {
                int number = int.Parse(code.Text);
                var edited = key with { Code = number, Label = label.Text.Trim(), Win = null, X = Number(x), Y = Number(y),
                    W = Number(w), H = Number(h), Finger = finger.SelectedIndex,
                    Firmware = number == key.Code ? key.Firmware : null, Aliases = number == key.Code ? key.Aliases : null };
                state.AddBoard(Board with { Name = layout.Text.Trim(), Keys = [.. Board.Keys.Select(k => k == key ? edited : k)] });
                return true;
            })));
        if (dialog.ShowDialog() == true) Build(true);
    }
}
