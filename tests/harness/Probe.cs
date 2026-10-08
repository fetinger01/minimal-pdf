using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Foundation;
using Windows.Storage.Streams;

namespace Harness;

/// <summary>Measures what Windows.Data.Pdf really produces for given render options.</summary>
internal static class Probe
{
    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

    public static async Task Run(string pdf, bool unaware)
    {
        if (unaware) Console.WriteLine("SetProcessDpiAwarenessContext(UNAWARE) -> " + SetProcessDpiAwarenessContext(new IntPtr(-1)));
        Console.WriteLine($"GetDpiForSystem = {GetDpiForSystem()}");
        byte[] bytes = File.ReadAllBytes(pdf);
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(bytes.AsBuffer());
        stream.Seek(0);
        PdfDocument doc = await PdfDocument.LoadFromStreamAsync(stream);
        using PdfPage page = doc.GetPage(0);
        Console.WriteLine($"page.Size = {page.Size.Width} x {page.Size.Height}; Dimensions.MediaBox = {page.Dimensions.MediaBox}; Rotation = {page.Rotation}; PreferredZoom = {page.PreferredZoom}");
        // Orange block in the test page: x 72..272 pt, y from top (h-192)..(h-72) pt  => in 1/96 inch: x 96..362.667, y 800..960 for Letter
        Console.WriteLine("expect orange block at x 96..362.667, y 800..960 in page DIPs (Letter)");

        await One(page, "default (no options)", null, 0, 0);
        await One(page, "dest 816x1056", null, 816, 1056);
        await One(page, "dest 96x0 (width only)", null, 96, 0);
        await One(page, "dest 0x96 (height only)", null, 0, 96);
        await One(page, "dest 685x886", null, 685, 886);
        await One(page, "dest 101x131", null, 101, 131);
        await One(page, "dest 103x133", null, 103, 133);
        await One(page, "dest 333x431", null, 333, 431);
        await One(page, "dest 1x1", null, 1, 1);
        await One(page, "dest 1028x1330", null, 1028, 1330);
        await One(page, "src top-left quarter, dest 408x528", new Rect(0, 0, 408, 528), 408, 528);
        await One(page, "src bottom-left quarter, dest 408x528", new Rect(0, 528, 408, 528), 408, 528);
        await One(page, "src bottom-left quarter, dest 816x1056 (2x)", new Rect(0, 528, 408, 528), 816, 1056);
        await One(page, "src fractional origin (50.5,700.25,400,300), dest 800x600 (2x)", new Rect(50.5, 700.25, 400, 300), 800, 600);
        await One(page, "src beyond right/bottom (0,528,900,600), dest 900x600", new Rect(0, 528, 900, 600), 900, 600);
        await One(page, "src beyond page 2x (0,528,900,600), dest 1800x1200", new Rect(0, 528, 900, 600), 1800, 1200);
        await One(page, "src negative origin (-50,700,400,300), dest 400x300", new Rect(-50, 700, 400, 300), 400, 300);
        await One(page, "src only, no dest (0,528,408,528)", new Rect(0, 528, 408, 528), 0, 0);
        await One(page, "src non-uniform (0,528,408,528) dest 408x264", new Rect(0, 528, 408, 528), 408, 264);
        await One(page, "src tiny fractional size (96,800,266.667,160) dest 400x240 (1.5x)", new Rect(96, 800, 266.667, 160), 400, 240);
        await One(page, "big tile at 8x: src (96,800,180,180) dest 1440x1440", new Rect(96, 800, 180, 180), 1440, 1440);
    }

    /// <summary>
    /// For every page of every file: is a render through SourceRect pixel-identical to the plain render,
    /// do four tiles stitch into the plain render, and does a source rectangle that runs past the page
    /// leave the page where it was?
    /// </summary>
    public static async Task Equiv(string[] pdfs)
    {
        foreach (string pdf in pdfs)
        {
            byte[] bytes = File.ReadAllBytes(pdf);
            using var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(bytes.AsBuffer());
            stream.Seek(0);
            PdfDocument doc = await PdfDocument.LoadFromStreamAsync(stream);
            for (uint i = 0; i < doc.PageCount && i < 4; i++)
            {
                using PdfPage page = doc.GetPage(i);
                double W = page.Size.Width, H = page.Size.Height;
                var d = page.Dimensions;
                uint dw = (uint)(Math.Round(W * 1.3 / 4) * 4), dh = (uint)(Math.Round(H * 1.3 / 4) * 4);
                Console.WriteLine($"{Path.GetFileName(pdf)} p{i + 1}: Size {W:0.###}x{H:0.###}, Rotation {page.Rotation}, Media {d.MediaBox}, Crop {d.CropBox}, dest {dw}x{dh}");
                var a = await Px(page, null, dw, dh);
                var b = await Px(page, new Rect(0, 0, W, H), dw, dh);
                Console.WriteLine($"    plain {a.w}x{a.h} px; SourceRect(0,0,W,H): {Diff(a, b, 0, 0)}");
                string tiles = "";
                for (int r = 0; r < 2; r++)
                    for (int c = 0; c < 2; c++)
                    {
                        var t = await Px(page, new Rect(c * W / 2, r * H / 2, W / 2, H / 2), dw / 2, dh / 2);
                        tiles += $" [{c},{r}] {Diff(a, t, c * a.w / 2, r * a.h / 2)};";
                    }
                Console.WriteLine("    2x2 tiles against the plain render:" + tiles);
                // run 4 destination units past the right and bottom edges at the same scale
                var o = await Px(page, new Rect(0, 0, W * (dw + 4) / dw, H * (dh + 4) / dh), dw + 4, dh + 4);
                Console.WriteLine($"    source rect past the page ({o.w}x{o.h} px): {Diff(a, o, 0, 0)}");
            }
        }
    }

