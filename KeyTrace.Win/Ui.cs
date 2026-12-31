using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using KeyTrace.Core;
using Microsoft.Win32;
using PathShape = System.Windows.Shapes.Path;

namespace KeyTrace.Win;

internal static class Skin
{
    public static bool Dark { get; private set; }
    public static SolidColorBrush ColorBrush(string hex) => Solid((Color)ColorConverter.ConvertFromString(hex));
    public static SolidColorBrush Solid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
    public static SolidColorBrush Get(string name) => (SolidColorBrush)Application.Current.Resources[name];
    public static SolidColorBrush Ink => Get("Ink");
    public static SolidColorBrush Muted => Get("Muted");
    public static SolidColorBrush Accent => Get("Accent");
    public static SolidColorBrush Soft => Get("Soft");
    public static SolidColorBrush Edge => Get("Edge");
    public static SolidColorBrush Surface => Get("Surface");
    public static SolidColorBrush Tint => Get("Tint");
    public static SolidColorBrush Heat => Get("Heat");
    public static void Set(Preferences p)
    {
        Dark = p.Theme == 2 || p.Theme == 0 &&
            Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0;
        void Put(string key, string light, string dark) =>
            Application.Current.Resources[key] = ColorBrush(Dark ? dark : light);
        Put("Canvas", "#F6F8FC", "#12151C");
        Put("Surface", "#FFFFFF", "#1C202A");
        Put("Ink", "#172338", "#EDF1FB");
        Put("Muted", "#627189", "#A3AFC4");
        Put("Soft", "#EFF3F9", "#2A3140");
        Put("Tint", "#E6EFFF", "#213858");
        Put("Edge", "#DFE5EF", "#303847");
        Put("Accent", "#245FC6", "#8AB6FF");
        Put("Blue", "#2865CF", "#366DD5");
        Put("Teal", "#008883", "#51CFC0");
        Put("Purple", "#7652CD", "#BB9AFF");
        Put("Orange", "#C77511", "#F9B355");
        Put("Red", "#BC344D", "#FF90A1");
        var scales = new[] { "#2D63C1", "#087D74", "#7051BE", p.CustomColor };
        Put("Heat", scales[p.Palette], scales[p.Palette]);
        Put("Cap", "#F0F3F8", "#272F3E");
    }
    public static SolidColorBrush Mix(SolidColorBrush a, SolidColorBrush b, double amount)
    {
        byte C(byte x, byte y) => (byte)Math.Round(x + (y - x) * Math.Clamp(amount, 0, 1));
        return Solid(Color.FromRgb(C(a.Color.R, b.Color.R), C(a.Color.G, b.Color.G), C(a.Color.B, b.Color.B)));
    }
    public static SolidColorBrush Level(double fraction) => fraction <= 0 ? Get("Cap") :
        Mix(Dark ? ColorBrush("#394966") : ColorBrush("#CDDEF8"), Heat, fraction);
}

internal static class Ui
{
    public static string Num(long n) => n.ToString("N0", CultureInfo.InvariantCulture);
    public static string Short(long n) => n switch
    {
        >= 1_000_000_000 => $"{n / 1e9:0.#}B", >= 1_000_000 => $"{n / 1e6:0.#}M",
        >= 10_000 => $"{n / 1e3:0.#}k", _ => n.ToString()
    };
    public static string Ratio(long n, long total) => total == 0 ? "0%" : $"{100d * n / total:0.#}%";
    public static string Time(long seconds) => seconds < 60 ? $"{seconds} s" :
        seconds < 3600 ? $"{seconds / 60} m {seconds % 60} s" : $"{seconds / 3600} h {seconds / 60 % 60} m";

