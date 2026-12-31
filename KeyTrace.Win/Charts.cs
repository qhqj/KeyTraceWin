using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using KeyTrace.Core;
using static KeyTrace.Win.Ui;

namespace KeyTrace.Win;

internal abstract class Graphic : FrameworkElement
{
    protected static readonly Typeface Normal = new(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    protected static readonly Typeface Bold = new(new FontFamily("Segoe UI, Microsoft YaHei UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    protected void Label(DrawingContext dc, string text, double x, double y, double size,
        Brush? brush = null, bool bold = false, double max = 200, double align = .5)
    {
        if (string.IsNullOrEmpty(text) || max < 1) return;
        FormattedText Format(double font) => new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            bold ? Bold : Normal, font, brush ?? Skin.Muted, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var t = Format(size);
        double scale = Math.Min(1, max / Math.Max(.1, t.Width));
        if (scale < 1) dc.PushTransform(new ScaleTransform(scale, scale, x, y));
        dc.DrawText(t, new(x - t.Width * align, y - t.Height / 2));
        if (scale < 1) dc.Pop();
    }
    protected void Tip(string? value)
    {
        if ((string?)ToolTip != value) ToolTip = value;
    }
}

internal sealed class KeyboardMap : Graphic
{
    private readonly Preferences options;
    private readonly Board board;
    private readonly bool mini;
    private readonly Action<Cap>? select;
    private Metrics data;
    private readonly List<(Rect Bounds, Cap Key)> positions = [];
    private Cap? over;
    public KeyboardMap(Preferences p, Board b, Metrics m, Action<Cap>? select = null, bool mini = false)
    {
        options = p;
        board = b;
        data = m;
        this.mini = mini;
        this.select = select;
        IsHitTestVisible = select != null;
        System.Windows.Controls.ToolTipService.SetInitialShowDelay(this, 220);
        System.Windows.Controls.ToolTipService.SetShowDuration(this, 30000);
    }
    public void Update(Metrics next) { data = next; InvalidateVisual(); }
    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsInfinity(availableSize.Width) ? 920 : availableSize.Width;
        return new Size(0, Math.Min(mini ? 120 : 440, width * board.Height / board.Width));
    }
    protected override void OnRender(DrawingContext dc)
    {
        positions.Clear();
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        double unit = Math.Min(ActualWidth / board.Width, ActualHeight / board.Height);
        double x0 = (ActualWidth - unit * board.Width) / 2, y0 = (ActualHeight - unit * board.Height) / 2;
        double gap = mini ? 1.4 : Math.Clamp(unit * .106, 2, 7);
        double radius = mini ? 2 : Math.Clamp(unit * .145, 3, 9);
        long total = data.Presses;
        var scale = new HeatScale(board.Keys.Select(k => k.StrokeIn(data).Count), options.Logarithmic);
        var edge = new Pen(Skin.Edge, 1);
        var focus = new Pen(Skin.Accent, 2);
        foreach (var key in board.Keys)
        {
            var rect = new Rect(x0 + key.X * unit + gap / 2, y0 + key.Y * unit + gap / 2,
                Math.Max(1, key.W * unit - gap), Math.Max(1, key.H * unit - gap));
            positions.Add((rect, key));
            long n = key.StrokeIn(data).Count;
            double level = scale.Level(n);
            var fill = Skin.Level(level);
            bool dark = (fill.Color.R * .299 + fill.Color.G * .587 + fill.Color.B * .114) < 150;
            var foreground = dark ? Brushes.White : Skin.ColorBrush("#162840");
            var secondary = dark ? Skin.ColorBrush("#E1EDFF") : Skin.ColorBrush("#485F7C");
            dc.DrawRoundedRectangle(fill, key == over ? focus : (n == 0 && !mini ? edge : null), rect, radius, radius);
            if (mini || unit < 19) continue;
            string number = options.Values switch
            {
                0 => "", _ when key.Firmware == true => "–",
                2 => Ratio(n, total), _ => Short(n)
            };
            string legend = key.Legend(options.Legends);
            double cx = rect.X + rect.Width / 2, cy = rect.Y + rect.Height / 2;
            var font = Math.Clamp(unit * .295, 10, 16);
            var small = Math.Clamp(unit * .243, 9, 13);
            bool two = number.Length > 0 && legend.Length > 0 && rect.Height >= 25;
            if (legend.Length > 0)
                Label(dc, legend, cx, cy - (two ? small * .59 : 0), font, foreground, true, rect.Width - 3);
            if (two || legend.Length == 0)
                Label(dc, number, cx, cy + (two ? font * .59 : 0), two ? small : font,
                    two ? secondary : foreground, !two, rect.Width - 4);
        }
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        var point = e.GetPosition(this);
        var key = positions.FirstOrDefault(i => i.Bounds.Contains(point)).Key;
        if (over == key) return;
        over = key;
        Cursor = key == null ? Cursors.Arrow : Cursors.Hand;
        InvalidateVisual();
        if (key == null) { Tip(null); return; }
        var s = key.StrokeIn(data);
        string average = s.Releases == 0 ? "—" : $"{s.HeldMS / s.Releases} ms";
        Tip($"{board.Label(key.Code)}    ·    {Num(s.Count)}    ({Ratio(s.Count, data.Presses)})\n" +
            options.T("平均按住", "Average hold") + "  " + average + "     " + options.T("重复", "Repeats") + "  " + Num(s.Repeats));
    }
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        over = null;
        InvalidateVisual();
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        var point = e.GetPosition(this);
        if (positions.FirstOrDefault(i => i.Bounds.Contains(point)).Key is { } key) select?.Invoke(key);
    }
}

