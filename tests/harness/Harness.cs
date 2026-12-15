using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MinimalPdf;

namespace Harness;

internal static class H
{
    public const BindingFlags BF = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    public static object? F(object o, string n) => (o.GetType().GetField(n, BF) ?? throw new MissingFieldException(o.GetType().Name, n)).GetValue(o);
    public static T F<T>(object o, string n) => (T)F(o, n)!;
    public static bool Has(object o, string n) => o.GetType().GetField(n, BF) != null;
    public static void Set(object o, string n, object? value) => (o.GetType().GetField(n, BF) ?? throw new MissingFieldException(o.GetType().Name, n)).SetValue(o, value);
    public static T Const<T>(Type t, string n) => (T)(t.GetField(n, BF | BindingFlags.Static) ?? throw new MissingFieldException(t.Name, n)).GetRawConstantValue()!;
    public static object? M(object o, string n, params object?[] a) =>
        (o.GetType().GetMethods(BF).FirstOrDefault(x => x.Name == n && x.GetParameters().Length == a.Length) ?? throw new MissingMethodException(o.GetType().Name, n)).Invoke(o, a);
}

internal sealed class View
{
    public readonly ViewerWindow W;
    public View(ViewerWindow w) { W = w; }
    public ScrollViewer Scroll => H.F<ScrollViewer>(W, "_scroll");
    public StackPanel Stack => H.F<StackPanel>(W, "_stack");
    public IList Pages => (IList)H.F(W, "_pages")!;
    public double[] Tops => H.F<double[]>(W, "_tops");
    public double Zoom => H.F<double>(W, "_zoom");
    public double Dpi => H.F<double>(W, "_dpi");
    public double TargetScale => H.F<double>(W, "_targetScale");
    public bool FitWidth => H.F<bool>(W, "_fitWidth");
    public bool Pumping => H.F<bool>(W, "_pumping");
    public int Stripes => H.F<int>(W, "_stripes");
    /// <summary>Has the window draw by other stripes than Windows asks for, as on another PC, and waits for nothing.</summary>
    public void SetStripes(int stripes) { H.Set(W, "_stripes", stripes); H.M(W, "Pump"); }
    public DispatcherTimer ZoomSettle => H.F<DispatcherTimer>(W, "_zoomSettle");
    public TextBlock Hint => H.F<TextBlock>(W, "_hint");
    public TextBlock Hud => H.F<TextBlock>(W, "_hud");
    public Border HudBox => H.F<Border>(W, "_hudBox");
    public UIElement Thumb => H.F<UIElement>(W, "_thumb");
    public Border Host(int i) => H.F<Border>(Pages[i]!, "Host");
    public bool Tiling => Pages.Count > 0 && H.Has(Pages[0]!, "Layer");
    public double PageW(int i) => H.F<double>(Pages[i]!, "W");
    public double PageH(int i) => H.F<double>(Pages[i]!, "H");
    public object? Sheet(int i) => H.F(Pages[i]!, "Sheet");
    public IList Tiles(int i) => (IList)H.F(Pages[i]!, "Tiles")!;
    /// <summary>Every bitmap the page holds: the old single image, or the sheet and the tiles.</summary>
    public List<(Image img, long bytes, bool sheet)> Pieces(int i)
    {
        var r = new List<(Image, long, bool)>();
        if (!Tiling) { r.Add((H.F<Image>(Pages[i]!, "Img"), H.F<long>(Pages[i]!, "Bytes"), true)); return r; }
        if (Sheet(i) is object s) r.Add((H.F<Image>(s, "Img"), H.F<long>(s, "Bytes"), true));
        foreach (object t in Tiles(i)) r.Add((H.F<Image>(t, "Img"), H.F<long>(t, "Bytes"), false));
        return r;
    }
    public bool HScroll => (bool)W.GetType().GetProperty("HorizontallyScrollable", H.BF)!.GetValue(W)!;
    public void SetZoom(double z, Point? a) => H.M(W, "SetZoom", z, a, false);
    public void Fit() => H.M(W, "ApplyFitWidth");
    public int CurrentPage => (int)H.M(W, "CurrentPage")!;
    public string HintText => Hint.Visibility == Visibility.Visible ? Hint.Text.Replace("\n", " | ") : "(hidden)";
    public long BitmapBytes { get { long s = 0; for (int i = 0; i < Pages.Count; i++) foreach (var p in Pieces(i)) s += p.bytes; return s; } }
    public int BitmapCount { get { int s = 0; for (int i = 0; i < Pages.Count; i++) foreach (var p in Pieces(i)) if (p.img.Source != null) s++; return s; } }
}

