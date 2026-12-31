using System.Drawing;
using System.Runtime.InteropServices;

namespace KeyTrace.Win;

// One previous physical cursor position. No position goes to Counter, exports or storage.
internal sealed class CursorTravel
{
    private const int IdleMs = 2000;
    private Point? previous;
    private nint lastSource;
    private long lastTick;

    [DllImport("user32.dll")] private static extern bool GetPhysicalCursorPos(out Point point);

    internal void Reset()
    {
        previous = null;
        lastTick = 0;
        lastSource = 0;
    }
    internal void Expire(long now)
    {
        if (now < lastTick || now - lastTick > IdleMs) Reset();
    }
    internal double? Sample(nint source, long now) =>
        Step(source, now, GetPhysicalCursorPos(out var point) ? point : null);

    internal double? Step(nint source, long now, Point? point)
    {
        if (point is not Point next) { Reset(); return null; }
        Expire(now);
        double distance = 0;
        if (previous is Point last && source == lastSource)
        {
            double x = (double)next.X - last.X, y = (double)next.Y - last.Y;
            distance = Math.Sqrt(x * x + y * y);
        }
        previous = next;
        lastSource = source;
        lastTick = now;
        return distance;
    }
}