internal sealed class Bars : Graphic
{
    private long[] values;
    private readonly string[]? labels;
    private readonly bool mini;
    private readonly SolidColorBrush accent;
    private int hover = -1;
    private double start, step;
    public Bars(long[] values, double height = 160, string[]? labels = null, SolidColorBrush? accent = null, bool mini = false)
    {
        this.values = values;
        this.labels = labels;
        this.mini = mini;
        this.accent = accent ?? Skin.Heat;
        Height = height;
        System.Windows.Controls.ToolTipService.SetInitialShowDelay(this, 90);
    }
    public void Update(long[] data) { values = data; InvalidateVisual(); }
    protected override void OnRender(DrawingContext dc)
    {
        if (values.Length == 0 || ActualWidth < 50) return;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        long max = Math.Max(1, values.Max());
        double unit = Math.Pow(10, Math.Floor(Math.Log10(max)));
        double tick = Math.Max(1, Math.Ceiling(max / (unit * 4)) * unit);
        if (max < 2 * unit) tick = Math.Max(1, Math.Ceiling(max / (unit * .4)) * unit / 10);
        double top = Math.Ceiling(tick) * 4;
        start = mini ? 0 : 43;
        double w = ActualWidth - start - (mini ? 0 : 9);
        double h = ActualHeight - (mini ? 6 : 38);
        double y = mini ? 3 : 12;
        step = w / values.Length;
        var rule = new Pen(Skin.Edge, 1) { DashStyle = new DashStyle([3, 4], 0) };
        if (!mini)
        {
            for (int i = 0; i <= 4; i++)
            {
                double lineY = y + h * i / 4;
                dc.DrawLine(rule, new(start, lineY), new(start + w, lineY));
                Label(dc, Short((long)(top * (4 - i) / 4)), start - 9, lineY, 11.5, align: 1, max: 36);
            }
            if (labels == null)
            {
                for (int hour = 0; hour <= 24; hour += w < 410 ? 6 : 4)
                    Label(dc, $"{hour:00}:00", start + w * hour / 24, y + h + 17, 11.5, align: hour == 24 ? 1 : .5);
            }
            else
            {
                int span = Math.Max(1, (int)Math.Ceiling(46 / step));
                for (int i = 0; i < labels.Length; i += span)
                    Label(dc, labels[i], start + step * (i + .5), y + h + 17, 11.5, align: i == labels.Length - 1 && step < 35 ? .85 : .5);
            }
        }
        long nonzero = values.Count(v => v > 0);
        for (int i = 0; i < values.Length; i++)
        {
            double height = Math.Max(values[i] > 0 ? 2.5 : 1.5, (mini ? (double)values[i] / max : values[i] / top) * h);
            double width = Math.Max(1, Math.Min(step * .68, 48));
            double cx = start + (i + .5) * step;
            var fill = values[i] == 0 ? Skin.Edge : values[i] == max || i == hover ? accent :
                Skin.Mix(Skin.Surface, accent, .42 + .32 * values[i] / max);
            dc.DrawRoundedRectangle(fill, null, new(cx - width / 2, y + h - height, width, height), 3, 3);
            if (nonzero == 1 && values[i] > 0 && !mini)
                Label(dc, (labels == null ? $"{i:00}:00  ·  " : "") + Num(values[i]), Math.Clamp(cx, start + 26, Math.Max(start + 26, ActualWidth - 44)),
                    y + h - height - 10, 12, Skin.Accent, true);
        }
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (step <= 0 || mini) return;
        int i = (int)Math.Floor((e.GetPosition(this).X - start) / step);
        if (i == hover) return;
        hover = i;
        Tip(i < 0 || i >= values.Length ? null : (labels == null ? $"{i:00}:00 – {i + 1:00}:00" : labels[i]) + "    " + Num(values[i]));
        InvalidateVisual();
    }
    protected override void OnMouseLeave(MouseEventArgs e) { hover = -1; InvalidateVisual(); }
}

