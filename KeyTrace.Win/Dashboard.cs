using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using KeyTrace.Core;
using static KeyTrace.Win.Ui;

namespace KeyTrace.Win;

internal sealed partial class MainWindow
{
    private Metrics M => summary.Total;
    private UIElement MetricsStrip(params (string Label, string Icon, Func<string> Read)[] metrics)
    {
        var result = new UniformGrid { Rows = 1 };
        string[] colors = ["Accent", "Teal", "Purple", "Orange"];
        int i = 0;
        foreach (var (label, icon, read) in metrics)
        {
            var accent = Skin.Get(colors[i++ % 4]);
            var tile = new Border { Width = 39, Height = 39, CornerRadius = new(12),
                Background = Skin.Mix(Skin.Surface, accent, Skin.Dark ? .18 : .10),
                Child = Ui.Icon(icon, 21, accent), VerticalAlignment = VerticalAlignment.Center };
            var title = Txt(label, 13, Skin.Muted, true);
            var number = Value(read, 27);
            var body = Stack(title, Gap(4), new Viewbox
            {
                StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left,
                Height = 37, Child = number
            });
            tile.Margin = new(16, 0, 12, 0);
            body.Margin = new(0, 14, 10, 12);
            var row = new DockPanel();
            row.Children.Add(tile);
            row.Children.Add(body);
            result.Children.Add(new Border
            {
                BorderBrush = Skin.Edge, BorderThickness = new(0, 0, i == metrics.Length ? 0 : 1, 0), Child = row
            });
        }
        return Card(result, 0);
    }
    private UIElement HeatLegend()
    {
        var line = Line(Txt(T("少", "Low"), 12, Skin.Muted), Space(7));
        for (int i = 0; i <= 5; i++)
        {
            line.Children.Add(new Border { Width = 17, Height = 11, Background = Skin.Level(i / 5d), CornerRadius = new(3) });
            line.Children.Add(Space(4));
        }
        line.Children.Add(Txt(T(" 多", " High"), 12, Skin.Muted));
        line.Children.Add(Space(14));
        line.Children.Add(Txt(P.Logarithmic ? T("对数", "Log") : T("线性", "Linear"), 12, Skin.Muted));
        return line;
    }
    private ComboBox LayoutPicker(double width = 173) => Choice(state.Boards.Select(b => b.Name),
        state.Boards.IndexOf(Board), width, i => Guard(() => { state.Assign(state.Boards[i]); Build(true); }));