    private static async Task<(int w, int h, byte[] px)> Px(PdfPage page, Rect? src, uint dw, uint dh)
    {
        var o = new PdfPageRenderOptions { BitmapEncoderId = Windows.Graphics.Imaging.BitmapEncoder.BmpEncoderId, DestinationWidth = dw, DestinationHeight = dh };
        if (src is Rect r) o.SourceRect = r;
        using var ras = new InMemoryRandomAccessStream();
        await page.RenderToStreamAsync(ras, o);
        ras.Seek(0);
        using Stream s = ras.AsStreamForRead();
        BitmapFrame f = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var conv = new FormatConvertedBitmap(f, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        var px = new byte[conv.PixelWidth * 4 * conv.PixelHeight];
        conv.CopyPixels(px, conv.PixelWidth * 4, 0);
        return (conv.PixelWidth, conv.PixelHeight, px);
    }

    /// <summary>Compares part against the region of whole that starts at (ox, oy), over their overlap.</summary>
    private static string Diff((int w, int h, byte[] px) whole, (int w, int h, byte[] px) part, int ox, int oy)
    {
        int w = Math.Min(part.w, whole.w - ox), h = Math.Min(part.h, whole.h - oy);
        long differing = 0; int worst = 0, ink = 0;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = ((y + oy) * whole.w + x + ox) * 4, j = (y * part.w + x) * 4;
                int dmax = Math.Max(Math.Abs(whole.px[i] - part.px[j]), Math.Max(Math.Abs(whole.px[i + 1] - part.px[j + 1]), Math.Abs(whole.px[i + 2] - part.px[j + 2])));
                if (dmax > 0) { differing++; if (dmax > worst) worst = dmax; }
                if (whole.px[i] < 250 || whole.px[i + 1] < 250 || whole.px[i + 2] < 250) ink++;
            }
        return differing == 0 ? $"identical ({w}x{h}, {ink} inked px)" : $"{differing} px differ, worst {worst}/255 ({w}x{h}, {ink} inked px)";
    }

    private static async Task One(PdfPage page, string label, Rect? src, uint dw, uint dh)
    {
        try
        {
            var o = new PdfPageRenderOptions { BitmapEncoderId = Windows.Graphics.Imaging.BitmapEncoder.BmpEncoderId };
            if (src is Rect r) o.SourceRect = r;
            if (dw > 0) o.DestinationWidth = dw;
            if (dh > 0) o.DestinationHeight = dh;
            using var ras = new InMemoryRandomAccessStream();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            await page.RenderToStreamAsync(ras, o);
            long ms = sw.ElapsedMilliseconds;
            ras.Seek(0);
            using Stream s = ras.AsStreamForRead();
            BitmapFrame f = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var conv = new FormatConvertedBitmap(f, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            int w = conv.PixelWidth, h = conv.PixelHeight, stride = w * 4;
            var px = new byte[stride * h];
            conv.CopyPixels(px, stride, 0);
            int ox0 = int.MaxValue, oy0 = int.MaxValue, ox1 = -1, oy1 = -1;      // orange block
            int nx0 = int.MaxValue, ny0 = int.MaxValue, nx1 = -1, ny1 = -1;      // anything not white
            int transparent = 0;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * stride + x * 4;
                    byte b = px[i], g = px[i + 1], rr = px[i + 2], a = px[i + 3];
                    if (a < 255) transparent++;
                    if (rr > 215 && g > 110 && g < 145 && b < 50) { if (x < ox0) ox0 = x; if (x > ox1) ox1 = x; if (y < oy0) oy0 = y; if (y > oy1) oy1 = y; }
                    if (rr < 250 || g < 250 || b < 250) { if (x < nx0) nx0 = x; if (x > nx1) nx1 = x; if (y < ny0) ny0 = y; if (y > ny1) ny1 = y; }
                }
            string orange = ox1 < 0 ? "none" : $"x {ox0}..{ox1 + 1}, y {oy0}..{oy1 + 1}";
            string ink = nx1 < 0 ? "none" : $"x {nx0}..{nx1 + 1}, y {ny0}..{ny1 + 1}";
            // corner pixel colours tell what lies beyond the page
            string Corner(int x, int y) { int i = y * stride + x * 4; return $"#{px[i + 3]:X2}{px[i + 2]:X2}{px[i + 1]:X2}{px[i]:X2}"; }
            Console.WriteLine($"{label}\n    -> {w}x{h} px, dpi {f.DpiX:0.##}x{f.DpiY:0.##}, format {f.Format}, {ms} ms; orange {orange}; ink {ink}; corners TL {Corner(0, 0)} TR {Corner(w - 1, 0)} BL {Corner(0, h - 1)} BR {Corner(w - 1, h - 1)}; non-opaque px {transparent}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"{label}\n    -> THREW 0x{ex.HResult:X8} {ex.GetType().Name}: {ex.Message}");
        }
    }
}
