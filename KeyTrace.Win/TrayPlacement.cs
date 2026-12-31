using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using PixelPoint = System.Drawing.Point;
using PixelSize = System.Drawing.Size;

namespace KeyTrace.Win;

// All virtual-desktop coordinates are signed physical pixels. Only the content is measured in DIPs.
internal static class TrayPlacement
{
    internal enum Edge { Bottom, Top, Left, Right }

    internal static Edge Direction(Rectangle screen, Rectangle work, PixelPoint click, int gap)
    {
        if (click.Y >= work.Bottom) return Edge.Bottom;
        if (click.Y < work.Top) return Edge.Top;
        if (click.X >= work.Right) return Edge.Right;
        if (click.X < work.Left) return Edge.Left;

        // The hidden-icons flyout lives inside the work area. Prefer the reserved taskbar edge.
        var reserved = new (Edge Edge, int Inset, int Distance)[]
        {
            (Edge.Bottom, screen.Bottom - work.Bottom, work.Bottom - click.Y),
            (Edge.Top, work.Top - screen.Top, click.Y - work.Top),
            (Edge.Left, work.Left - screen.Left, click.X - work.Left),
            (Edge.Right, screen.Right - work.Right, work.Right - click.X)
        };
        var candidates = reserved.Where(e => e.Inset > 0).OrderBy(e => e.Distance).ToList();
        if (candidates.Count != 0) return candidates[0].Edge;
        // Auto-hide may reserve no space. Prefer a horizontal bar around either corner.
        if (screen.Bottom - click.Y <= 6 * gap) return Edge.Bottom;
        if (click.Y - screen.Top <= 6 * gap) return Edge.Top;
        return reserved.MinBy(e => e.Distance).Edge;
    }

    internal static Rectangle Place(Rectangle screen, Rectangle work, PixelPoint click, PixelSize requested, double scale)
    {
        int gap = Math.Min((int)Math.Ceiling(10 * scale), Math.Min(work.Width, work.Height) / 4);
        int icon = (int)Math.Ceiling(20 * scale);
        var area = Rectangle.Inflate(work, -gap, -gap);
        int width = Math.Clamp(requested.Width, 1, area.Width);
        int height = Math.Clamp(requested.Height, 1, area.Height);
        int X(int x) => Math.Clamp(x, area.Left, area.Right - width);
        int Y(int y) => Math.Clamp(y, area.Top, area.Bottom - height);
        int x = X(click.X - width / 2), y = Y(click.Y - height / 2);
        int left = click.X - icon - gap - width, right = click.X + icon + gap;
        int above = click.Y - icon - gap - height, below = click.Y + icon + gap;
        var edge = Direction(screen, work, click, gap);
        switch (edge)
        {
            case Edge.Bottom: y = click.Y >= work.Bottom ? area.Bottom - height : Y(above); break;
            case Edge.Top: y = click.Y < work.Top ? area.Top : Y(below); break;
            case Edge.Left: x = click.X < work.Left ? area.Left : X(right); break;
            case Edge.Right: x = click.X >= work.Right ? area.Right - width : X(left); break;
        }
        // A flyout can sit halfway up a small display. Use the free side if the panel covers the icon.
        if (new Rectangle(x, y, width, height).IntersectsWith(new(click.X - icon, click.Y - icon, 2 * icon, 2 * icon)))
        {
            if (left >= area.Left) x = left;
            else if (right + width <= area.Right) x = right;
            else if (above >= area.Top) y = above;
            else if (below + height <= area.Bottom) y = below;
        }
        return new(x, y, width, height);
    }

    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out NativeRect rect);
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }
    private const uint PositionOnly = 0x0001 | 0x0004 | 0x0010; // NOSIZE, NOZORDER, NOACTIVATE

    internal static Rectangle Bounds(nint window) => GetWindowRect(window, out var r)
        ? Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom) : Rectangle.Empty;

    internal static void Open(Window window, ScrollViewer view, PixelPoint click)
    {
        var screen = System.Windows.Forms.Screen.FromPoint(click);
        var work = screen.WorkingArea;
        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        // Move the still-hidden HWND to the target monitor before reading its DPI.
        SetWindowPos(hwnd, 0, work.Left, work.Top, 0, 0, PositionOnly);
        double scale = Math.Max(1, GetDpiForWindow(hwnd) / 96d);
        var available = Place(screen.Bounds, work, click, new(int.MaxValue, int.MaxValue), scale);
        double width = Math.Min(354, Math.Floor(available.Width / scale));
        view.Measure(new(width, double.PositiveInfinity));
        window.Width = width;
        window.Height = Math.Min(Math.Ceiling(view.DesiredSize.Height), Math.Floor(available.Height / scale));
        void Align()
        {
            var current = Bounds(hwnd);
            if (current.IsEmpty) return;
            var desired = Place(screen.Bounds, work, click, current.Size, scale);
            if (current.Location != desired.Location)
                SetWindowPos(hwnd, 0, desired.X, desired.Y, 0, 0, PositionOnly);
        }
        Align();
        window.Loaded += (_, _) => Align();
        window.Show();
        Align();
    }
}
