using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using KeyTrace.Core;
using static KeyTrace.Win.Ui;

namespace KeyTrace.Win;

internal sealed partial class MainWindow
{
    private UIElement DailyChart(bool clicks)
    {
        var start = Span.Start;
        var end = Span.End;
        if (period is Period.All or Period.Session)
        {
            start = summary.Daily.Count == 0 ? today : summary.Daily.First().Key;
            end = summary.Daily.Count == 0 ? today : summary.Daily.Last().Key;
        }
        int days = end.DayNumber - start.DayNumber + 1;
        int step = (int)Math.Ceiling(days / 80d);
        var totals = new long[(days + step - 1) / step];
        foreach (var (day, m) in summary.Daily)
        {
            var bin = (day.DayNumber - start.DayNumber) / step;
            if (bin >= 0 && bin < totals.Length) totals[bin] += clicks ? m.Clicks : m.Presses;
        }
        var labels = Enumerable.Range(0, totals.Length).Select(i => start.AddDays(i * step)
            .ToString(days > 365 ? "yy/MM" : "MM/dd")).ToArray();
        return Stack(new Bars(totals, 166, labels, clicks ? Skin.Get("Teal") : Skin.Heat),
            step > 1 ? Hint(T($"每柱 {step} 天，标注区间首日", $"{step} days per bar, labelled by start date"), 12) : Gap(0));
    }
    private UIElement Trends()
    {
        var previous = Span.Previous;
        string Delta(long value, long prior) => prior == 0 ? "—" : $"{(value - prior) * 100d / prior:+0.0;-0.0;0}%";
        UIElement comparison = previous.HasValue
            ? Section(T("与上一等长时段对比", "Previous period"), Live(() =>
            {
                var old = state.Stats(previous.Value).Total;
                return Pair(Facts((T("本期按键", "Current keys"), Num(M.Presses)),
                        (T("上期按键", "Previous keys"), Num(old.Presses)), (T("变化", "Change"), Delta(M.Presses, old.Presses))),
                    Facts((T("本期点击", "Current clicks"), Num(M.Clicks)), (T("上期点击", "Previous clicks"), Num(old.Clicks)),
                        (T("变化", "Change"), Delta(M.Clicks, old.Clicks))), gap: 50);
            }), Hint($"{previous.Value.Start:yyyy-MM-dd} — {previous.Value.End:yyyy-MM-dd}"))
            : Hint(T("选择一个日期区间即可比较上一时段。", "Select a date range to compare previous totals."));
        return Stack(comparison, Gap(16), Pair(
            Section(T("每日按键", "Daily key presses"), Live(() => DailyChart(false))),
            Section(T("每日点击", "Daily clicks"), Live(() => DailyChart(true)))),
            Gap(16), Section(T("活动日历", "Activity calendar"), Stack(
                Live(() => new YearGrid(year, state.Stats(Interval.Year(year)).Daily, P, PickDay)), Gap(3),
                Between(HeatLegend(), Hint(T("按键与点击合计  ·  选择日期查看热力图", "Keys + clicks  ·  Select a day to view its heatmap"), 12))), YearSelector()),
            Gap(16), Pair(Section(T("每小时活跃时间", "Active seconds per hour"), Live(() => new Bars(summary.Active, 157)), Txt(T("秒", "sec"), 12, Skin.Muted)),
                Section(T("星期分布", "Keys by weekday"), Live(() => new Bars(summary.Weekdays, 157,
                    P.English ? ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"] : ["一", "二", "三", "四", "五", "六", "日"])) )));
    }

    private UIElement YearBody()
    {
        var busy = summary.Daily.Where(x => x.Value.Presses > 0).OrderByDescending(x => x.Value.Presses).FirstOrDefault();
        var top = M.Shortcuts.OrderByDescending(x => x.Value).FirstOrDefault();
        var hands = Board.Fingers(M);
        long left = hands.Take(5).Sum(), total = hands.Sum();
        int hour = Array.IndexOf(summary.Hours, summary.Hours.Max());
        var hero = new Border
        {
            Background = new LinearGradientBrush(Skin.ColorBrush("#174791").Color, Skin.ColorBrush("#387BDA").Color, 12),
            CornerRadius = new(15), Padding = new(26, 22, 26, 25),
            Child = Stack(Between(Txt($"{year}   {T("年度报告", "Year in review")}", 26, Brushes.White, true),
                Txt("KeyTrace    /    " + state.DeviceName(state.Device), 15, Brushes.White)), Gap(20),
                Pair(Pair(Stat(T("按键次数", "Key presses"), Num(M.Presses)), Stat(T("鼠标点击", "Clicks"), Num(M.Clicks))),
                    Pair(Stat(T("活跃时间", "Active time"), Time(M.Active)), Stat(T("最长连续天数", "Longest streak"), $"{summary.Streak()} {T("天", "days")}"))))
        };
        UIElement Stat(string label, string content) => Stack(Txt(label, 13, Skin.ColorBrush("#E0ECFF")), Gap(4),
            new Viewbox { Child = Txt(content, 27, Brushes.White, true), Height = 36, HorizontalAlignment = HorizontalAlignment.Left,
                StretchDirection = System.Windows.Controls.StretchDirection.DownOnly });
        return Stack(hero, Gap(16), Pair(Section(T("常用按键", "Top keys"), TopKeys(10), Hint("TOP 10")),
            Section(T("年度记录", "Highlights"), Facts(
                (T("最忙的一天", "Busiest day"), busy.Value == null ? "—" : $"{busy.Key:yyyy-MM-dd}"),
                (T("单日按键", "Daily best"), Num(busy.Value?.Presses ?? 0)),
                (T("最忙时段", "Peak hour"), M.Presses == 0 ? "—" : $"{hour:00}:00 – {hour + 1:00}:00"),
                (T("峰值 KPM", "Peak KPM"), Num(M.Peak)),
                (T("常用快捷键", "Top shortcut"), top.Value == 0 ? "—" : Board.Chord(top.Key)),
                (T("左手 / 右手", "Left / Right"), $"{Ratio(left, total)} / {Ratio(total - left, total)}"),
                (T("光标移动距离", "Cursor travel"), CursorDistance()),
                (T("鼠标移动", "Mouse travel"), MouseDistance()),
                (T("活跃天数", "Active days"), Num(summary.Daily.Count(d => d.Value.Active > 0)))))),
            Gap(16), Section(T("年度按键热力图", "Annual heatmap"),
                Stack(new KeyboardMap(P, Board, M), Gap(10), HeatLegend()), Hint(Board.Name)),
            Gap(16), Section(T("年度活动日历", "Activity calendar"), new YearGrid(year, summary.Daily, P, PickDay)),
            Gap(14), Between(Hint("KeyTrace   ·   Windows"), Hint(state.Demo ? T("示例数据", "Example data") : $"{year}")));
    }

    private UIElement ReportPage() => Stack(Between(Line(LayoutPicker()), Line(
        Btn(T("导出长图", "Save PNG"), () => ExportImage(true, false), icon: "export"), Space(),
        Btn(T("导出 PDF", "Save PDF"), () => ExportImage(true, true), true, "export"))), Gap(16), Live(YearBody));

    internal FrameworkElement Printable(bool annual)
    {
        UIElement body = annual ? YearBody() : Card(Stack(
            Between(Txt(T("按键热力图", "Key heatmap"), 23, bold: true), Txt("KeyTrace  ·  " + Board.Name, 16, Skin.Muted)),
            Gap(6), Hint($"{RangeText}    ·    {state.DeviceName(state.Device)}    ·    {Num(M.Presses)} {T("次按键", "keys")}" +
                (state.Demo ? T("    ·    示例数据", "    ·    Example data") : "")), Gap(23),
            new KeyboardMap(P, Board, M), Gap(16), HeatLegend()), 28);
        return new Border { Background = Skin.Get("Canvas"), Width = 1100, Child = body, Padding = new(24) };
    }

    private void ExportImage(bool annual, bool pdf)
    {
        string what = annual ? $"Year-{year}" : $"Heatmap-{today:yyyyMMdd}";
        var path = SaveAs($"KeyTrace-{what}", pdf ? "pdf" : "png");
        if (path == null) return;
        Guard(() =>
        {
            RefreshCurrent();
            var sheet = Printable(annual);
            var bitmap = Export.Render(sheet, 3);
            Data.Write(path, stream =>
            {
                if (pdf) Export.Pdf(bitmap, stream);
                else Export.Png(bitmap, stream);
            });
        });
    }
}
