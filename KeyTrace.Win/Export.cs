using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace KeyTrace.Win;

internal static class Export
{
    public static RenderTargetBitmap Render(FrameworkElement element, int scale)
    {
        element.Measure(new(element.Width, double.PositiveInfinity));
        element.Arrange(new Rect(element.DesiredSize));
        element.UpdateLayout();
        var target = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * scale),
            (int)Math.Ceiling(element.ActualHeight * scale), scale * 96, scale * 96, PixelFormats.Pbgra32);
        target.Render(element);
        target.Freeze();
        return target;
    }
    public static void Png(BitmapSource source, Stream output)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        encoder.Save(output);
    }
    // Single-page PDF with the same rendered report as the PNG, independent of installed fonts.
    public static void Pdf(BitmapSource source, Stream file)
    {
        using var jpeg = new MemoryStream();
        var encoder = new JpegBitmapEncoder { QualityLevel = 95 };
        encoder.Frames.Add(BitmapFrame.Create(source));
        encoder.Save(jpeg);
        void Text(string s) => file.Write(Encoding.ASCII.GetBytes(s));
        var starts = new List<long>();
        void Obj(string contents)
        {
            starts.Add(file.Position);
            Text($"{starts.Count} 0 obj\n{contents}\n");
        }
        int w = 720, h = (int)Math.Round(720d * source.PixelHeight / source.PixelWidth);
        Text("%PDF-1.4\n");
        Obj("<< /Type /Catalog /Pages 2 0 R >>\nendobj");
        Obj("<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj");
        Obj($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {w} {h}] /Resources << /XObject << /Im 4 0 R >> >> /Contents 5 0 R >>\nendobj");
        Obj($"<< /Type /XObject /Subtype /Image /Width {source.PixelWidth} /Height {source.PixelHeight} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpeg.Length} >>\nstream");
        jpeg.WriteTo(file);
        Text("\nendstream\nendobj\n");
        var drawing = $"q {w} 0 0 {h} 0 0 cm /Im Do Q";
        Obj($"<< /Length {drawing.Length} >>\nstream\n{drawing}\nendstream\nendobj");
        long xref = file.Position;
        Text("xref\n0 6\n0000000000 65535 f \n");
        foreach (var at in starts) Text(at.ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        Text($"trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
    }
}