internal sealed class YearGrid : Graphic
{
    private readonly int year;
    private readonly IReadOnlyDictionary<DateOnly, Metrics> daily;
    private readonly Preferences p;
    private readonly Action<DateOnly> click;
    private readonly List<(Rect Box, DateOnly Day)> cells = [];
    public YearGrid(int year, IReadOnlyDictionary<DateOnly, Metrics> daily, Preferences p, Action<DateOnly> click)
    {
        this.year = year;
        this.daily = daily;
        this.p = p;
        this.click = click;
        Height = 157;
        System.Windows.Controls.ToolTipService.SetInitialShowDelay(this, 100);
    }
    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth < 100) return;
        cells.Clear();
        var first = new DateOnly(year, 1, 1);
        int offset = ((int)first.DayOfWeek + 6) % 7;
        double unit = Math.Min(18, (ActualWidth - 44) / 54);
        double left = (ActualWidth - unit * 54 + 40) / 2;
        var scale = new HeatScale(daily.Values.Select(m => m.Presses + m.Clicks), p.Logarithmic);
        for (int day = 0; day < (DateTime.IsLeapYear(year) ? 366 : 365); day++)
        {
            var date = first.AddDays(day);
            var m = daily.GetValueOrDefault(date);
            int col = (offset + day) / 7, row = (offset + day) % 7;
            double x = left + col * unit;
            if (date.Day == 1)
                Label(dc, p.English ? date.ToString("MMM", CultureInfo.InvariantCulture) : $"{date.Month} 月", x, 11, 12, align: 0);
            var box = new Rect(x, 26 + row * unit, unit - 2.5, unit - 2.5);
            var fill = Skin.Level(scale.Level(m == null ? 0 : m.Presses + m.Clicks));
            dc.DrawRoundedRectangle(fill, date == Workspace.Today ? new Pen(Skin.Accent, 1.5) : null, box, 2.6, 2.6);
            cells.Add((box, date));
        }
        string[] days = p.English ? ["Mon", "Wed", "Fri", "Sun"] : ["周一", "周三", "周五", "周日"];
        for (int i = 0; i < 4; i++) Label(dc, days[i], left - 10, 25 + (2 * i + .5) * unit, 11, align: 1);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        var point = e.GetPosition(this);
        var date = cells.FirstOrDefault(c => c.Box.Contains(point)).Day;
        Cursor = date == default ? Cursors.Arrow : Cursors.Hand;
        var m = daily.GetValueOrDefault(date);
        Tip(date == default ? null : $"{date:yyyy-MM-dd}\n{p.T("按键", "Keys")}  {Num(m?.Presses ?? 0)}     {p.T("点击", "Clicks")}  {Num(m?.Clicks ?? 0)}");
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        var point = e.GetPosition(this);
        var date = cells.FirstOrDefault(c => c.Box.Contains(point)).Day;
        if (date != default) click(date);
    }
}