    private Border HeatCard()
    {
        var keyboard = new KeyboardMap(P, Board, M, Details);
        live.Add(() => keyboard.Update(M));
        string[] legends = P.English ? ["No legends", "Legends", "Shift symbols"] : ["隐藏键帽", "标准键帽", "双字符"];
        string[] values = P.English ? ["None", "Count", "%"] : ["无数值", "次数", "%"];
        var tools = Line(Choice(legends, P.Legends, P.English ? 127 : 105, i => { P.Legends = i; Save(); }),
            Space(9), Segment(values, P.Values, i => { P.Values = i; Save(); }), Space(9),
            IconButton("export", T("导出热力图 PNG", "Export heatmap PNG"), () => ExportImage(false, false)));
        var header = Between(Line(Txt(T("按键热力图", "Key heatmap"), 16, bold: true), Space(14), LayoutPicker()), tools);
        return Card(Stack(header, Gap(17), keyboard, Gap(14), Between(HeatLegend(),
            Txt(T("点击键帽查看历史", "Select a key for history"), 12, Skin.Muted))));
    }
    private UIElement Ranking(IEnumerable<(string Name, long Count)> items, bool badges = true, double height = 33,
        SolidColorBrush? color = null)
    {
        var rows = Stack();
        var data = items.ToList();
        if (data.Count == 0)
        {
            var empty = Stack(Ui.Icon("trend", 29, Skin.Muted), Gap(9), Txt(T("此时段暂无数据", "No data in this period"), 13, Skin.Muted));
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Margin = new(0, 45, 0, 38);
            return empty;
        }
        long max = Math.Max(1, data.Max(k => k.Count));
        foreach (var (name, count) in data)
        {
            var bar = new Grid { Height = 7, VerticalAlignment = VerticalAlignment.Center };
            bar.ColumnDefinitions.Add(new() { Width = new(count, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new() { Width = new(max - count, GridUnitType.Star) });
            bar.Children.Add(new Border { Background = color ?? Skin.Heat, CornerRadius = new(4), Opacity = .78 });
            var track = new Border { Background = Skin.Soft, CornerRadius = new(4), Child = bar, Height = 7, VerticalAlignment = VerticalAlignment.Center };
            var label = badges ? (FrameworkElement)Chip(name, Skin.Ink, Skin.Soft) : Txt(name, 13);
            label.HorizontalAlignment = HorizontalAlignment.Left;
            var box = new Border { Width = badges ? 77 : 133, Child = label, Padding = new(0, 0, 9, 0), ToolTip = name };
            var number = Txt(Num(count), 13, bold: true);
            number.MinWidth = 43;
            number.TextAlignment = TextAlignment.Right;
            var line = new DockPanel { Height = height };
            DockPanel.SetDock(box, Dock.Left);
            DockPanel.SetDock(number, Dock.Right);
            line.Children.Add(box);
            line.Children.Add(number);
            track.Margin = new(0, 0, 10, 0);
            line.Children.Add(track);
            rows.Children.Add(line);
        }
        return rows;
    }
    private UIElement TopKeys(int take = 5, bool reverse = false)
    {
        var ranked = Board.Ranking(M);
        return Ranking((reverse ? ranked.Reverse() : ranked).Take(take).Select(p => (Board.Label(p.Code), p.Count)));
    }
    private UIElement Overview()
    {
        var hours = new Bars(summary.Hours, 166);
        live.Add(() => hours.Update(summary.Hours));
        return Stack(MetricsStrip(
            (T("按键次数", "Key presses"), "keyboard", () => Num(M.Presses)),
            (T("鼠标点击", "Mouse clicks"), "mouse", () => Num(M.Clicks)),
            (T("实时 KPM", "Live KPM"), "pulse", () => Num(Kpm)),
            (T("活跃时间", "Active time"), "time", () => Time(M.Active))), Gap(16),
            HeatCard(), Gap(16),
            Pair(Section(T("每小时按键", "Hourly key presses"), hours, Txt("24 h", 12, Skin.Muted)),
                Section(T("常用按键", "Top keys"), Live(() => TopKeys()), Txt("TOP 5", 12, Skin.Muted)), 1.48, 1));
    }

    private UIElement Info(string name, string value) => Between(Txt(name, 14, Skin.Muted), Txt(value, 14, bold: true));
    private UIElement Facts(params (string Name, string Value)[] items)
    {
        var list = Stack();
        foreach (var pair in items)
        {
            if (list.Children.Count > 0) list.Children.Add(Rule(11));
            list.Children.Add(Info(pair.Name, pair.Value));
        }
        return list;
    }
    private UIElement Hands()
    {
        long[] counts = Board.Fingers(M);
        long left = counts.Take(5).Sum(), right = counts.Skip(5).Sum();
        string[] labels = P.English ? ["Pinky", "Ring", "Middle", "Index", "Thumb"] : ["小指", "无名指", "中指", "食指", "拇指"];
        return Pair(Stack(Txt(T("左手  ", "Left  ") + Ratio(left, left + right), 15, Skin.Accent, true), Gap(8),
                Ranking(labels.Select((name, i) => (name, counts[i])))),
            Stack(Txt(T("右手  ", "Right  ") + Ratio(right, left + right), 15, Skin.Get("Teal"), true), Gap(8),
                Ranking(labels.Select((name, i) => (name, counts[9 - i])), color: Skin.Get("Teal"))), gap: 35);
    }
    private UIElement KeyboardPage()
    {
        return Stack(MetricsStrip(
            (T("按键次数", "Key presses"), "keyboard", () => Num(M.Presses)),
            (T("活跃平均 KPM", "Average KPM"), "pulse", () => $"{M.Average:N1}"),
            (T("峰值 KPM", "Peak KPM"), "trend", () => Num(M.Peak)),
            (T("最长连续输入", "Longest run"), "time", () => Time(M.Longest))), Gap(16),
            Pair(Section(T("常用按键", "Most frequent"), Live(() => TopKeys(8)), Txt("TOP 8", 12, Skin.Muted)),
                Section(T("低频按键", "Least frequent"), Live(() => TopKeys(8, true)))),
            Gap(16), Section(T("输入习惯", "Typing habits"), Live(() => Pair(
                Facts((T("空格占比", "Space"), Ratio(M.Count(49), M.Presses)), (T("退格占比", "Backspace"), Ratio(M.Count(51), M.Presses))),
                Facts((T("自动重复", "Auto-repeats"), Num(M.Repeats)), (T("输入活跃", "Active typing"), Time(M.Typing))), gap: 40))),
            Gap(16), Section(T("指法估计", "Finger estimates"), Live(Hands), LayoutPicker()), Gap(16),
            Section(T("未使用按键", "Unused keys"), Live(() =>
            {
                var unused = Board.Keys.Where(k => k.Firmware != true && k.StrokeIn(M).Count == 0).Select(k => Board.Label(k.Code));
                return Hint(string.Join("   ·   ", unused.DefaultIfEmpty(T("都使用过了", "Every key has been used"))));
            })));
    }

    private string CursorDistance() => M.ScreenPixels is double pixels ? $"{pixels:N0} px" : "—";
    private string MouseDistance()
    {
        if (P.MouseDpi > 0 && M.RawDistance > 0) return $"{M.RawDistance * .0254 / P.MouseDpi:N2} m";
        if (M.RawDistance > 0) return $"{M.RawDistance:N0} ct";
        return M.Distance > 0 ? $"{M.Distance:N0} pt" : "—";
    }
    private UIElement MousePage()
    {
        string[] buttons = P.English ? ["Left", "Right", "Middle", "Back", "Forward"] : ["左键", "右键", "中键", "后退侧键", "前进侧键"];
        return Stack(MetricsStrip(
            (T("鼠标点击", "Mouse clicks"), "mouse", () => Num(M.Clicks)),
            (T("光标移动距离", "Cursor travel"), "trend", CursorDistance),
            (T("双击估计", "Double clicks"), "pulse", () => Num(M.Doubles)),
            (T("鼠标活跃时间", "Active time"), "time", () => Time(M.Mouse))), Gap(16),
            Pair(Section(T("按键分布", "Mouse buttons"), Live(() =>
                Ranking(buttons.Select((name, i) => (name, M.Buttons.GetValueOrDefault(i))), false, 38, Skin.Get("Teal"))),
                Switch(P.Mouse, T("统计鼠标", "Count mouse"), b => { P.Mouse = b; Save(inputChanged: true); })),
                Section(T("滚动与移动", "Scroll and motion"), Live(() => Facts(
                    (T("向上滚动", "Up"), $"{M.Up:N1}"), (T("向下滚动", "Down"), $"{M.Down:N1}"),
                    (T("水平滚动", "Horizontal"), $"{M.Horizontal:N1}"),
                    (T("拖拽估计", "Drags"), Num(M.Drags)),
                    (T("原始移动量", "Raw motion"), $"{M.RawDistance:N0} ct"))))),
            Gap(16), Section(T("移动距离", "Travel distance"), Stack(
                Hint(T("光标移动按屏幕像素自动累计，无需校准。仅保存小时总量。旧版记录没有像素数据。",
                    "Screen pixels are counted automatically. Only hourly totals are kept. Earlier versions have no pixel data.")),
                Gap(13), Between(Stack(Value(() => P.MouseDpi > 0 ? T("桌面移动估算  ", "On desk  ") + MouseDistance()
                        : T("桌面移动距离（可选）", "On-desk distance (optional)")),
                    Gap(3), Hint(P.MouseDpi > 0 ? $"{P.MouseDpi:N0} DPI" :
                        T("如需换算成米，可填写鼠标驱动中显示的 DPI。", "Enter the DPI from your mouse software to estimate meters."))),
                    Btn(T("设置 DPI", "Set DPI"), Calibration)),
                Live(() => M.Distance > 0 ? Hint(T("来自 macOS 的单独移动量  ", "Separate macOS motion  ") + $"{M.Distance:N0} pt") : Gap(0))),
                Chip(T("自动统计像素", "Automatic pixels"))),
            Gap(16), Section(T("每小时点击", "Clicks by hour"), Live(() => new Bars(summary.Clicks, 160, accent: Skin.Get("Teal")))));
    }

    private UIElement ShortcutPage()
    {
        var cards = new UniformGrid { Columns = 3 };
        foreach (int id in P.Allowed.OrderBy(Board.Chord))
        {
            var b = IconButton("close", T("移除此组合", "Remove shortcut"), () => { P.Allowed.Remove(id); Save(); });
            b.Background = Brushes.Transparent;
            cards.Children.Add(new Border
            {
                Child = Between(Txt(Board.Chord(id), 13, bold: true), b), Background = Skin.Soft,
                CornerRadius = new(7), Margin = new(0, 0, 10, 10), Padding = new(10, 2, 1, 2)
            });
        }
        return Stack(Section(T("快捷键统计", "Count shortcuts"),
            Hint(T("只统计列表中完全匹配的组合。需包含 Ctrl、Alt 或 Win，自动重复不计入。关闭后保留历史次数。",
                "Only exact combinations on this list count. Ctrl, Alt or Win is required. Repeats are ignored. Disabling keeps historical totals.")),
            Switch(P.Shortcuts, T("统计快捷键", "Count shortcuts"), b => { P.Shortcuts = b; Save(inputChanged: true); })),
            Gap(16), Section(T("使用排行", "Shortcut ranking"), Live(() =>
                Ranking(M.Shortcuts.OrderByDescending(i => i.Value).Select(i => (Board.Chord(i.Key), i.Value)), false, 34, Skin.Get("Purple")))),
            Gap(16), Section(T("指定组合", "Selected combinations"), cards, Line(
                Btn(T("恢复预设", "Reset list"), () => { P.Allowed = Chords.Defaults(); Save(); }),
                Space(), Btn(T("添加组合", "Add shortcut"), AddShortcut, true, "add"))));
    }
}