internal static class Program
{
    private static int _swallowed;
    private static readonly List<string> Exceptions = new();
    private static StreamWriter? _out;
    private static int _pass, _fail;

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length >= 2 && args[0] == "gen") { Gen.All(args[1]); return 0; }
        if (args.Length >= 2 && args[0] == "equiv") { Probe.Equiv(args.Skip(1).ToArray()).GetAwaiter().GetResult(); return 0; }
        if (args.Length >= 2 && args[0] == "probe") { Probe.Run(args[1], args.Length > 2 && args[2] == "unaware").GetAwaiter().GetResult(); return 0; }
        if (args.Length < 3 || args[0] != "run") { Console.WriteLine("usage: gen <dir> | run <pdf dir> <report> [scenario,...]"); return 2; }
        string dir = args[1];
        _out = new StreamWriter(args[2], false) { AutoFlush = true };
        string[] which = args.Length > 3 ? args[3].Split(',') : new[] { "all" };

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) => { _swallowed++; Exceptions.Add(e.Exception.ToString()); e.Handled = true; };
        TaskScheduler.UnobservedTaskException += (_, e) => { _swallowed++; Exceptions.Add("UNOBSERVED " + e.Exception); e.SetObserved(); };
        app.Startup += async (_, _) =>
        {
            try { await RunAll(dir, which); }
            catch (Exception ex) { Log("HARNESS ERROR " + ex); }
            finally
            {
                Log("");
                Log($"== {_pass} passed, {_fail} failed, {_swallowed} exceptions swallowed by the app's handler");
                foreach (string s in Exceptions.Distinct().Take(12)) Log("EXCEPTION: " + s.Split('\n').Take(6).Aggregate((a, b) => a + "\n    " + b.Trim()));
                app.Shutdown();
            }
        };
        app.Run();
        _out.Dispose();
        return _fail == 0 ? 0 : 1;
    }

    private static readonly (string Name, Func<string, Task> Run)[] Scenarios =
    {
        ("basic", S_Basic), ("fit", S_FitSweep), ("zoom", S_ZoomTable), ("anchor", S_Anchor), ("keys", S_Keys),
        ("hud", S_Hud), ("errors", S_Errors), ("rapid", S_Rapid), ("close", S_CloseDuringRender),
        ("big", S_BigPages), ("mixed", S_Mixed), ("long", S_Long), ("memory", S_Memory), ("tops", S_Tops), ("screen", S_Screen), ("mem2", S_Mem2), ("edge", S_Edge), ("limit", S_Limit), ("scan", S_Scan), ("stripes", S_Stripes), ("guide", S_Guide),
    };

    private static async Task RunAll(string dir, string[] which)
    {
        foreach (string w in which)
            if (w != "all" && !Scenarios.Any(s => s.Name == w)) { _fail++; Log("FAIL  no scenario is called " + w); }
        foreach (var (name, run) in Scenarios)
        {
            if (!which.Contains("all") && !which.Contains(name)) continue;
            Log("");
            Log("---- " + name + " ----");
            int before = _swallowed;
            try { await run(dir); }
            catch (Exception ex) { _fail++; Log("FAIL  scenario threw: " + (ex is TargetInvocationException t && t.InnerException != null ? t.InnerException : ex)); }
            if (_swallowed != before) { _fail++; Log($"FAIL  {name}: {_swallowed - before} exception(s) reached the dispatcher's catch-all"); }
            foreach (Window w in Application.Current.Windows.Cast<Window>().ToList()) w.Close();
            await Task.Delay(150);
        }
    }

    // ---- helpers ------------------------------------------------------------------------

    private static void Log(string s) { Console.WriteLine(s); _out?.WriteLine(s); }
    private static void Check(string name, bool ok, string detail = "")
    {
        if (ok) _pass++; else _fail++;
        Log((ok ? "PASS  " : "FAIL  ") + name + (detail.Length > 0 ? "  [" + detail + "]" : ""));
    }
    private static string R(double v) => v.ToString("0.###");
    private static Task Idle() => Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle).Task;
    private static double PrivateMB() { using var p = Process.GetCurrentProcess(); p.Refresh(); return p.PrivateMemorySize64 / 1048576.0; }

    // Where the windows open, in WPF units of the primary display. HARNESS_AT=left,top puts them elsewhere,
    // on a second display for instance; run.ps1 sets it from -At.
    private static readonly double[] At = (Environment.GetEnvironmentVariable("HARNESS_AT") ?? "30,10").Split(',').Select(s => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();

    private static async Task<View> Open(string? file, double width = 900, double height = 900)
    {
        var w = new ViewerWindow(null) { WindowStartupLocation = WindowStartupLocation.Manual, Left = At[0], Top = At[1], Width = width, Height = height };
        w.Show();
        await Idle();
        var v = new View(w);
        if (file != null) await Load(v, file);
        return v;
    }

    private static async Task Load(View v, string file)
    {
        await (Task)H.M(v.W, "LoadFileAsync", file)!;
        await Settle(v);
    }

    private static async Task Settle(View v, int timeoutMs = 30000)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            await Idle();
            if (!v.Pumping && !v.ZoomSettle.IsEnabled)
            {
                await Task.Delay(40);
                await Idle();
                if (!v.Pumping && !v.ZoomSettle.IsEnabled) return;
            }
            await Task.Delay(10);
        }
        Log("  (settle timed out after " + timeoutMs + " ms)");
    }

    private static void Press(View v, Key k)
    {
        var e = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(v.W)!, 0, k) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        v.W.RaiseEvent(e);
    }

    /// <summary>Pages holding a bitmap whose pixel size is not the device-pixel size of its slot.</summary>
    private static string Inexact(View v, out int rendered, out int visibleMissing)
    {
        rendered = 0; visibleMissing = 0;
        var bad = new List<string>();
        double dpi = v.Dpi;
        double vTop = 0, vBottom = v.Scroll.ViewportHeight;
        for (int i = 0; i < v.Pages.Count; i++)
        {
            Border host = v.Host(i);
            Point o = host.TranslatePoint(new Point(0, 0), v.Scroll);
            bool visible = o.Y + host.ActualHeight > vTop && o.Y < vBottom;
            int sw = (int)Math.Round(host.Width * dpi), sh = (int)Math.Round(host.Height * dpi);
            if (!v.Tiling)
            {
                if (v.Pieces(i)[0].img.Source is BitmapSource b)
                {
                    rendered++;
                    if (visible && (b.PixelWidth != sw || b.PixelHeight != sh))
                        bad.Add($"p{i + 1}: slot {sw}x{sh} px, bitmap {b.PixelWidth}x{b.PixelHeight} px ({R((double)b.PixelWidth / sw * 100)} %)");
                }
                else if (visible) visibleMissing++;
                continue;
            }
            // Sheets and tiles. A piece is exact when its bitmap has one pixel for each device pixel of
            // the rectangle it is laid over, and that rectangle sits on the pixel grid. Every sample point
            // of the visible part of the page must lie under an exact piece.
            var exact = new List<Rect>();   // in device pixels relative to the page
            bool any = false;
            foreach (var (img, _, sheet) in v.Pieces(i))
            {
                if (img.Source is not BitmapSource b) continue;
                rendered++;
                any = true;
                double l = Canvas.GetLeft(img) * dpi, t = Canvas.GetTop(img) * dpi, w = img.ActualWidth * dpi, h = img.ActualHeight * dpi;
                bool onGrid = Math.Abs(l - Math.Round(l)) < 0.01 && Math.Abs(t - Math.Round(t)) < 0.01;
                if (onGrid && Math.Abs(w - b.PixelWidth) < 0.01 && Math.Abs(h - b.PixelHeight) < 0.01) exact.Add(new Rect(l, t, w, h));
            }
            if (!visible) continue;
            if (!any) { visibleMissing++; continue; }
            double vx0 = Math.Max(0, -o.X * dpi), vx1 = Math.Min(sw, (v.Scroll.ViewportWidth - o.X) * dpi);
            double vy0 = Math.Max(0, -o.Y * dpi), vy1 = Math.Min(sh, (v.Scroll.ViewportHeight - o.Y) * dpi);
            int points = 0, uncovered = 0;
            for (double y = vy0 + 0.5; y < vy1; y += 37)
                for (double x = vx0 + 0.5; x < vx1; x += 41)
                {
                    points++;
                    if (!exact.Any(r => r.Contains(x, y))) uncovered++;
                }
            if (uncovered > 0)
                bad.Add($"p{i + 1}: slot {sw}x{sh} px, {uncovered} of {points} visible sample points not under an exact bitmap ({v.Pieces(i).Count} pieces: {string.Join(", ", v.Pieces(i).Take(3).Select(p => p.img.Source is BitmapSource s ? $"{s.PixelWidth}x{s.PixelHeight} over {R(p.img.ActualWidth * dpi)}x{R(p.img.ActualHeight * dpi)}" : "blank"))})");
        }
        return string.Join("; ", bad);
    }

    // ---- what is really on screen -------------------------------------------------------

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetDpiForSystem();
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr o);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);

    private static byte[] Grab(int x, int y, int w, int h)
    {
        IntPtr screen = GetDC(IntPtr.Zero), mem = CreateCompatibleDC(screen), bmp = CreateCompatibleBitmap(screen, w, h);
        IntPtr old = SelectObject(mem, bmp);
        BitBlt(mem, 0, 0, w, h, screen, x, y, 0x00CC0020);
        SelectObject(mem, old);
        BitmapSource src = System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(bmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        var conv = new FormatConvertedBitmap(src, System.Windows.Media.PixelFormats.Bgra32, null, 0);
        var px = new byte[w * h * 4];
        conv.CopyPixels(px, w * 4, 0);
        DeleteObject(bmp); DeleteDC(mem); ReleaseDC(IntPtr.Zero, screen);
        return px;
    }

    /// <summary>
    /// Compares the pixels on the screen with what the engine draws for the same parts of the same pages.
    ///
    /// Each bitmap the window holds at the current scale is rendered again here, from the same rectangle
    /// of the page, and the results are laid together into a picture of the visible part of the page. The
    /// screen has to equal that picture: any resampling, any bitmap a pixel out of place and any
    /// uncovered spot shows up as a difference in a large share of the inked pixels. A few hundred
    /// pixels of faint difference are allowed, because the engine itself does not always shade the
    /// edge of a glyph the same way in two renders of the same rectangle.
    ///
    /// For information it also compares the screen with one render of the whole visible rectangle. That
    /// one may differ in a few glyph edges where the page is drawn in tiles: the engine rounds the place
    /// of each glyph to a fraction of a pixel, and a glyph that sits exactly on the boundary rounds one
    /// way from one origin and the other way from another. At 250 % on a 150 % display every glyph does.
    ///
    /// A bitmap the window drew by the panel's colour stripes is rendered again the same way: three
    /// times as wide, with the tile's margins and in the same bands, and filtered here by the plain
    /// statement of the filter, not by the window's own code.
    /// </summary>
    private static async Task<string> OnScreen(View v, string label)
    {
        v.W.Topmost = true;
        v.W.Activate();
        await Settle(v);
        await Task.Delay(1900);    // badge and scroll mark gone, last frame presented
        await Idle();
        double dpi = v.Dpi;
        int engineDpi = (int)GetDpiForSystem();
        int step = engineDpi / (int)System.Numerics.BigInteger.GreatestCommonDivisor(engineDpi, 96);
        var doc = (Windows.Data.Pdf.PdfDocument)H.F(v.W, "_doc")!;
        Point vs = v.Scroll.PointToScreen(new Point(0, 0));
        double vsw = v.Scroll.ViewportWidth * dpi, vsh = v.Scroll.ViewportHeight * dpi;
        // Windows rounds the window's corners; those few pixels show the desktop, not the page.
        Point ws = v.W.PointToScreen(new Point(0, 0));
        double wl = ws.X, wt = ws.Y, wr = ws.X + v.W.ActualWidth * dpi, wb = ws.Y + v.W.ActualHeight * dpi;
        long compared = 0, differing = 0, uncovered = 0, againstOne = 0, coloured = 0;
        int worst = 0, pagesSeen = 0;
        bool byStripes = false;

        int bandPixels = H.Const<int>(typeof(ViewerWindow), "BandPixels");

        // The same rectangle by the stripes: each colour of a pixel the mean of the sample at its own stripe
        // and the one to either side, the red stripe on the left when stripes is 1 and on the right when -1.
        // Where the page ends, its last sample stands in for the neighbour beyond it.
        async Task<byte[]?> ByStripes(int page, double x, double y, double w, double h, int pw, int ph, double psx, double psy, int stripes, bool tile)
        {
            int left = x > 0 ? step : 0, right = tile ? step : 0, samples = (pw + left + right) * 3;
            int last = Math.Min(samples, ((int)Math.Round((v.PageW(page) - x) * psx) + left) * 3) - 1;
            int band = Math.Max(step, bandPixels / pw / step * step);
            var px = new byte[pw * ph * 4];
            for (int top = 0; top < ph; top += band)
            {
                int rows = Math.Min(band, ph - top);
                byte[]? wide = await Render(page, x - left / psx, y + top / psy, w + (left + right) / psx, rows / psy, samples, rows);
                if (wide == null) return null;
                for (int r = 0; r < rows; r++)
                    for (int c = 0; c < pw; c++)
                        for (int ch = 0; ch < 3; ch++)   // blue, green, red
                        {
                            int third = ch == 1 ? 1 : (ch == 2) == (stripes > 0) ? 0 : 2;
                            int k = (c + left) * 3 + third, a = Math.Max(k - 1, 0), b = Math.Max(a, Math.Min(k + 1, last)), at = r * samples * 4 + ch;
                            px[((top + r) * pw + c) * 4 + ch] = (byte)Math.Floor((wide[at + a * 4] + wide[at + k * 4] + wide[at + b * 4]) / 3.0 + 0.5);
                        }
            }
            return px;
        }

        async Task<byte[]?> Render(int page, double x, double y, double w, double h, int pw, int ph)
        {
            using var pg = doc.GetPage((uint)page);
            using var ras = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            var o = new Windows.Data.Pdf.PdfPageRenderOptions
            {
                SourceRect = new Windows.Foundation.Rect(x, y, w, h),
                DestinationWidth = (uint)(pw * 96 / engineDpi), DestinationHeight = (uint)(ph * 96 / engineDpi),
                BitmapEncoderId = Windows.Graphics.Imaging.BitmapEncoder.BmpEncoderId,
            };
            await pg.RenderToStreamAsync(ras, o);
            ras.Seek(0);
            using Stream s = System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(ras);
            BitmapFrame f = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            if (f.PixelWidth != pw || f.PixelHeight != ph) return null;
            var conv = new FormatConvertedBitmap(f, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            var px = new byte[pw * ph * 4];
            conv.CopyPixels(px, pw * 4, 0);
            return px;
        }

        for (int i = 0; i < v.Pages.Count; i++)
        {
            Border host = v.Host(i);
            Point hs = host.PointToScreen(new Point(0, 0));
            int wpx = (int)Math.Round(host.ActualWidth * dpi), hpx = (int)Math.Round(host.ActualHeight * dpi);
            // the visible part of the page, three pixels in from every edge, in page pixels
            int x0 = (int)Math.Ceiling(Math.Max(0, vs.X - hs.X)) + 3, y0 = (int)Math.Ceiling(Math.Max(0, vs.Y - hs.Y)) + 3;
            int x1 = (int)Math.Floor(Math.Min(wpx, vs.X + vsw - hs.X)) - 3, y1 = (int)Math.Floor(Math.Min(hpx, vs.Y + vsh - hs.Y)) - 3;
            if (x1 - x0 < 8 || y1 - y0 < 8) continue;
            pagesSeen++;
            int rw = x1 - x0, rh = y1 - y0;
            double sx = wpx / v.PageW(i), sy = hpx / v.PageH(i);

            // one render of the whole visible rectangle
            int pw = (rw + step - 1) / step * step, ph = (rh + step - 1) / step * step;
            int stripes = v.Stripes;
            byte[]? one = stripes == 0 ? await Render(i, x0 / sx, y0 / sy, pw / sx, ph / sy, pw, ph)
                                       : await ByStripes(i, x0 / sx, y0 / sy, pw / sx, ph / sy, pw, ph, sx, sy, stripes, false);
            if (one == null) return $"{label}: the reference render did not come back {pw}x{ph}";

            // the window's own pieces at this scale, rendered again and laid together
            byte[]? expected = null;
            bool[]? have = null;
            if (v.Tiling)
            {
                expected = new byte[rw * rh * 4];
                have = new bool[rw * rh];
                var pieces = new List<object>();
                if (v.Sheet(i) is object sheet) pieces.Add(sheet);
                foreach (object t in v.Tiles(i)) pieces.Add(t);
                foreach (object p in pieces)
                {
                    double psx = H.F<double>(p, "Sx"), psy = H.F<double>(p, "Sy");
                    if (Math.Abs(psx - sx) > 1e-9 || Math.Abs(psy - sy) > 1e-9) continue;   // a stand-in or a leftover of another scale
                    double X = H.F<double>(p, "X"), Y = H.F<double>(p, "Y"), W = H.F<double>(p, "W"), Hh = H.F<double>(p, "H");
                    int ox = (int)Math.Round(X * psx), oy = (int)Math.Round(Y * psy), bw = (int)Math.Round(W * psx), bh = (int)Math.Round(Hh * psy);
                    if (ox >= x1 || oy >= y1 || ox + bw <= x0 || oy + bh <= y0) continue;
                    int drawnBy = H.F<int>(p, "Stripes");
                    if (drawnBy != stripes) continue;   // drawn before the stripes changed, and about to be replaced
                    byte[]? px = drawnBy == 0 ? await Render(i, X, Y, W, Hh, bw, bh)
                                              : await ByStripes(i, X, Y, W, Hh, bw, bh, psx, psy, drawnBy, H.F<int>(p, "Col") >= 0);
                    if (px == null) return $"{label}: a piece of page {i + 1} did not render again at {bw}x{bh}";
                    byStripes |= drawnBy != 0;
                    for (int y = Math.Max(y0, oy); y < Math.Min(y1, oy + bh); y++)
                        for (int x = Math.Max(x0, ox); x < Math.Min(x1, ox + bw); x++)
                        {
                            int d = ((y - y0) * rw + x - x0), s = ((y - oy) * bw + x - ox) * 4;
                            expected[d * 4] = px[s]; expected[d * 4 + 1] = px[s + 1]; expected[d * 4 + 2] = px[s + 2];
                            have[d] = true;
                        }
                }
            }

            int gx = (int)Math.Round(hs.X) + x0, gy = (int)Math.Round(hs.Y) + y0;
            byte[] screen = Grab(gx, gy, rw, rh);
            for (int y = 0; y < rh; y++)
                for (int x = 0; x < rw; x++)
                {
                    double px = gx + x, py = gy + y;
                    if ((px - wl < 14 || wr - px < 14) && (py - wt < 14 || wb - py < 14)) continue;
                    int a = (y * rw + x) * 4, b = (y * pw + x) * 4;
                    compared++;
                    if (Math.Max(screen[a], Math.Max(screen[a + 1], screen[a + 2])) - Math.Min(screen[a], Math.Min(screen[a + 1], screen[a + 2])) > 24) coloured++;
                    int d1 = Math.Max(Math.Abs(screen[a] - one[b]), Math.Max(Math.Abs(screen[a + 1] - one[b + 1]), Math.Abs(screen[a + 2] - one[b + 2])));
                    if (d1 > 20) againstOne++;
                    int d = d1;
                    if (expected != null)
                    {
                        if (!have![y * rw + x]) { uncovered++; continue; }
                        d = Math.Max(Math.Abs(screen[a] - expected[a]), Math.Max(Math.Abs(screen[a + 1] - expected[a + 1]), Math.Abs(screen[a + 2] - expected[a + 2])));
                    }
                    if (d > (expected != null ? 2 : 20)) { differing++; if (d > worst) worst = d; }
                }
        }
        v.W.Topmost = false;
        double share = compared == 0 ? 1 : (double)differing / compared;
        string detail = $"{pagesSeen} pages, {compared} px compared, {differing} differ ({R(share * 100)} %), worst {worst}/255, {uncovered} not under a bitmap at this scale; against one render of the visible rectangle {againstOne} differ; {(byStripes ? "drawn by stripes" : "drawn in whole pixels")}, {coloured} coloured px";
        // Asked the same question twice, the engine shades a few glyph edges differently, by up to 44 of 255 in a
        // sample of a render three times as wide. The filter hands a third of that to each of three colours, in
        // the pixels on either side too, so by stripes more pixels may differ, each of them faintly: up to
        // 0.2 % of them on small type at 100 % scaling. The wrong order of the stripes or a band out of place
        // shows in far more pixels than that; a tile drawn without its margins shows only where a stroke
        // crosses a seam, by up to 85 of 255, which is why the worst may not pass 40 here.
        bool ok = v.Tiling ? compared > 0 && uncovered == 0 && share <= (byStripes ? 0.005 : 0.0005) && worst <= (byStripes ? 40 : 64) : compared > 0 && share <= 0.002;
        Check($"screen {label}: what is on screen is the engine's own render, pixel for pixel", ok, detail);
        _lastColoured = coloured;
        _lastByStripes = byStripes;
        return detail;
    }

    /// <summary>Largest distance, in device pixels, of a visible page's corner from the pixel grid.</summary>
    private static double OffGrid(View v)
    {
        double worst = 0, dpi = v.Dpi;
        for (int i = 0; i < v.Pages.Count; i++)
        {
            Border host = v.Host(i);
            Point o = host.TranslatePoint(new Point(0, 0), v.W);
            if (o.Y + host.ActualHeight < 0 || o.Y > v.W.ActualHeight) continue;
            foreach (double c in new[] { o.X * dpi, o.Y * dpi, host.ActualWidth * dpi, host.ActualHeight * dpi })
                worst = Math.Max(worst, Math.Abs(c - Math.Round(c)));
        }
        return worst;
    }

    private static (int idx, double fx, double fy) Locate(View v, Point a)
    {
        for (int i = 0; i < v.Pages.Count; i++)
        {
            Border host = v.Host(i);
            Point o = host.TranslatePoint(new Point(0, 0), v.Scroll);
            if (a.Y >= o.Y && a.Y < o.Y + host.ActualHeight) return (i, (a.X - o.X) / host.ActualWidth, (a.Y - o.Y) / host.ActualHeight);
        }
        return (-1, 0, 0);
    }

    private static Point Where(View v, (int idx, double fx, double fy) loc)
    {
        Border host = v.Host(loc.idx);
        Point o = host.TranslatePoint(new Point(0, 0), v.Scroll);
        return new Point(o.X + loc.fx * host.ActualWidth, o.Y + loc.fy * host.ActualHeight);
    }

    // ---- scenarios ----------------------------------------------------------------------

    private static async Task S_Basic(string dir)
    {
        var sw = Stopwatch.StartNew();
        View v = await Open(Path.Combine(dir, "s3.pdf"));
        Log($"INFO  open + first render {sw.ElapsedMilliseconds} ms, dpi {R(v.Dpi)}, viewport {R(v.Scroll.ViewportWidth)}x{R(v.Scroll.ViewportHeight)} DIP, fit zoom {R(v.Zoom * 100)} %");
        Check("basic: three pages", v.Pages.Count == 3, v.Pages.Count + " pages");
        Check("basic: title is the file name", v.W.Title == "s3.pdf", v.W.Title);
        Check("basic: opens at fit width", v.FitWidth);
        Check("basic: hint hidden", v.Hint.Visibility != Visibility.Visible, v.HintText);
        string bad = Inexact(v, out int rendered, out int missing);
        Check("basic: visible pages rendered", rendered > 0 && missing == 0, $"{rendered} bitmaps, {missing} visible pages blank");
        Check("basic: bitmaps are the exact device-pixel size of their slots", bad.Length == 0, bad);
        Check("basic: pages sit on the pixel grid", OffGrid(v) < 0.01, "worst " + R(OffGrid(v)) + " px");
        foreach (double off in new[] { 123.4567, 77.7, 300.3333 })
        {
            v.Scroll.ScrollToVerticalOffset(off);
            await Settle(v);
            Check($"basic: pages stay on the pixel grid at scroll offset {R(off)}", OffGrid(v) < 0.01, "worst " + R(OffGrid(v)) + " px");
        }
        // The unicode-named copy and a long path
        await Load(v, Directory.GetFiles(dir, "h*llo*.pdf")[0]);
        Check("basic: unicode file name opens", v.Pages.Count == 3, v.W.Title + " / " + v.HintText);
        string lp = Path.Combine(dir, "longpath.txt");
        if (File.Exists(lp))
        {
            string p = File.ReadAllText(lp);
            await Load(v, p);
            Check($"basic: {p.Length}-character path opens", v.Pages.Count == 3, v.HintText);
        }
    }

    private static async Task S_FitSweep(string dir)
    {
        foreach (string name in new[] { "s3.pdf", "one.pdf", "a4x200.pdf" })
        {
            View v = await Open(Path.Combine(dir, name), 500, 700);
            var bad = new List<int>();
            var offByOne = new List<int>();
            double worst = 0;
            int lostFit = 0;
            for (int width = 320; width <= 1400; width++)
            {
                v.W.Width = width;
                await Idle();
                if (!v.FitWidth) lostFit++;
                worst = Math.Max(worst, v.Scroll.ScrollableWidth);
                if (v.HScroll) bad.Add(width);
                // The slot's pixel size against the size a bitmap is rendered at for this zoom. Rounded in
                // two different orders they part by a pixel at some widths, and the page is resampled.
                double scale = v.Zoom * v.Dpi;
                for (int i = 0; i < Math.Min(3, v.Pages.Count); i++)
                {
                    int slotW = (int)Math.Round(v.Host(i).Width * v.Dpi), slotH = (int)Math.Round(v.Host(i).Height * v.Dpi);
                    int bitW = (int)Math.Max(1, Math.Round(v.PageW(i) * scale)), bitH = (int)Math.Max(1, Math.Round(v.PageH(i) * scale));
                    if (slotW != bitW || slotH != bitH) { offByOne.Add(width); break; }
                }
            }
            Check($"fit {name}: the slot and the bitmap round to the same pixel size at every window width", offByOne.Count == 0,
                $"{offByOne.Count} widths differ, first {string.Join(",", offByOne.Take(8))}");
            foreach (int width in new[] { 849, 953, 701 })
            {
                v.W.Width = width;
                await Settle(v);
                string inexact = Inexact(v, out int rendered, out int missing);
                Check($"fit {name}: drawn pixel for pixel at window width {width}", inexact.Length == 0 && missing == 0 && rendered > 0, inexact);
            }
            Check($"fit {name}: fit width never leaves a sideways scroll range (1081 window widths)", bad.Count == 0,
                $"{bad.Count} widths scroll sideways, worst range {R(worst)} DIP, first {string.Join(",", bad.Take(8))}; fit lost {lostFit}x");
            if (bad.Count > 0 && v.Pages.Count > 1)
            {
                v.W.Width = bad[0];
                await Idle();
                v.Scroll.ScrollToTop();
                await Idle();
                double v0 = v.Scroll.VerticalOffset, h0 = v.Scroll.HorizontalOffset;
                Press(v, Key.Right);
                await Idle();
                Check($"fit {name}: Right turns the page at window width {bad[0]}", v.Scroll.VerticalOffset > v0 + 50,
                    $"vertical moved {R(v.Scroll.VerticalOffset - v0)}, horizontal moved {R(v.Scroll.HorizontalOffset - h0)}");
            }
            v.W.Close();
        }
    }

    private static async Task S_ZoomTable(string dir)
    {
        View v = await Open(Path.Combine(dir, "one.pdf"));
        bool all = true;
        foreach (double z in new[] { 0.10, 0.25, 0.5, 1, 1.5, 2, 3, 3.9, 4, 5, 6, 8 })
        {
            var sw = Stopwatch.StartNew();
            v.SetZoom(z, null);
            await Settle(v);
            long ms = sw.ElapsedMilliseconds;
            string bad = Inexact(v, out int rendered, out int missing);
            if (bad.Length > 0 || missing > 0) all = false;
            Log($"INFO  zoom {R(z * 100),5} %: {(bad.Length == 0 && missing == 0 ? "exact" : "NOT exact " + bad + (missing > 0 ? $" {missing} visible blank" : ""))}; settle {ms} ms; {rendered} bitmaps {R(v.BitmapBytes / 1048576.0)} MB; process private {R(PrivateMB())} MB");
        }
        Check("zoom: a Letter page is drawn at the exact device-pixel size at every zoom from 10 % to 800 %", all);
        v.SetZoom(100, null);
        await Idle();
        Check("zoom: clamps at 800 %", Math.Abs(v.Zoom - 8) < 1e-9, R(v.Zoom));
        v.SetZoom(0.0001, null);
        await Idle();
        Check("zoom: clamps at 10 %", Math.Abs(v.Zoom - 0.1) < 1e-9, R(v.Zoom));
    }

    private static async Task S_Anchor(string dir)
    {
        View v = await Open(Path.Combine(dir, "s500.pdf"));
        double worstAll = 0;
        foreach (int page in new[] { 2, 60, 250, 480 })
        {
            v.Fit();
            await Idle();
            v.Scroll.ScrollToVerticalOffset(v.Tops[page] + 100);
            await Idle();
            var a = new Point(v.Scroll.ViewportWidth * 0.5, v.Scroll.ViewportHeight * 0.5);
            var loc = Locate(v, a);
            if (loc.idx < 0) { v.Scroll.ScrollToVerticalOffset(v.Scroll.VerticalOffset + 60); await Idle(); loc = Locate(v, a); }
            double worst = 0;
            var steps = new List<double>();
            for (int i = 0; i < 6; i++) steps.Add(1.1);
            for (int i = 0; i < 9; i++) steps.Add(1 / 1.1);
            for (int i = 0; i < 3; i++) steps.Add(1.1);
            foreach (double s in steps)
            {
                v.SetZoom(v.Zoom * s, a);
                await Idle();
                Point p = Where(v, loc);
                double dy = Math.Abs(p.Y - a.Y) * v.Dpi;
                double dx = v.HScroll ? Math.Abs(p.X - a.X) * v.Dpi : 0;
                worst = Math.Max(worst, Math.Max(dx, dy));
            }
            worstAll = Math.Max(worstAll, worst);
            Log($"INFO  anchor at page {page + 1}: the point under the pointer drifted up to {R(worst)} device px over {steps.Count} wheel steps");
        }
        Check("anchor: the point under the pointer stays within 2 device px while zooming, anywhere in a 500-page file", worstAll <= 2.0, "worst " + R(worstAll) + " px");
    }

    private static async Task S_Keys(string dir)
    {
        View v = await Open(Path.Combine(dir, "s60.pdf"));
        ScrollViewer s = v.Scroll;
        double g = 8 * v.Zoom;
        Press(v, Key.Right); await Idle();
        Check("keys: Right goes to the top of page 2", Math.Abs(s.VerticalOffset - (v.Tops[1] - g)) < 1, R(s.VerticalOffset) + " vs " + R(v.Tops[1] - g));
        Press(v, Key.Right); await Idle();
        Check("keys: Right again goes to page 3", Math.Abs(s.VerticalOffset - (v.Tops[2] - g)) < 1);
        Press(v, Key.Left); await Idle();
        Check("keys: Left goes back to page 2", Math.Abs(s.VerticalOffset - (v.Tops[1] - g)) < 1, R(s.VerticalOffset));
        s.ScrollToVerticalOffset(v.Tops[1] + 200); await Idle();
        Press(v, Key.Left); await Idle();
        Check("keys: Left from mid-page goes to the top of that page", Math.Abs(s.VerticalOffset - (v.Tops[1] - g)) < 1, R(s.VerticalOffset));
        Press(v, Key.End); await Idle();
        Check("keys: End goes to the bottom", Math.Abs(s.VerticalOffset - s.ScrollableHeight) < 1);
        Check("keys: at the end the current page is the last", v.CurrentPage == 59, "page " + (v.CurrentPage + 1));
        Press(v, Key.Right); await Idle();
        Check("keys: Right at the end stays within the document", s.VerticalOffset <= s.ScrollableHeight + 0.5);
        Press(v, Key.Home); await Idle();
        Check("keys: Home goes to the top", s.VerticalOffset < 0.5);
        Press(v, Key.Left); await Idle();
        Check("keys: Left at the top stays at the top", s.VerticalOffset < 0.5, R(s.VerticalOffset));
        double step = s.ViewportHeight * 0.9;
        Press(v, Key.PageDown); await Idle();
        Check("keys: Page Down scrolls 90 % of a screen", Math.Abs(s.VerticalOffset - step) < 1, R(s.VerticalOffset));
        Press(v, Key.Space); await Idle();
        Check("keys: Space scrolls another screen", Math.Abs(s.VerticalOffset - 2 * step) < 1);
        Press(v, Key.Back); await Idle();
        Check("keys: Backspace scrolls back", Math.Abs(s.VerticalOffset - step) < 1);
        Press(v, Key.PageUp); await Idle();
        Check("keys: Page Up returns to the top", s.VerticalOffset < 0.5);
        Press(v, Key.Down); await Idle();
        Check("keys: Down scrolls 60 DIP", Math.Abs(s.VerticalOffset - 60) < 1);
        Press(v, Key.Up); await Idle();
        Check("keys: Up scrolls back", s.VerticalOffset < 0.5);
        // zoomed in past the width: arrows scroll sideways
        v.SetZoom(v.Zoom * 2, null); await Idle();
        double h0 = s.HorizontalOffset, v0 = s.VerticalOffset;
        Press(v, Key.Right); await Idle();
        Check("keys: zoomed in, Right scrolls sideways", s.HorizontalOffset > h0 + 10 && Math.Abs(s.VerticalOffset - v0) < 1, $"h {R(h0)}->{R(s.HorizontalOffset)}");
        await Settle(v);
    }

    private static async Task S_Hud(string dir)
    {
        View v = await Open(Path.Combine(dir, "s60.pdf"));
        Check("badge: shows 1 / 60 on open", v.HudBox.Opacity > 0.9 && v.Hud.Text == "1 / 60", $"'{v.Hud.Text}' opacity {R(v.HudBox.Opacity)}");
        await Task.Delay(1800);
        Check("badge: fades about a second after opening", v.HudBox.Opacity < 0.05, "opacity " + R(v.HudBox.Opacity));
        v.Scroll.ScrollToVerticalOffset(40); await Idle();
        Check("badge: stays hidden while scrolling within a page", v.HudBox.Opacity < 0.05, "opacity " + R(v.HudBox.Opacity));
        Check("scroll mark: shows while scrolling", v.Thumb.Opacity > 0.9, "opacity " + R(v.Thumb.Opacity));
        await Task.Delay(1400);
        Check("scroll mark: fades after scrolling stops", v.Thumb.Opacity < 0.05, "opacity " + R(v.Thumb.Opacity));
        Press(v, Key.Right); await Idle();
        Check("badge: shows 2 / 60 on a page change", v.HudBox.Opacity > 0.9 && v.Hud.Text == "2 / 60", $"'{v.Hud.Text}'");
        Press(v, Key.End); await Idle();
        Check("badge: shows 60 / 60 at the end", v.Hud.Text == "60 / 60", $"'{v.Hud.Text}'");
        v.SetZoom(1.0, null); await Idle();
        Check("badge: shows the zoom level", v.Hud.Text == "100%" || v.Hud.Text == "100 %", $"'{v.Hud.Text}'");
        v.Fit(); await Idle();
        Check("badge: names fit width", v.Hud.Text.StartsWith("Fit"), $"'{v.Hud.Text}'");
        await Settle(v);
        View one = await Open(Path.Combine(dir, "one.pdf"));
        Check("badge: a one-page file says so", one.Hud.Text == "1 page", $"'{one.Hud.Text}'");
    }

    /// <summary>
    /// The card of the first launch after Setup. It is shown here by the window's own ShowGuide, whatever opens
    /// PDFs on this PC, and what a click or Enter would open is caught, so Windows Settings stays closed.
    /// </summary>
    private static async Task S_Guide(string dir)
    {
        View v = await Open(null);
        Check("guide: an ordinary launch shows no card", H.F(v.W, "_guide") == null);
        var opened = new List<string>();
        H.Set(v.W, "_launch", new Action<string>(opened.Add));
        H.M(v.W, "ShowGuide"); await Idle();
        var card = H.F<Border>(v.W, "_guide");
        Point at = card.TranslatePoint(new Point(0, 0), v.W);
        Check("guide: the card stands 16 DIP from the window's top left corner", Math.Abs(at.X - 16) < 0.01 && Math.Abs(at.Y - 16) < 0.01, R(at.X) + ", " + R(at.Y));
        double px = at.X * v.Dpi, py = at.Y * v.Dpi, pw = card.ActualWidth * v.Dpi, ph = card.ActualHeight * v.Dpi;
        double off = new[] { px, py, pw, ph }.Max(d => Math.Abs(d - Math.Round(d)));
        Check("guide: the card sits on the pixel grid", off < 0.01, $"{R(px)}, {R(py)}, {R(pw)} x {R(ph)} px");
        Check("guide: the card is as wide as it says and stays inside the window", card.ActualWidth == DefaultGuide.CardWidth && at.Y + card.ActualHeight < v.W.ActualHeight, $"{R(card.ActualWidth)} x {R(card.ActualHeight)} DIP");
        Thickness line = card.BorderThickness;
        Check("guide: the outline is one device pixel wide on every side, and the corners are round",
              new[] { line.Left, line.Top, line.Right, line.Bottom }.All(t => Math.Abs(t * v.Dpi - 1) < 0.001) && card.CornerRadius.TopLeft >= 8 && card.CornerRadius == new CornerRadius(card.CornerRadius.TopLeft),
              R(line.Left * v.Dpi) + " px");
        Check("guide: every line of the drawing is one device pixel wide", Descendants(card).OfType<Border>().All(b => b.BorderThickness == new Thickness(0) || Math.Abs(b.BorderThickness.Left * v.Dpi - 1) < 0.001));
        Check("guide: the sentence begins Click here, on a mark of its own", Descendants(card).OfType<TextBlock>().Any(t => t.Text.StartsWith("Click here. ")) && Descendants(card).OfType<TextBlock>().Any(t => t.Text == "Click here" && t.Parent is Border b && b.Background != null));
        Check("guide: the type is light", Descendants(card).OfType<TextBlock>().All(t => t.FontWeight == FontWeights.Light));
        Check("guide: the card holds no button", !Descendants(card).Any(d => d is System.Windows.Controls.Primitives.ButtonBase));
        Check("guide: the hint in the middle still shows", v.Hint.Visibility == Visibility.Visible, v.HintText);
        await Task.Delay(400);
        Check("guide: the card has faded in", card.Opacity > 0.99, "opacity " + R(card.Opacity));

        Press(v, Key.Enter); await Idle();
        bool win11 = Environment.OSVersion.Version.Build >= 22000;
        string want = win11 ? "ms-settings:defaultapps?registeredAppUser=Minimal%20PDF" : "ms-settings:defaultapps";
        Check("guide: Enter opens the Default apps page of Windows Settings", opened.Count == 1 && opened[0] == want, string.Join(" ", opened));
        card.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent });
        await Idle();
        Check("guide: a click on the card opens the same page", opened.Count == 2 && opened[1] == want, string.Join(" ", opened));
        Check("guide: the card stays while the page is open", ReferenceEquals(H.F(v.W, "_guide"), card) && v.W.WindowState == WindowState.Normal);

        Press(v, Key.Escape); await Idle();
        Check("guide: Esc hides the card and leaves the window open", H.F(v.W, "_guide") == null && v.W.IsVisible);
        await Task.Delay(400);
        Check("guide: the hidden card is gone from the window", System.Windows.Media.VisualTreeHelper.GetParent(card) == null);
        Press(v, Key.Enter); await Idle();
        Check("guide: with the card gone, Enter opens nothing", opened.Count == 2, string.Join(" ", opened));

        H.M(v.W, "ShowGuide"); await Idle();
        await Load(v, Path.Combine(dir, "s3.pdf"));
        Check("guide: opening a file removes the card", H.F(v.W, "_guide") == null && v.Pages.Count == 3, v.Pages.Count + " pages");
        v.W.Close();
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (DependencyObject d in Descendants(child)) yield return d;
        }
    }

    private static async Task S_Errors(string dir)
    {
        View v = await Open(null);
        Check("empty window: hint shown, title Minimal PDF", v.Hint.Visibility == Visibility.Visible && v.W.Title == "Minimal PDF", v.W.Title + " / " + v.HintText);
        async Task<string> Try(string label, string path)
        {
            var sw = Stopwatch.StartNew();
            await Load(v, path);
            string s = $"pages={v.Pages.Count} title='{v.W.Title}' hint='{v.HintText}' badge='{(v.HudBox.Opacity > 0.5 ? v.Hud.Text : "")}' {sw.ElapsedMilliseconds} ms";
            Log($"INFO  {label}: {s}");
            return v.HintText;
        }
        string h;
        h = await Try("zero-byte file", Path.Combine(dir, "zero.pdf"));
        Check("errors: zero-byte file reports an unreadable PDF", h.Contains("Not a readable PDF") || h.Contains("empty"), h);
        h = await Try("text named .pdf", Path.Combine(dir, "garbage.pdf"));
        Check("errors: non-PDF reports an unreadable PDF", h.Contains("Not a readable PDF"), h);
        h = await Try("header only", Path.Combine(dir, "header-only.pdf"));
        Check("errors: header-only file reports an unreadable PDF", h.Contains("Not a readable PDF"), h);
        await Try("truncated PDF", Path.Combine(dir, "trunc.pdf"));
        h = await Try("missing file", Path.Combine(dir, "does-not-exist.pdf"));
        Check("errors: missing file says so", h.Contains("File not found"), h);
        h = await Try("a folder", dir);
        Check("errors: a folder does not open and says something sensible", v.Pages.Count == 0 && !h.Contains("hidden"), h);
        h = await Try("missing folder", Path.Combine(dir, "nope", "x.pdf"));
        Check("errors: missing folder says file not found", h.Contains("File not found"), h);
        h = await Try("password-protected (user password)", Path.Combine(dir, "enc-user.pdf"));
        Check("errors: password-protected file gets the password message", h.Contains("Password-protected"), h);
        await Try("encrypted, empty user password", Path.Combine(dir, "enc-owner.pdf"));
        h = await Try("256-bit AES, which the engine does not have", Path.Combine(dir, "enc-aes256.pdf"));
        Check("errors: a 256-bit AES file says it is encrypted, not unreadable", h.Contains("encrypted in a way"), h);
        h = await Try("unknown security handler", Path.Combine(dir, "enc-unknown.pdf"));
        Check("errors: an unknown security handler says it is encrypted, not unreadable", h.Contains("encrypted in a way"), h);
        h = await Try("PDF with no pages", Path.Combine(dir, "nopages.pdf"));
        Check("errors: a PDF with no pages does not show a blank window with a '1 / 0' badge", !(v.Pages.Count == 0 && h == "(hidden)"), h + " badge '" + v.Hud.Text + "'");
        h = await Try("page tree declaring 131,072 pages in 2 KB", Path.Combine(dir, "tree17.pdf"));
        Check("errors: a file declaring more pages than the limit is refused with the count", v.Pages.Count == 0 && h.Contains("131,072 pages") && h.Contains("50,000"), h);
        await Try("page tree declaring 16,384 pages", Path.Combine(dir, "tree14.pdf"));
        Check("errors: a file declaring 16,384 pages opens", v.Pages.Count == 16384, v.Pages.Count + " pages");
        // A good file after a failure, then a failure after a good file
        await Try("good file after failures", Path.Combine(dir, "s3.pdf"));
        Check("errors: a good file opens after failures", v.Pages.Count == 3);
        h = await Try("failure after a good file", Path.Combine(dir, "garbage.pdf"));
        Check("errors: after a failure the old pages are gone and the title resets", v.Pages.Count == 0 && v.W.Title == "Minimal PDF", v.W.Title);
        // A file locked for exclusive use
        string locked = Path.Combine(dir, "locked.pdf");
        File.Copy(Path.Combine(dir, "s3.pdf"), locked, true);
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            h = await Try("file locked by another program", locked);
            Check("errors: a locked file reports a reason", v.Pages.Count == 0 && !h.Contains("hidden"), h);
        }
        // A file another program has open for writing but shares
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            await Try("file open for writing elsewhere, shared", locked);
            Check("errors: a file another program is writing but sharing still opens", v.Pages.Count == 3, v.HintText);
        }
        DateTime before = File.GetLastWriteTimeUtc(Path.Combine(dir, "s3.pdf"));
        await Load(v, Path.Combine(dir, "s3.pdf"));
        using (var probe = new FileStream(Path.Combine(dir, "s3.pdf"), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        Check("read-only: the open file is not locked and its modified time is unchanged", File.GetLastWriteTimeUtc(Path.Combine(dir, "s3.pdf")) == before);
    }

    private static async Task S_Rapid(string dir)
    {
        View v = await Open(null);
        string[] files = { "s3.pdf", "s60.pdf", "s500.pdf", "one.pdf", "garbage.pdf" };
        int[] counts = { 3, 60, 500, 1, 0 };
        var tasks = new List<Task>();
        int last = 0;
        for (int i = 0; i < 45; i++)
        {
            last = (i * 7 + 3) % 4;   // never ends on the broken file
            tasks.Add((Task)H.M(v.W, "LoadFileAsync", Path.Combine(dir, files[i % 9 == 4 ? 4 : last]))!);
            if (i % 9 == 4) last = 4;
            if (i % 3 == 0) await Task.Delay(7);
            if (i % 5 == 0) await Idle();
        }
        tasks.Add((Task)H.M(v.W, "LoadFileAsync", Path.Combine(dir, "s60.pdf"))!);
        await Task.WhenAll(tasks);
        await Settle(v);
        Check("rapid: 46 overlapping opens end on the last file", v.Pages.Count == 60 && v.W.Title == "s60.pdf", $"{v.Pages.Count} pages, title '{v.W.Title}', hint '{v.HintText}'");
        Check("rapid: the stack holds exactly the last file's pages", v.Stack.Children.Count == 60, v.Stack.Children.Count + " children");
        Check("rapid: render loop idle afterwards", !v.Pumping);
        string bad = Inexact(v, out int rendered, out int missing);
        Check("rapid: visible pages rendered exactly", rendered > 0 && missing == 0 && bad.Length == 0, $"{rendered} bitmaps, {missing} blank; {bad}");
        // open while a heavy render is in flight
        v.SetZoom(4, null);
        await Task.Delay(180);
        await Load(v, Path.Combine(dir, "s3.pdf"));
        bad = Inexact(v, out rendered, out missing);
        Check("rapid: opening during a heavy render lands on the new file, rendered", v.Pages.Count == 3 && missing == 0 && bad.Length == 0, $"{v.Pages.Count} pages, {missing} blank; {bad}");
    }

    private static async Task S_CloseDuringRender(string dir)
    {
        View v = await Open(Path.Combine(dir, "s500.pdf"));
        v.SetZoom(4, null);
        await Task.Delay(200);
        v.W.Close();
        await Task.Delay(1500);
        Check("close: closing mid-render raises nothing", true);
        View v2 = await Open(null);
        _ = (Task)H.M(v2.W, "LoadFileAsync", Path.Combine(dir, "s5000.pdf"))!;
        await Task.Delay(30);
        v2.W.Close();
        await Task.Delay(1500);
        Check("close: closing mid-load raises nothing", true);
    }

    private static async Task S_BigPages(string dir)
    {
        foreach (string name in new[] { "poster.pdf", "huge.pdf", "tiny.pdf" })
        {
            var sw = Stopwatch.StartNew();
            View v = await Open(Path.Combine(dir, name));
            string bad = Inexact(v, out int rendered, out int missing);
            Log($"INFO  {name}: fit zoom {R(v.Zoom * 100)} %, {rendered} bitmaps {R(v.BitmapBytes / 1048576.0)} MB, {(bad.Length == 0 ? "exact" : "NOT exact " + bad)}, {missing} blank, {sw.ElapsedMilliseconds} ms, private {R(PrivateMB())} MB");
            Check($"big {name}: exact at fit width", bad.Length == 0 && missing == 0, bad);
            v.SetZoom(1.0, null);
            await Settle(v);
            bad = Inexact(v, out rendered, out missing);
            Log($"INFO  {name} at 100 %: {rendered} bitmaps {R(v.BitmapBytes / 1048576.0)} MB, {(bad.Length == 0 ? "exact" : "NOT exact " + bad)}, {missing} blank, private {R(PrivateMB())} MB");
            Check($"big {name}: exact at 100 %", bad.Length == 0 && missing == 0, bad);
            v.W.Close();
            await Task.Delay(100);
        }
    }

    private static async Task S_Mixed(string dir)
    {
        View v = await Open(Path.Combine(dir, "wide-narrow.pdf"));
        string bad = Inexact(v, out int rendered, out int missing);
        Check("mixed: wide and narrow pages exact at fit width", bad.Length == 0 && missing == 0, bad);
        double vw = v.Scroll.ViewportWidth;
        for (int i = 0; i < v.Pages.Count; i++)
        {
            Border host = v.Host(i);
            Point o = host.TranslatePoint(new Point(0, 0), v.Scroll);
            double left = o.X, right = vw - (o.X + host.ActualWidth);
            if (Math.Abs(left - right) > 1.0) { Check($"mixed: page {i + 1} is centred", false, $"left {R(left)}, right {R(right)}"); return; }
        }
        Check("mixed: every page is centred", true);
        View r = await Open(Path.Combine(dir, "s60.pdf"));
        Border h4 = r.Host(3);
        Check("mixed: a page rotated 90 degrees is laid out landscape", h4.Width > h4.Height, $"{R(h4.Width)}x{R(h4.Height)}");
    }

    private static async Task S_Long(string dir)
    {
        var sw = Stopwatch.StartNew();
        View v = await Open(Path.Combine(dir, "s5000.pdf"));
        Log($"INFO  5,000 pages: open + first render {sw.ElapsedMilliseconds} ms, private {R(PrivateMB())} MB");
        Check("long: 5,000 pages open", v.Pages.Count == 5000);
        sw.Restart();
        for (int i = 0; i < 60; i++) { v.Scroll.ScrollToVerticalOffset(v.Scroll.VerticalOffset + 400); await Idle(); }
        double per = sw.ElapsedMilliseconds / 60.0;
        Log($"INFO  5,000 pages: {R(per)} ms per scroll step including layout and idle");
        Check("long: a scroll step costs under 50 ms", per < 50, R(per) + " ms");
        sw.Restart();
        for (int i = 0; i < 10; i++) { v.SetZoom(v.Zoom * (i % 2 == 0 ? 1.1 : 1 / 1.1), null); await Idle(); }
        per = sw.ElapsedMilliseconds / 10.0;
        Log($"INFO  5,000 pages: {R(per)} ms per zoom step including layout");
        Check("long: a zoom step costs under 250 ms", per < 250, R(per) + " ms");
        Press(v, Key.End);
        await Settle(v);
        Check("long: End reaches page 5,000", v.CurrentPage == 4999, "page " + (v.CurrentPage + 1) + " badge '" + v.Hud.Text + "'");
        string bad = Inexact(v, out int rendered, out int missing);
        Check("long: the last pages are rendered exactly", bad.Length == 0 && missing == 0, $"{missing} blank; {bad}");
        Log($"INFO  5,000 pages: {rendered} bitmaps held at the end, private {R(PrivateMB())} MB");
        // Deep in a long file the scroll offset is in the millions of pixels. WPF's compositor keeps
        // offsets as 32-bit floats, so this is where a page could land a fraction of a pixel off the
        // grid. Look at drawn content there: pages with text and hairlines, at fit width and at 800 %.
        v.Fit();
        await Settle(v);
        double gap = H.F<double>(v.W, "_gap");
        foreach (int k in new[] { 3700, 3701, 3702, 3707, 4990 })
        {
            v.Scroll.ScrollToVerticalOffset(v.Tops[k] - gap);
            await OnScreen(v, $"s5000.pdf page {k + 1} at fit width, {R((v.Tops[k] - gap) * v.Dpi / 1e6)} million px down");
        }
        v.SetZoom(8, null);
        await Settle(v);
        gap = H.F<double>(v.W, "_gap");
        foreach (int k in new[] { 520, 521, 3703, 4995 })
        {
            v.Scroll.ScrollToVerticalOffset(v.Tops[k] - gap);
            v.Scroll.ScrollToHorizontalOffset(900);
            await OnScreen(v, $"s5000.pdf page {k + 1} at 800 %, {R((v.Tops[k] - gap) * v.Dpi / 1e6)} million px down");
        }
    }

    private static async Task S_Memory(string dir)
    {
        View v = await Open(Path.Combine(dir, "s60.pdf"));
        double start = PrivateMB();
        double peak = start;
        for (int i = 0; i < 60; i++)
        {
            Press(v, Key.Right);
            await Settle(v);
            peak = Math.Max(peak, PrivateMB());
        }
        Log($"INFO  memory, 60 pages at fit width, paging through all: start {R(start)} MB, peak {R(peak)} MB, end {R(PrivateMB())} MB, {v.BitmapCount} bitmaps {R(v.BitmapBytes / 1048576.0)} MB held");
        Press(v, Key.Home);
        await Settle(v);
        v.SetZoom(4, null);
        await Settle(v);
        peak = 0;
        for (int i = 0; i < 12; i++)
        {
            Press(v, Key.PageDown);
            await Settle(v);
            peak = Math.Max(peak, PrivateMB());
        }
        Log($"INFO  memory, 400 % zoom, 12 screens down: peak {R(peak)} MB, {v.BitmapCount} bitmaps {R(v.BitmapBytes / 1048576.0)} MB held");
        v.SetZoom(8, null);
        await Settle(v);
        peak = 0;
        for (int i = 0; i < 12; i++)
        {
            Press(v, Key.PageDown);
            await Settle(v);
            peak = Math.Max(peak, PrivateMB());
        }
        Log($"INFO  memory, 800 % zoom, 12 screens down: peak {R(peak)} MB, {v.BitmapCount} bitmaps {R(v.BitmapBytes / 1048576.0)} MB held");
        // The process figure above moves with the graphics driver and with what the collector has got round to;
        // the bitmaps the window holds are the part the app decides.
        Check("memory: at 800 % zoom the window holds under 200 MB of bitmaps", v.BitmapBytes < 200L * 1048576, R(v.BitmapBytes / 1048576.0) + " MB in " + v.BitmapCount + " bitmaps");
        H.M(v.W, "Unload");
        await Task.Delay(600);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        await Task.Delay(300);
        Log($"INFO  memory after unloading the document: private {R(PrivateMB())} MB");
    }

    /// <summary>Where the app believes each page starts against where WPF really put it.</summary>
    /// <summary>Scanned pages: one 8.4 MB image a page, which the engine decodes afresh for every render.</summary>
    private static async Task S_Scan(string dir)
    {
        var sw = Stopwatch.StartNew();
        View v = await Open(Path.Combine(dir, "scan.pdf"));
        Log($"INFO  scan: open + first render {sw.ElapsedMilliseconds} ms");
        string bad = Inexact(v, out int rendered, out int missing);
        Check("scan: exact at fit width", bad.Length == 0 && missing == 0, bad);
        foreach (double z in new[] { 1.0, 2.5, 4.0, 8.0 })
        {
            sw.Restart();
            v.SetZoom(z, null);
            await Settle(v);
            long ms = sw.ElapsedMilliseconds;
            bad = Inexact(v, out rendered, out missing);
            Log($"INFO  scan at {R(z * 100)} %: sharp after {ms} ms, {rendered} bitmaps {R(v.BitmapBytes / 1048576.0)} MB, private {R(PrivateMB())} MB");
            Check($"scan: exact at {R(z * 100)} %", bad.Length == 0 && missing == 0, bad);
        }
        sw.Restart();
        for (int i = 0; i < 4; i++) { Press(v, Key.PageDown); await Settle(v); }
        Log($"INFO  scan at 800 %: {R(sw.ElapsedMilliseconds / 4.0)} ms a screen down until sharp again");
        v.W.WindowState = WindowState.Maximized;
        v.Fit();
        sw.Restart();
        await Settle(v);
        Log($"INFO  scan maximized at fit width: sharp after {sw.ElapsedMilliseconds} ms, {v.BitmapCount} bitmaps {R(v.BitmapBytes / 1048576.0)} MB");
        await OnScreen(v, "scan.pdf maximized at fit width");
    }

    /// <summary>What the viewer is like towards its page limit: 32,768 pages from a page tree of 2 KB.</summary>
    private static async Task S_Limit(string dir)
    {
        var sw = Stopwatch.StartNew();
        View v = await Open(Path.Combine(dir, "tree15.pdf"));
        Log($"INFO  32,768 pages: open + first render {sw.ElapsedMilliseconds} ms, private {R(PrivateMB())} MB");
        Check("limit: 32,768 pages open", v.Pages.Count == 32768, v.Pages.Count + " pages");
        sw.Restart();
        for (int i = 0; i < 20; i++) { v.Scroll.ScrollToVerticalOffset(v.Scroll.VerticalOffset + 400); await Idle(); }
        Log($"INFO  32,768 pages: {R(sw.ElapsedMilliseconds / 20.0)} ms per scroll step");
        sw.Restart();
        for (int i = 0; i < 6; i++) { v.SetZoom(v.Zoom * (i % 2 == 0 ? 1.1 : 1 / 1.1), null); await Idle(); }
        Log($"INFO  32,768 pages: {R(sw.ElapsedMilliseconds / 6.0)} ms per zoom step");
        Press(v, Key.End);
        await Settle(v);
        string bad = Inexact(v, out int rendered, out int missing);
        Check("limit: the last of 32,768 pages is reached and drawn pixel for pixel", v.CurrentPage == 32767 && bad.Length == 0 && missing == 0, $"page {v.CurrentPage + 1}, {missing} blank; {bad}");
        await OnScreen(v, "the end of a 32,768-page file");
    }

    private static async Task S_Tops(string dir)
    {
        foreach (string name in new[] { "s500.pdf", "s5000.pdf" })
        {
            View v = await Open(Path.Combine(dir, name));
            double worst = 0; string at = "";
            foreach (double z in new[] { 0, 0.33, 0.5, 0.71, 1.0, 1.37, 2.2 })
            {
                if (z == 0) v.Fit(); else v.SetZoom(z, null);
                await Idle();
                foreach (int i in new[] { 1, v.Pages.Count / 2, v.Pages.Count - 1 })
                {
                    double real = v.Host(i).TranslatePoint(new Point(0, 0), v.Stack).Y;
                    double d = Math.Abs(real - v.Tops[i]) * v.Dpi;
                    if (d > worst) { worst = d; at = $"page {i + 1} at {R(v.Zoom * 100)} %"; }
                }
            }
            Check($"tops {name}: the page positions the app works with are where the pages are", worst < 1.0, $"worst {R(worst)} device px, {at}");
            await Settle(v);
            v.W.Close();
        }
    }

    private static async Task S_Screen(string dir)
    {
        View v = await Open(Path.Combine(dir, "text.pdf"));
        await OnScreen(v, "text.pdf at fit width");
        v.Scroll.ScrollToVerticalOffset(431.7);
        await OnScreen(v, "text.pdf scrolled to an odd offset");
        foreach (double z in new[] { 0.5, 1.0, 1.33, 2.5, 5.0, 8.0 })
        {
            v.SetZoom(z, new Point(300, 400));
            await OnScreen(v, $"text.pdf at {R(z * 100)} %");
        }
        v.Scroll.ScrollToVerticalOffset(v.Scroll.VerticalOffset + 777.3);
        v.Scroll.ScrollToHorizontalOffset(v.Scroll.HorizontalOffset + 333.3);
        await OnScreen(v, "text.pdf at 800 % after panning");
        v.W.Close();
        foreach (string name in new[] { "rot.pdf", "crop.pdf", "origin.pdf", "s60.pdf", "wide-narrow.pdf" })
        {
            View w = await Open(Path.Combine(dir, name));
            await OnScreen(w, name + " at fit width");
            Press(w, Key.Right); Press(w, Key.Right);
            w.SetZoom(3.3, new Point(450, 450));
            await OnScreen(w, name + " at 330 %, third page");
            w.W.Close();
        }
        View m = await Open(Path.Combine(dir, "text.pdf"));
        m.W.WindowState = WindowState.Maximized;
        await Idle();
        await OnScreen(m, "text.pdf maximized at fit width");
    }

    private static long _lastColoured;     // what the last OnScreen saw: pixels on screen that are not grey,
    private static bool _lastByStripes;    // and whether a bitmap under them was drawn by the stripes

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] private static extern bool SystemParametersInfo(uint action, uint param, out uint value, uint winIni);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern bool EnumDisplaySettings(string? device, int mode, byte[] devMode);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(IntPtr monitor, byte[] info);

    /// <summary>
    /// Drawing by the colour stripes of the panel. The filter is held against the plain statement of it;
    /// the window must follow the ClearType setting of Windows; and what is on screen must be the engine's
    /// render by the stripes Windows names, by the opposite ones, and in whole pixels as with ClearType off.
    /// </summary>
    private static async Task S_Stripes(string dir)
    {
        var noise = new Random(7);
        int wrong = 0, cases = 0;
        foreach (int stripes in new[] { 1, -1 })
            foreach (int margin in new[] { 0, 1, 3 })   // device pixels of margin on each side
                foreach (int width in new[] { 1, 2, 37 })
                    foreach (int beyond in new[] { 0, 1, 2 })   // device pixels at the end of the row that lie past the page
                    {
                        int samples = (width + 2 * margin) * 3, onPage = Math.Max(3, samples - beyond * 3);
                        var wide = new byte[samples * 4];
                        noise.NextBytes(wide);
                        var row = new byte[width * 4];
                        ViewerWindow.Thirds(wide, row, margin * 3, onPage, stripes);
                        for (int x = 0; x < width && (x + margin) * 3 + 2 < onPage; x++)   // the pixels on the page
                        {
                            for (int ch = 0; ch < 3; ch++)
                            {
                                int third = ch == 1 ? 1 : (ch == 2) == (stripes > 0) ? 0 : 2;
                                int k = (x + margin) * 3 + third, a = Math.Max(k - 1, 0), b = Math.Min(k + 1, onPage - 1);
                                cases++;
                                if (row[x * 4 + ch] != (byte)Math.Floor((wide[a * 4 + ch] + wide[k * 4 + ch] + wide[b * 4 + ch]) / 3.0 + 0.5)) wrong++;
                            }
                            if (row[x * 4 + 3] != 255) wrong++;
                        }
                    }
        Check("stripes: each colour of a pixel is the mean of the three samples around its stripe, and nothing from beyond the page", wrong == 0, $"{wrong} of {cases} values differ");

        // A pattern as fine as the pixels, a black third in every pixel, has to stay grey: every sample gives each colour the same.
        var hatch = new byte[60 * 3 * 4];
        for (int i = 0; i < hatch.Length; i++) hatch[i] = (byte)(i / 4 % 3 == 0 && i % 4 != 3 ? 0 : 255);
        var grey = new byte[60 * 4];
        ViewerWindow.Thirds(hatch, grey, 0, 180, 1);
        int tint = 0;
        for (int x = 1; x < 59; x++) tint = Math.Max(tint, Math.Max(grey[x * 4], Math.Max(grey[x * 4 + 1], grey[x * 4 + 2])) - Math.Min(grey[x * 4], Math.Min(grey[x * 4 + 1], grey[x * 4 + 2])));
        Check("stripes: a pattern as fine as the pixels stays grey", tint == 0, $"the colours of a pixel are up to {tint} apart");

        // What Windows asks for, read here a second time: ClearType on, the order of its stripes, and how the
        // display the window is on is turned. Upside down, the stripes run the other way; on its side, there are none to draw by.
        int asked = 0;
        if (SystemParametersInfo(0x004A, 0, out uint smoothing, 0) && smoothing != 0 && SystemParametersInfo(0x200A, 0, out uint type, 0) && type == 2
            && SystemParametersInfo(0x2012, 0, out uint order, 0))
            asked = order == 0 ? -1 : 1;

        View v = await Open(Path.Combine(dir, "text.pdf"));
        var info = new byte[104];
        info[0] = 104;
        string? display = null;
        if (GetMonitorInfo(MonitorFromWindow(new System.Windows.Interop.WindowInteropHelper(v.W).Handle, 2), info))
        {
            display = System.Text.Encoding.Unicode.GetString(info, 40, 64);
            display = display.Substring(0, Math.Max(0, display.IndexOf('\0')));
        }
        var mode = new byte[220];
        mode[68] = 220;
        uint turn = EnumDisplaySettings(display, -1, mode) ? BitConverter.ToUInt32(mode, 84) : 0;
        int expected = turn == 0 ? asked : turn == 2 ? -asked : 0;
        Log($"INFO  stripes: Windows asks for {asked}, the display {display} is turned {turn * 90} degrees; the window draws by {v.Stripes}");
        Check("stripes: the window draws by the stripes the ClearType setting names, as the display is turned", v.Stripes == expected, $"window {v.Stripes}, expected {expected}");
        v.SetStripes(0);
        await OnScreen(v, "text.pdf in whole pixels, as with ClearType off");
        long plain = _lastColoured;   // the page has coloured shapes of its own
        Check("stripes 0: the page is drawn in whole pixels", !_lastByStripes);
        foreach (int stripes in new[] { 1, -1 })
        {
            v.SetStripes(stripes);
            await OnScreen(v, stripes > 0 ? "text.pdf by stripes, red first" : "text.pdf by stripes, blue first");
            Check($"stripes {stripes}: the edges of the type are coloured", _lastByStripes && _lastColoured > plain + 500, $"{_lastColoured} coloured px, {plain} in whole pixels");
        }
        v.SetStripes(1);
        v.SetZoom(5.0, new Point(300, 400));
        await OnScreen(v, "text.pdf by stripes at 500 %, in tiles");
        v.W.WindowState = WindowState.Maximized;
        v.Fit();
        await OnScreen(v, "text.pdf by stripes maximized at fit width, in bands");
        // Whole pixels in tiles: what a PC with ClearType off or a display on its side gets at this zoom.
        v.W.WindowState = WindowState.Normal;
        v.SetStripes(0);
        v.SetZoom(5.0, new Point(300, 400));
        await OnScreen(v, "text.pdf in whole pixels at 500 %, in tiles");
        Check("stripes 0 at 500 %: the tiles are drawn in whole pixels", !_lastByStripes);
        v.W.Close();
    }

    /// <summary>What the process holds for each megabyte of bitmap, after a full collection, by scaling mode.</summary>
    private static async Task S_Mem2(string dir)
    {
        async Task<double> Clean()
        {
            for (int i = 0; i < 3; i++) { GC.Collect(2, GCCollectionMode.Forced, true, true); GC.WaitForPendingFinalizers(); await Task.Delay(250); await Idle(); }
            return PrivateMB();
        }
        double empty = await Clean();
        View v = await Open(Path.Combine(dir, "s60.pdf"));
        double fit = await Clean();
        Log($"INFO  empty harness {R(empty)} MB; s60 at fit width: {v.BitmapCount} bitmaps {R(v.BitmapBytes / 1048576.0)} MB, private {R(fit)} MB (+{R(fit - empty)})");
        foreach (double z in new[] { 2.05, 4.0, 8.0 })
        {
            v.SetZoom(z, null);
            await Settle(v);
            double before = PrivateMB();
            double after = await Clean();
            double held = v.BitmapBytes / 1048576.0;
            Log($"INFO  {R(z * 100)} %: {v.BitmapCount} bitmaps {R(held)} MB; private {R(before)} MB as left, {R(after)} MB after a full collection: {R((after - empty) / Math.Max(1, held))} MB of process per MB of bitmap; managed heap {R(GC.GetTotalMemory(false) / 1048576.0)} MB");
            foreach (var mode in new[] { System.Windows.Media.BitmapScalingMode.Linear, System.Windows.Media.BitmapScalingMode.NearestNeighbor, System.Windows.Media.BitmapScalingMode.HighQuality })
            {
                for (int i = 0; i < v.Pages.Count; i++)
                    foreach (var p in v.Pieces(i)) System.Windows.Media.RenderOptions.SetBitmapScalingMode(p.img, mode);
                await Task.Delay(400);
                double m = await Clean();
                Log($"INFO      with {mode}: private {R(m)} MB");
            }
        }
        H.M(v.W, "Unload");
        double unloaded = await Clean();
        Log($"INFO  after unloading: private {R(unloaded)} MB (+{R(unloaded - empty)} over empty)");
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, int data, UIntPtr extra);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] private struct POINT { public int X, Y; }

    /// <summary>Real mouse input along the edges of the window, where the invisible resize band lies.</summary>
    private static async Task S_Edge(string dir)
    {
        View v = await Open(Path.Combine(dir, "s60.pdf"));
        GetCursorPos(out POINT saved);
        try
        {
            async Task<double> WheelAt(double xDip, double yDip)
            {
                v.W.Activate();
                Point s = v.W.PointToScreen(new Point(xDip, yDip));
                SetCursorPos((int)s.X, (int)s.Y);
                await Task.Delay(150);
                double before = v.Scroll.VerticalOffset;
                mouse_event(0x0800, 0, 0, -120, UIntPtr.Zero);
                await Task.Delay(300);
                await Idle();
                return v.Scroll.VerticalOffset - before;
            }
            double w = v.W.ActualWidth, h = v.W.ActualHeight;
            Check("edge: the wheel scrolls in the middle of a normal window", await WheelAt(w / 2, h / 2) > 50);
            double band = await WheelAt(w - 3, h / 2);
            Log($"INFO  normal window, wheel 3 DIP inside the right edge moved {R(band)} DIP");
            v.W.WindowState = WindowState.Maximized;
            await Task.Delay(500);
            await Idle();
            w = v.W.ActualWidth; h = v.W.ActualHeight;
            Check("edge: the wheel scrolls in the middle of a maximized window", await WheelAt(w / 2, h / 2) > 50);
            double right = await WheelAt(w - 1, h / 2), left = await WheelAt(1, h / 2), bottom = await WheelAt(w / 2, h - 1), top = await WheelAt(w / 2, 1);
            Check("edge: maximized, the wheel scrolls with the pointer against each screen edge", right > 50 && left > 50 && bottom > 50 && top > 50,
                $"moved right {R(right)}, left {R(left)}, bottom {R(bottom)}, top {R(top)} DIP");
            // sideways wheel, as a touchpad or tilt wheel sends it
            v.SetZoom(v.Zoom * 2, null);
            await Settle(v);
            var hwnd = new System.Windows.Interop.WindowInteropHelper(v.W).Handle;
            double h0 = v.Scroll.HorizontalOffset;
            SendMessage(hwnd, 0x020E, new IntPtr(120 << 16), IntPtr.Zero);
            await Idle();
            double moved = v.Scroll.HorizontalOffset - h0;
            SendMessage(hwnd, 0x020E, new IntPtr(unchecked((int)0xFF880000)), IntPtr.Zero);
            await Idle();
            Check("edge: a sideways wheel scrolls sideways when zoomed in", moved > 50 && Math.Abs(v.Scroll.HorizontalOffset - h0) < 1, $"moved {R(moved)} DIP, then back to {R(v.Scroll.HorizontalOffset - h0)}");
            Rect work = SystemParameters.WorkArea;
            Check("edge: maximized fills the work area exactly", Math.Abs(w - work.Width) < 1 && Math.Abs(h - work.Height) < 1, $"window {R(w)}x{R(h)}, work area {R(work.Width)}x{R(work.Height)}");
        }
        finally { SetCursorPos(saved.X, saved.Y); }
    }
}