    public static TextBlock Txt(string text, double size = 14, Brush? color = null, bool bold = false) =>
        new()
        {
            Text = text, FontSize = size, Foreground = color ?? Skin.Ink,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
        };
    public static TextBlock Hint(string text, double size = 13)
    {
        var t = Txt(text, size, Skin.Muted);
        t.TextWrapping = TextWrapping.Wrap;
        t.LineHeight = size * 1.56;
        return t;
    }
    public static StackPanel Stack(params UIElement[] items)
    {
        var s = new StackPanel();
        foreach (var item in items) s.Children.Add(item);
        return s;
    }
    public static StackPanel Line(params UIElement[] items)
    {
        var s = Stack(items);
        s.Orientation = Orientation.Horizontal;
        s.VerticalAlignment = VerticalAlignment.Center;
        return s;
    }
    public static Border Gap(double height = 14) => new() { Height = height };
    public static Border Space(double width = 10) => new() { Width = width };
    public static Border Rule(double margin = 12) => new() { Background = Skin.Edge, Height = 1, Margin = new(0, margin, 0, margin) };
    public static Grid Between(UIElement left, UIElement right)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new());
        g.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        g.Children.Add(left);
        Grid.SetColumn(right, 1);
        g.Children.Add(right);
        return g;
    }
    public static Grid Pair(UIElement first, UIElement second, double left = 1, double right = 1, double gap = 16)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new() { Width = new(left, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new() { Width = new(gap) });
        g.ColumnDefinitions.Add(new() { Width = new(right, GridUnitType.Star) });
        g.Children.Add(first);
        Grid.SetColumn(second, 2);
        g.Children.Add(second);
        return g;
    }
    public static Border Card(UIElement child, double pad = 20) => new()
    {
        Child = child, Padding = new(pad), Background = Skin.Surface, BorderBrush = Skin.Edge,
        BorderThickness = new(1), CornerRadius = new(14)
    };
    public static Border Section(string title, UIElement content, UIElement? headerRight = null) =>
        Card(Stack(Between(Txt(title, 16, bold: true), headerRight ?? Space(0)), Gap(15), content));
    public static Border Chip(string text, Brush? ink = null, Brush? bg = null) => new()
    {
        Child = Txt(text, 12, ink ?? Skin.Accent, true), Padding = new(9, 4, 9, 4),
        Background = bg ?? Skin.Tint, CornerRadius = new(6), VerticalAlignment = VerticalAlignment.Center
    };
    public static Button Btn(string label, Action action, bool primary = false, string? icon = null)
    {
        var b = new Button { Content = label };
        AutomationProperties.SetName(b, label);
        if (primary) { b.Foreground = Brushes.White; b.Background = Skin.Get("Blue"); }
        if (icon != null) b.Content = Line(Icon(icon, 15, primary ? Brushes.White : Skin.Accent), Space(7),
            Txt(label, 13, primary ? Brushes.White : Skin.Ink, true));
        b.Click += (_, _) => action();
        return b;
    }
    public static Button IconButton(string name, string tip, Action action)
    {
        var button = Btn(tip, action);
        button.Content = Icon(name, 17);
        button.ToolTip = tip;
        button.Padding = new(9, 5, 9, 5);
        return button;
    }
    public static ComboBox Choice(IEnumerable<string> items, int selected, double width, Action<int> changed)
    {
        var c = new ComboBox { ItemsSource = items.ToList(), Width = width, SelectedIndex = selected, VerticalAlignment = VerticalAlignment.Center };
        c.SelectionChanged += (_, _) => { if (c.SelectedIndex >= 0) changed(c.SelectedIndex); };
        return c;
    }
    public static CheckBox Switch(bool check, string label, Action<bool> changed)
    {
        var c = new CheckBox { IsChecked = check, VerticalAlignment = VerticalAlignment.Center, Padding = new(0) };
        AutomationProperties.SetName(c, label);
        c.Click += (_, _) => changed(c.IsChecked == true);
        return c;
    }
    public static Border Segment(string[] labels, int index, Action<int> select)
    {
        var group = Line();
        for (int i = 0; i < labels.Length; i++)
        {
            int item = i;
            var b = Btn(labels[i], () => select(item));
            b.Background = item == index ? Skin.Surface : Brushes.Transparent;
            b.Foreground = item == index ? Skin.Accent : Skin.Muted;
            b.Padding = new(11, 2, 11, 2);
            b.MinHeight = 27;
            b.FontWeight = item == index ? FontWeights.SemiBold : FontWeights.Normal;
            group.Children.Add(b);
        }
        return new Border { Background = Skin.Soft, Child = group, CornerRadius = new(8), Padding = new(3) };
    }
    public static FrameworkElement Icon(string name, double size = 20, Brush? brush = null)
    {
        string path = name switch
        {
            "grid" => "M3,3 H10 V10 H3 Z M14,3 H21 V10 H14 Z M3,14 H10 V21 H3 Z M14,14 H21 V21 H14 Z",
            "keyboard" => "M3,5 H21 Q23,5 23,7 V17 Q23,19 21,19 H3 Q1,19 1,17 V7 Q1,5 3,5 Z M5,9h.2 M8.5,9h.2 M12,9h.2 M15.5,9h.2 M19,9h.2 M5,12h.2 M8.5,12h.2 M12,12h.2 M15.5,12h.2 M19,12h.2 M8,15.5H16",
            "mouse" => "M5,9 C5,0 19,0 19,9 V15 C19,24 5,24 5,15 Z M5,10 H19 M12,3 V10",
            "shortcut" => "M8,8 H16 V16 H8 Z M8,8 H5 A3,3 0 1 1 8,5 Z M16,8 V5 A3,3 0 1 1 19,8 Z M16,16 H19 A3,3 0 1 1 16,19 Z M8,16 V19 A3,3 0 1 1 5,16 Z",
            "trend" => "M3,3 V20 H22 M6,15 L11,10 15,13 21,6 M16,6 H21 V11",
            "devices" => "M4,3 H20 Q22,3 22,5 V15 Q22,17 20,17 H4 Q2,17 2,15 V5 Q2,3 4,3 Z M12,17 V21 M7,21H17",
            "year" => "M5,5 H19 Q21,5 21,7 V19 Q21,21 19,21 H5 Q3,21 3,19 V7 Q3,5 5,5 Z M3,10 H21 M7,3V7 M17,3V7 M8,14h.2 M12,14h.2 M16,14h.2 M8,17h.2 M12,17h.2",
            "settings" => "M3,6 H7 M11,6 H21 M3,12 H13 M17,12 H21 M3,18 H7 M11,18 H21 M7,6 A2,2 0 1 1 11,6 A2,2 0 1 1 7,6 M13,12 A2,2 0 1 1 17,12 A2,2 0 1 1 13,12 M7,18 A2,2 0 1 1 11,18 A2,2 0 1 1 7,18",
            "pulse" => "M1,12 H6 L10,3 14,21 18,12 H23",
            "time" => "M2,12 A10,10 0 1 1 22,12 A10,10 0 1 1 2,12 M12,6 V12 L16,14",
            "export" => "M12,2 V15 M7,10 L12,15 17,10 M3,14 V19 Q3,21 5,21 H19 Q21,21 21,19 V14",
            "play" => "M6,3 L20,12 6,21 Z",
            "pause" => "M8,5 V19 M16,5 V19",
            "shield" => "M12,2 L21,6 V11 Q21,18 12,22 Q3,18 3,11 V6 Z M8,12 L11,15 16,9",
            "close" => "M6,6L18,18 M6,18L18,6",
            "left" => "M15,5L8,12 15,19",
            "right" => "M9,5L16,12 9,19",
            _ => "M5,12H19 M12,5V19"
        };
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(new PathShape
        {
            Data = Geometry.Parse(path), Stroke = brush ?? Skin.Ink, StrokeThickness = name == "pause" ? 3 : 1.85,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
        });
        return new Viewbox { Child = canvas, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
    }
}
