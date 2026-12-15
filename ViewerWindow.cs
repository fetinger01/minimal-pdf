using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using IOPath = System.IO.Path;
using WinRTBitmapEncoder = Windows.Graphics.Imaging.BitmapEncoder;
using WpfBitmapFrame = System.Windows.Media.Imaging.BitmapFrame;
using System.Windows.Shell;
using System.Windows.Threading;
using Windows.Data.Pdf;

using Windows.Storage.Streams;

namespace MinimalPdf;

/// <summary>
/// The whole app: one borderless window, a continuous vertical page view, zoom. Nothing else.
/// Pages are rendered by the Windows built-in PDF engine (Windows.Data.Pdf) into bitmaps
/// at exactly the device-pixel size they occupy on screen, so text stays crisp at any DPI/zoom.
/// A page small enough for one bitmap is one bitmap, its sheet. A larger one, which is any page
/// once you zoom in far enough, is drawn in tiles around what is on screen, over a coarser sheet.
/// Only pages near the viewport hold bitmaps; the rest are empty white slots.
/// </summary>
internal sealed class ViewerWindow : Window
{
    // ---- tuning -------------------------------------------------------------------------
    private const double Gap = 8;                  // DIPs around pages at 100% (scales with zoom)
    private const double MinZoom = 0.10;
    private const double MaxZoom = 8.0;
    private const double WheelZoomStep = 1.10;     // per wheel notch
    private const double KeyZoomStep = 1.25;       // per Ctrl+plus / Ctrl+minus
    private const double WheelScrollFactor = 0.9;  // DIPs per wheel delta unit (108 DIPs per notch)
    private const double ArrowScrollStep = 60;     // DIPs
    private const double PageStepFraction = 0.9;   // of viewport, for PageUp/PageDown/Space
    private const double ResizeBand = 6;           // DIPs along each edge that resize the window
    private const double DoubleClickSlack = 4;     // device pixels the window may travel during a click and still count as still
    private const double StartWidth = 900;         // DIPs; the first window is this large, or nine tenths of the work area
    private const double StartHeight = 1000;
    private const int MaxPages = 50_000;           // every page has a slot in the window, and layout walks them all; past this the file is refused
    private const long MaxFileBytes = int.MaxValue; // the file is held in memory whole; past 2 GB it is refused before it is read
    private const long SheetPixels = 9_000_000;    // a page of up to this many device pixels is one bitmap (36 MB)
    private const int MaxSheetEdge = 8192;         // and no longer than this on either side
    private const int TileEdge = 1536;             // a larger page is drawn in tiles of about this edge...
    private const double StandInPixels = 2_000_000; // ...over a coarse sheet of this many pixels, which shows until they arrive
    private const double TileWantY = 1.0;          // tiles are drawn this fraction of a viewport above and below the screen,
    private const double TileWantX = 0.5;          // ...and this much to its sides: a page step lands on finished tiles
    private const double TileKeepY = 1.5;          // they are let go beyond these
    private const double TileKeepX = 1.0;
    private const int BandPixels = 3_000_000;      // a bitmap drawn stripe by stripe is asked of the engine in bands of this many device pixels

    private static readonly Brush Backdrop = Frozen(new SolidColorBrush(Color.FromRgb(0xE4, 0xE4, 0xE4)));
    private static readonly Brush HintBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x8A)));
    private static readonly Brush HudBrush = Frozen(new SolidColorBrush(Color.FromArgb(0xB4, 0x20, 0x20, 0x20)));
    private static readonly Brush ThumbBrush = Frozen(new SolidColorBrush(Color.FromArgb(0x7A, 0x30, 0x30, 0x30)));

    // ---- visual tree --------------------------------------------------------------------
    private readonly ScrollViewer _scroll;
    private readonly StackPanel _stack;
    private readonly TextBlock _hint;
    private readonly TextBlock _hud;
    private readonly Border _hudBox;
    private readonly Rectangle _thumb;
    private readonly Grid _root;
    private DefaultGuide? _guide;                      // the card of the first launch after Setup, while it shows; see DefaultGuide
    private readonly DispatcherTimer _hudTimer;
    private readonly DispatcherTimer _thumbTimer;
    private readonly DispatcherTimer _zoomSettle;

    // ---- document state -----------------------------------------------------------------
    private PdfDocument? _doc;
    private InMemoryRandomAccessStream? _docStream;   // must outlive _doc (pages are read lazily)
    private int _docGen;                               // bumped whenever the document changes
    private readonly List<PageSlot> _pages = new();
    private double[] _tops = Array.Empty<double>();    // top y of each page in content coords
    private double _maxPageWidth;                      // DIPs at 100%
    private double _zoom = 1.0;
    private bool _fitWidth = true;
    private double _gap = Gap;                         // the gap at the current zoom, a whole number of device pixels
    private double _dpi = 1.0;                         // device pixels per DIP
    private double _targetScale;                       // zoom*dpi that renders should target
    private int _engineDpi = 96;                       // pixels Windows.Data.Pdf produces per 96 units asked for; see RenderAsync
    private int _stripes;                              // the colour stripes of the monitor's pixels; see Stripes and RenderStripesAsync
    private IntPtr _monitor;                           // the monitor _stripes was read for
    private bool _pumping;
    private int _lastHudPage = -1;                     // last page number shown in the badge

    // ---- mouse state --------------------------------------------------------------------
    private bool _panning;
    private bool _movedWindow;                         // the last press dragged the window
    private Point _panStart;
    private double _panH, _panV;

    private sealed class PageSlot
    {
        public int Index;
        public double W, H;        // DIPs at 100%
        public Border Host = null!;
        public Canvas Layer = null!;                 // holds the bitmaps below
        public Piece? Sheet;                         // the whole page in one bitmap
        public readonly List<Piece> Tiles = new();   // parts of the page at full resolution, when it is too large for one
        public double FailedSx, FailedSy;            // the scale at which a sheet could not be rendered, so it is not tried again
    }

    /// <summary>A bitmap of a rectangle of a page.</summary>
    private sealed class Piece
    {
        public Image Img = null!;
        public int Col = -1, Row = -1;   // position in the grid of tiles; -1 for a sheet
        public double X, Y, W, H;        // the rectangle in page units (DIPs at 100%); it may run past the page's right and bottom edges
        public double Sx, Sy;            // device pixels per page unit it was rendered at
        public int Stripes;              // the stripes it was drawn for, as in _stripes; 0 for one drawn in whole pixels
        public long Bytes;               // native size of the bitmap, registered as GC memory pressure
    }

    /// <summary>One render for the pump to do: the piece it will become and the pixel size to get from the engine.</summary>
    private readonly record struct Job(PageSlot Page, int Col, int Row, double X, double Y, double W, double H,
                                       double Sx, double Sy, int PxW, int PxH, int EngineDpi, int Stripes);

    private const long CollectThreshold = 32L * 1024 * 1024;
    private long _releasedBytes;   // bitmap bytes dropped since the last forced collection

    /// <param name="file">The PDF to open, if any.</param>
    /// <param name="welcome">Setup opened this window at the end of a first install; see <see cref="DefaultGuide"/>.</param>
    public ViewerWindow(string? file, bool welcome = false)
    {
        Title = "Minimal PDF";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        AllowsTransparency = false;
        Background = Backdrop;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        AllowDrop = true;
        Focusable = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        MinWidth = 160;
        MinHeight = 120;
        Width = StartWidth;       // OnSourceInitialized fits both to the monitor the window opens on
        Height = StartHeight;
        InputMethod.SetIsInputMethodEnabled(this, false);   // nothing here takes text; an input method would swallow Space and the letter keys

        // No caption, no buttons. The 6-DIP invisible band along each edge resizes the window.
        // GlassFrameThickness of 1 (not 0) keeps DWM in charge of the frame so Windows 11 still draws
        // its native 1 px border, shadow and rounded corners; the strip itself is covered by our content.
        var chrome = new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(ResizeBand),
            GlassFrameThickness = new Thickness(0, 0, 0, 1),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false,
            NonClientFrameEdges = NonClientFrameEdges.None,
        };
        WindowChrome.SetWindowChrome(this, chrome);
        // Maximized, there is nothing to resize, and the band would swallow every press along the screen edges.
        StateChanged += (_, _) => chrome.ResizeBorderThickness = new Thickness(WindowState == WindowState.Maximized ? 0 : ResizeBand);

        _stack = new StackPanel
        {
            Orientation = Orientation.Vertical,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
        };
        _scroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            CanContentScroll = false,
            Focusable = false,
            Background = Brushes.Transparent,
            PanningMode = PanningMode.Both,
            Content = _stack,
        };

        _hint = new TextBlock
        {
            Foreground = HintBrush,
            FontSize = 14,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Margin = new Thickness(24),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 22,
        };
        _hud = new TextBlock { Foreground = Brushes.White, FontSize = 12 };
        _hudBox = new Border
        {
            Background = HudBrush,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(0, 0, 14, 14),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            IsHitTestVisible = false,
            Opacity = 0,
            Child = _hud,
        };
        _thumb = new Rectangle
        {
            Width = 3,
            RadiusX = 1.5,
            RadiusY = 1.5,
            Fill = ThumbBrush,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 2, 0),
            IsHitTestVisible = false,
            Opacity = 0,
        };

        _root = new Grid();
        _root.Children.Add(_scroll);
        _root.Children.Add(_hint);
        _root.Children.Add(_thumb);
        _root.Children.Add(_hudBox);
        Content = _root;

        _hudTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1100) };
        _hudTimer.Tick += (_, _) => { _hudTimer.Stop(); FadeOut(_hudBox); };
        _thumbTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _thumbTimer.Tick += (_, _) => { _thumbTimer.Stop(); FadeOut(_thumb); };
        _zoomSettle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _zoomSettle.Tick += (_, _) =>
        {
            _zoomSettle.Stop();
            _targetScale = _zoom * _dpi;
            _lastHudPage = CurrentPage();   // a zoom is not a page change; only a later real change shows the badge
            Pump();
        };

        ShowEmptyHint();

        SourceInitialized += OnSourceInitialized;
        Loaded += (_, _) =>
        {
            Focus();
            if (!string.IsNullOrWhiteSpace(file)) _ = LoadFileAsync(file);
            else if (welcome && !DefaultGuide.IsDefault()) ShowGuide();
        };
        // Back from Windows Settings with the choice made, the card has nothing left to say.
        Activated += (_, _) =>
        {
            if (_guide == null || !DefaultGuide.IsDefault()) return;
            HideGuide();
            ShowHud("Now your PDF viewer");
        };
        Closed += (_, _) => Unload();
        _scroll.ScrollChanged += OnScrollChanged;
        PreviewMouseLeftButtonDown += OnMouseDown;
        PreviewMouseMove += OnMouseMove;
        PreviewMouseLeftButtonUp += OnMouseUp;
        LostMouseCapture += (_, _) => EndPan();
        PreviewKeyDown += OnKey;
        DragEnter += OnDragOver;
        DragOver += OnDragOver;
        Drop += OnDrop;
    }

    // ======================================================================================
    // Window plumbing
    // ======================================================================================

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        _engineDpi = Math.Max(1, (int)GetDpiForSystem());   // a first guess; the pump corrects it from what the engine returns
        if (PresentationSource.FromVisual(this) is not HwndSource src) return;
        src.AddHook(WndProc);
        CheckStripes(true);
        // The window opens centred on the monitor under the pointer, which need not be the primary one, so
        // its size is taken from that monitor's work area, here, where the monitor is known and nothing shows yet.
        IntPtr mon = MonitorFromWindow(src.Handle, MONITOR_DEFAULTTONEAREST);
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (WindowStartupLocation == WindowStartupLocation.CenterScreen && mon != IntPtr.Zero && GetMonitorInfo(mon, ref mi))
        {
            double w = (mi.rcWork.Right - mi.rcWork.Left) / _dpi, h = (mi.rcWork.Bottom - mi.rcWork.Top) / _dpi;
            Width = Math.Min(StartWidth, w * 0.9);
            Height = Math.Min(StartHeight, h * 0.9);
            Left = mi.rcWork.Left / _dpi + (w - Width) / 2;
            Top = mi.rcWork.Top / _dpi + (h - Height) / 2;
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _dpi = newDpi.DpiScaleX;
        ApplyLayout();
        if (_fitWidth) Dispatcher.BeginInvoke(new Action(ApplyFitWidth), DispatcherPriority.Loaded);
        _targetScale = _zoom * _dpi;
        CheckStripes(false);
        Pump();
    }

    /// <summary>
    /// Reads how the monitor's pixels are divided, and draws the pages again when that has changed. Asked when
    /// the window opens and when it comes to another monitor; <paramref name="again"/> asks although the
    /// monitor is the same, after a setting of Windows or a display has changed.
    /// </summary>
    private void CheckStripes(bool again)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        IntPtr monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (monitor == _monitor && !again) return;
        _monitor = monitor;
        int stripes = Stripes(monitor);
        if (stripes == _stripes) return;
        _stripes = stripes;
        foreach (PageSlot p in _pages) p.FailedSx = p.FailedSy = 0;   // a sheet that failed one way may come out the other
        Pump();
    }

    /// <summary>
    /// The colour stripes of a monitor's pixels: 1 for red, green and blue side by side from the left, -1 for
    /// blue, green and red, 0 for none to draw by. It is the ClearType setting of Windows that is read, so a
    /// page is smoothed the way the type on the rest of the screen is, and there is nothing to set here.
    /// A monitor turned on its side has its stripes one above the other, where they are no help across a
    /// line of type, and one turned upside down has them in the opposite order.
    /// </summary>
    private static int Stripes(IntPtr monitor)
    {
        if (!SystemParametersInfo(SPI_GETFONTSMOOTHING, 0, out uint smoothing, 0) || smoothing == 0) return 0;
        if (!SystemParametersInfo(SPI_GETFONTSMOOTHINGTYPE, 0, out uint type, 0) || type != FE_FONTSMOOTHINGCLEARTYPE) return 0;
        if (!SystemParametersInfo(SPI_GETFONTSMOOTHINGORIENTATION, 0, out uint order, 0)) return 0;
        int stripes = order == FE_FONTSMOOTHINGORIENTATIONBGR ? -1 : 1;
        var mi = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        var mode = new DEVMODE { dmSize = (ushort)Marshal.SizeOf<DEVMODE>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref mi) || !EnumDisplaySettings(mi.szDevice, ENUM_CURRENT_SETTINGS, ref mode)) return stripes;
        return mode.dmDisplayOrientation switch { DMDO_DEFAULT => stripes, DMDO_180 => -stripes, _ => 0 };
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_GETMINMAXINFO = 0x0024, WM_MOUSEWHEEL = 0x020A, WM_MOUSEHWHEEL = 0x020E;
        const int WM_SETTINGCHANGE = 0x001A, WM_DISPLAYCHANGE = 0x007E, WM_WINDOWPOSCHANGED = 0x0047;
        const long MK_SHIFT = 0x0004, MK_CONTROL = 0x0008;
        if (msg == WM_SETTINGCHANGE || msg == WM_DISPLAYCHANGE)
        {
            CheckStripes(true);   // ClearType switched on or off, or a monitor turned
        }
        else if (msg == WM_WINDOWPOSCHANGED)
        {
            CheckStripes(false);  // moved or sized, perhaps onto another monitor; maximized, WPF reports no move
        }
        else if (msg == WM_MOUSEWHEEL || msg == WM_MOUSEHWHEEL)
        {
            // Taken here and not as a WPF event: WPF drops the wheel while the pointer is on the resize band,
            // and never passes on the sideways wheel of a touchpad or a tilt wheel at all.
            long w = wParam.ToInt64(), l = lParam.ToInt64();
            bool ctrl = (w & MK_CONTROL) != 0 || (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            var at = _scroll.PointFromScreen(new Point((short)(l & 0xFFFF), (short)((l >> 16) & 0xFFFF)));
            Wheel((short)((w >> 16) & 0xFFFF), msg == WM_MOUSEHWHEEL, ctrl, (w & MK_SHIFT) != 0, at);
            handled = true;
        }
        else if (msg == WM_GETMINMAXINFO)
        {
            // Keep a maximized borderless window exactly on the monitor work area
            // (otherwise Windows lets the invisible resize frame hang off-screen and cover the taskbar).
            IntPtr mon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (mon != IntPtr.Zero && GetMonitorInfo(mon, ref mi))
            {
                RECT area = mi.rcWork;
                // A taskbar that hides itself reserves no room, so the work area is the whole monitor, and a
                // window covering a whole monitor keeps the taskbar from sliding back in. Leave it one pixel.
                if (area.Left == mi.rcMonitor.Left && area.Top == mi.rcMonitor.Top && area.Right == mi.rcMonitor.Right && area.Bottom == mi.rcMonitor.Bottom)
                {
                    switch (AutoHideEdge(mi.rcMonitor))
                    {
                        case ABE_LEFT: area.Left++; break;
                        case ABE_TOP: area.Top++; break;
                        case ABE_RIGHT: area.Right--; break;
                        case ABE_BOTTOM: area.Bottom--; break;
                    }
                }
                var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
                mmi.ptMaxPosition.X = area.Left - mi.rcMonitor.Left;
                mmi.ptMaxPosition.Y = area.Top - mi.rcMonitor.Top;
                mmi.ptMaxSize.X = area.Right - area.Left;
                mmi.ptMaxSize.Y = area.Bottom - area.Top;
                // Windows reads the maximized size as one meant for the primary monitor and enlarges it for a
                // larger one, which would push a window maximized there past that monitor's edges. The tracking
                // size stops that. It also keeps a window that is not maximized within one monitor's work area.
                mmi.ptMaxTrackSize = mmi.ptMaxSize;
                Marshal.StructureToPtr(mmi, lParam, false);
            }
        }
        return IntPtr.Zero;
    }

    /// <summary>The edge of the monitor that holds a self-hiding taskbar, or -1. Asked of the shell at most once a second.</summary>
    private int AutoHideEdge(RECT monitor)
    {
        long now = Environment.TickCount64;
        if (now - _barAsked < 1000 && monitor.Left == _barMonitor.Left && monitor.Top == _barMonitor.Top) return _barEdge;
        _barAsked = now;
        _barMonitor = monitor;
        _barEdge = -1;
        for (int edge = ABE_LEFT; edge <= ABE_BOTTOM && _barEdge < 0; edge++)
        {
            var bar = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), uEdge = (uint)edge, rc = monitor };
            if (SHAppBarMessage(ABM_GETAUTOHIDEBAREX, ref bar) != UIntPtr.Zero) _barEdge = edge;
        }
        return _barEdge;
    }

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    // ======================================================================================
    // Loading
    // ======================================================================================

    private async Task LoadFileAsync(string path)
    {
        HideGuide();
        Unload();
        Title = "Minimal PDF";   // the taskbar must not go on naming the file that is gone
        int gen = _docGen;
        string name = IOPath.GetFileName(path);
        _hint.Text = "Opening " + name + "…";
        _hint.Visibility = Visibility.Visible;
        InMemoryRandomAccessStream? stream = null;
        try
        {
            path = IOPath.GetFullPath(path);
            stream = await ReadIntoMemoryAsync(path, () => gen != _docGen);
            if (gen != _docGen) { stream.Dispose(); return; }   // superseded while reading
            PdfDocument doc = await PdfDocument.LoadFromStreamAsync(stream);
            // A page tree that lists the same branch twice at every level declares millions of pages in a
            // few kilobytes. Every page gets a slot in the window, so there has to be a limit.
            if (doc.PageCount > MaxPages)
                throw new IOException("It has " + doc.PageCount.ToString("N0") + " pages. Minimal PDF opens up to " + MaxPages.ToString("N0") + ".");
            var sizes = await Task.Run(() =>
            {
                var arr = new (double W, double H)[doc.PageCount];
                for (uint i = 0; i < doc.PageCount && gen == _docGen; i++)
                {
                    using PdfPage pg = doc.GetPage(i);
                    var sz = pg.Size;
                    arr[i] = (sz.Width, sz.Height);
                }
                return arr;
            });
            if (gen != _docGen)   // superseded by a newer open
            {
                stream.Dispose();
                CollectSoon();
                return;
            }
            if (sizes.Length == 0) throw new InvalidDataException();

            _doc = doc;
            _docStream = stream;
            stream = null;
            _maxPageWidth = 1;
            for (int i = 0; i < sizes.Length; i++)
            {
                var slot = new PageSlot { Index = i, W = Math.Max(1, sizes[i].W), H = Math.Max(1, sizes[i].H), Layer = new Canvas() };
                slot.Host = new Border { Background = Brushes.White, Child = slot.Layer, ClipToBounds = true, SnapsToDevicePixels = true, Tag = slot };
                _pages.Add(slot);
                _stack.Children.Add(slot.Host);
                _maxPageWidth = Math.Max(_maxPageWidth, slot.W);
            }
            Title = name;
            _hint.Visibility = Visibility.Collapsed;
            _fitWidth = true;
            ApplyLayout();              // always size the new slots, even if the fit zoom is unchanged
            _scroll.UpdateLayout();
            ApplyFitWidth();
            _zoomSettle.Stop();
            _targetScale = _zoom * _dpi;
            _scroll.ScrollToTop();
            _lastHudPage = 0;           // the "1 / N" badge below counts as having shown page 1
            ShowHud(sizes.Length == 1 ? "1 page" : "1 / " + sizes.Length);
            Pump();
        }
        catch (Exception ex)
        {
            stream?.Dispose();
            if (gen != _docGen) return;
            Unload();   // whatever was built so far, and the collection that frees the document that was refused
            Title = "Minimal PDF";
            _hint.Text = "Couldn't open " + name + "\n" + Describe(ex);
            _hint.Visibility = Visibility.Visible;
        }
    }

    /// <summary>
    /// Copies the file into memory, so that it is never held open or locked while it is on screen. It is
    /// opened sharing everything, so a PDF that another program still has open for writing can be read too.
    /// <paramref name="superseded"/> turns true when a newer open has made this one pointless.
    /// </summary>
    private static Task<InMemoryRandomAccessStream> ReadIntoMemoryAsync(string path, Func<bool> superseded) => Task.Run(async () =>
    {
        var memory = new InMemoryRandomAccessStream();
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
            if (superseded()) throw new OperationCanceledException();   // opening a file on a share can take long by itself
            if (file.Length > MaxFileBytes) throw new IOException("The file is larger than 2 GB.");
            memory.Size = (ulong)file.Length;   // sized first: a stream left to grow commits twice what is written to it
            var chunk = new byte[1 << 20];
            ulong total = 0;
            int n;
            while ((n = file.Read(chunk, 0, chunk.Length)) > 0)
            {
                if (superseded()) throw new OperationCanceledException();
                await memory.WriteAsync(chunk.AsBuffer(0, n));
                total += (ulong)n;
                if (total > MaxFileBytes) throw new IOException("The file is larger than 2 GB.");   // it grew while it was read
            }
            memory.Size = total;                // the file may have changed length while it was read
            memory.Seek(0);
            return memory;
        }
        catch (Exception ex)
        {
            memory.Dispose();
            if (ex is UnauthorizedAccessException && Directory.Exists(path)) throw new IOException("That is a folder.");
            throw;
        }
    });

    private static string Describe(Exception ex)
    {
        if (ex is FileNotFoundException || ex is DirectoryNotFoundException) return "File not found.";
        if (ex is UnauthorizedAccessException) return "Access denied.";
        const int SharingViolation = unchecked((int)0x80070020), LockViolation = unchecked((int)0x80070021);
        if (ex is IOException && (ex.HResult == SharingViolation || ex.HResult == LockViolation)) return "The file is in use by another program.";
        if (ex is IOException) return ex.Message;
        // The in-memory stream reports a failed allocation as STG_E_INSUFFICIENTMEMORY, which arrives as a COMException.
        const int OutOfMemory = unchecked((int)0x8007000E), StreamOutOfMemory = unchecked((int)0x80030008);
        if (ex is OutOfMemoryException || ex.HResult == OutOfMemory || ex.HResult == StreamOutOfMemory) return "Not enough memory to open this file.";
        // Windows.Data.Pdf reports an encrypted file as HRESULT_FROM_WIN32(ERROR_WRONG_PASSWORD) = 0x8007052B.
        // (0x8007052E is ERROR_LOGON_FAILURE and never occurs here; that constant made this branch dead code.)
        const int WrongPassword = unchecked((int)0x8007052B);
        if (ex.HResult == WrongPassword) return "Password-protected PDFs are not supported.";
        // The engine's own codes for an encryption it does not have, which is 256-bit AES above all, and for
        // a security handler it does not know. Such a file fails even when it needs no password.
        const int UnsupportedEncryption = unchecked((int)0x80048040), UnknownSecurityHandler = unchecked((int)0x80048042);
        if (ex.HResult == UnsupportedEncryption || ex.HResult == UnknownSecurityHandler) return "This PDF is encrypted in a way Windows can't open.";
        return "Not a readable PDF.";
    }

    private void Unload()
    {
        _docGen++;
        _pumping = false;
        foreach (PageSlot p in _pages) Release(p);
        _stack.Children.Clear();
        _pages.Clear();
        CollectSoon();
        _tops = Array.Empty<double>();
        _doc = null;
        _docStream?.Dispose();
        _docStream = null;
        _targetScale = 0;
        _lastHudPage = -1;
        _hudTimer.Stop();                              // the badge spoke of the document that is gone
        _hudBox.BeginAnimation(OpacityProperty, null);
        _hudBox.Opacity = 0;
        _scroll.ScrollToTop();
        _scroll.ScrollToLeftEnd();
        ShowEmptyHint();
    }

    private void ShowEmptyHint()
    {
        _hint.Text = "Drop a PDF here  ·  Ctrl+O to open\n\n" +
                     "Ctrl+wheel or Ctrl + / −  zoom      Ctrl+0  fit width      Ctrl+1  100%\n" +
                     "drag  pan      Ctrl+drag  move window      double-click  maximize      Esc  close";
        _hint.Visibility = Visibility.Visible;
    }

    // ---- the card of the first launch; see DefaultGuide --------------------------------------

    private Action<string> _launch = uri =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();

    private void ShowGuide()
    {
        if (_guide != null) return;
        _guide = new DefaultGuide(_dpi);
        _root.Children.Add(_guide);
    }

    private void HideGuide()
    {
        if (_guide == null) return;
        DefaultGuide card = _guide;
        _guide = null;
        card.Leave(() => _root.Children.Remove(card));
    }

    /// <summary>Opens the page of Windows Settings where the default PDF viewer is chosen. The card stays, to be read beside it.</summary>
    private void OpenDefaultApps()
    {
        try { _launch(DefaultGuide.SettingsUri); }
        catch (Exception) { ShowHud("Couldn't open Windows Settings"); }
    }

    private void OpenDialog()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Open PDF",
            Filter = "PDF documents (*.pdf)|*.pdf|All files (*.*)|*.*",
            AddToRecent = false,
            RestoreDirectory = true,   // or the folder picked from becomes the process's current folder and stays in use
        };
        if (dlg.ShowDialog(this) == true) _ = LoadFileAsync(dlg.FileName);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            _ = LoadFileAsync(files[0]);
            Activate();
        }
        e.Handled = true;
    }

    // ======================================================================================
    // Layout & zoom
    // ======================================================================================

    /// <summary>Sizes every page slot for the current zoom/DPI so each one is a whole number of device pixels.</summary>
    private void ApplyLayout()
    {
        // The gap is a whole number of device pixels too. Left fractional, WPF would round it once per
        // page, and _tops would part from where the pages really are, by up to half a pixel a page.
        double scale = _zoom * _dpi;   // the same product PickNext rounds from, so slot and bitmap agree to the pixel
        double g = _gap = Pixels(Gap, scale) / _dpi;
        double y = g;
        if (_tops.Length != _pages.Count) _tops = new double[_pages.Count];
        for (int i = 0; i < _pages.Count; i++)
        {
            PageSlot p = _pages[i];
            double w = Pixels(p.W, scale) / _dpi;
            double h = Pixels(p.H, scale) / _dpi;
            p.Host.Width = w;
            p.Host.Height = h;
            p.Host.Margin = new Thickness(g, g, g, 0);
            if (p.Sheet != null) Place(p, p.Sheet);
            foreach (Piece t in p.Tiles) Place(p, t);
            _tops[i] = y;
            y += h + g;
        }
        _stack.Margin = new Thickness(0, 0, 0, g);
    }

    /// <summary>
    /// Puts a bitmap over the rectangle of the page it shows. At the scale it was rendered for, that is one
    /// bitmap pixel to one device pixel; at any other zoom it stretches until its replacement arrives.
    /// </summary>
    private static void Place(PageSlot p, Piece t)
    {
        double dx = p.Host.Width / p.W, dy = p.Host.Height / p.H;   // DIPs on screen per page unit
        Canvas.SetLeft(t.Img, t.X * dx);
        Canvas.SetTop(t.Img, t.Y * dy);
        t.Img.Width = t.W * dx;
        t.Img.Height = t.H * dy;
    }

    private void ApplyFitWidth()
    {
        if (_pages.Count == 0) return;
        double vw = _scroll.ViewportWidth;
        if (vw <= 0) return;
        // The widest page and its two gaps are each rounded to whole device pixels, which can come to a
        // pixel more than the viewport holds. Step the zoom down until they fit, so that fit width never
        // leaves a sliver to scroll sideways: Left and Right would scroll it instead of turning the page.
        double span = (_maxPageWidth + 2 * Gap) * _dpi;
        double room = Math.Round(vw * _dpi);
        double z = room / span;
        for (int i = 0; i < 4 && Pixels(_maxPageWidth, z * _dpi) + 2 * Pixels(Gap, z * _dpi) > room; i++)
            z -= 0.5 / span;
        SetZoom(z, null, fit: true);
        _fitWidth = true;
    }

    /// <summary>Change zoom keeping the document point under <paramref name="anchor"/> (viewport coords) fixed.</summary>
    private void SetZoom(double z, Point? anchor, bool fit = false)
    {
        if (_pages.Count == 0) return;
        z = Math.Clamp(z, MinZoom, MaxZoom);
        _fitWidth = fit;
        if (Math.Abs(z - _zoom) < 1e-9 && _tops.Length == _pages.Count)
        {
            if (!fit) ShowHud(ZoomText(z));
            return;
        }
        Point a = anchor ?? new Point(_scroll.ViewportWidth / 2, _scroll.ViewportHeight / 2);
        Point stackPos = _stack.TranslatePoint(new Point(0, 0), _scroll);
        double px = a.X - stackPos.X;
        double py = a.Y - stackPos.Y;
        // Vertically the anchor is kept as a page and a fraction of that page's height. Page heights and
        // gaps are rounded to whole pixels, so scaling the distance from the top of the document instead
        // drifts by up to half a pixel for every page above the pointer.
        bool laidOut = _tops.Length == _pages.Count;
        int page = laidOut ? PageAt(py) : 0;
        double frac = laidOut ? (py - _tops[page]) / _pages[page].Host.Height : 0;
        double ratio = z / _zoom;
        _zoom = z;
        ApplyLayout();
        _scroll.UpdateLayout();
        double slack = Math.Max(0, (_scroll.ViewportWidth - _stack.ActualWidth) / 2);
        _scroll.ScrollToHorizontalOffset(slack + px * ratio - a.X);
        _scroll.ScrollToVerticalOffset(_tops[page] + frac * _pages[page].Host.Height - a.Y);
        _zoomSettle.Stop();
        _zoomSettle.Start();
        ShowHud(fit ? "Fit width" : ZoomText(z));
    }

    private static string ZoomText(double z) => Math.Round(z * 100) + "%";

    private bool HorizontallyScrollable => _scroll.ScrollableWidth > 0.5;

    /// <summary>The page at height y of the content: the last one that starts at or above it.</summary>
    private int PageAt(double y)
    {
        int lo = 0, hi = _tops.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (_tops[mid] <= y) lo = mid; else hi = mid - 1;
        }
        return Math.Max(0, lo);
    }

    private int CurrentPage()
    {
        if (_tops.Length == 0) return 0;
        // At the very top the first page is the current one, and at the very end the last, however little
        // of the screen they take. In that order, so a document that fits on screen is on page 1.
        if (_scroll.VerticalOffset <= 0.5) return 0;
        if (_scroll.VerticalOffset >= _scroll.ScrollableHeight - 0.5) return _tops.Length - 1;
        return PageAt(_scroll.VerticalOffset + _scroll.ViewportHeight * 0.4 + _gap);
    }

    private void GoPage(int direction)
    {
        if (_tops.Length == 0) return;
        double g = _gap;
        double off = _scroll.VerticalOffset;
        int idx = 0;
        while (idx < _tops.Length - 1 && _tops[idx] + _pages[idx].Host.Height <= off + 1) idx++;
        int target;
        if (direction > 0) target = Math.Min(_tops.Length - 1, idx + 1);
        else target = off > _tops[idx] - g + 2 ? idx : Math.Max(0, idx - 1);
        if (direction > 0 && _tops[target] - g <= off + 1) return;   // on the last page there is no next one, and no reason to jump back to its top
        _scroll.ScrollToVerticalOffset(_tops[target] - g);
    }

    private void ScrollBy(double dx, double dy)
    {
        if (dx != 0) _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset + dx);
        if (dy != 0) _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + dy);
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        bool sizeChanged = e.ViewportWidthChange != 0 || e.ViewportHeightChange != 0;
        if (sizeChanged && _fitWidth && e.ViewportWidthChange != 0) ApplyFitWidth();
        UpdateThumb();
        if (e.VerticalChange != 0 && e.ExtentHeightChange == 0 && !sizeChanged)
        {
            // The scroll mark shows on every real scroll (UpdateThumb hides it when the document fits).
            Show(_thumb);
            _thumbTimer.Stop();
            _thumbTimer.Start();
            // The page badge shows only when the page number actually changes, and never while a
            // zoom is settling (that would overwrite the zoom badge within the same frame).
            if (_pages.Count > 1 && !_zoomSettle.IsEnabled)
            {
                int cur = CurrentPage();
                if (cur != _lastHudPage)
                {
                    _lastHudPage = cur;
                    ShowHud((cur + 1) + " / " + _pages.Count);
                }
            }
        }
        Pump();
    }

    // ======================================================================================
    // Rendering
    // ======================================================================================

    /// <summary>Renders, one bitmap at a time, whatever is nearest the viewport and not yet at the target scale.</summary>
    private async void Pump()
    {
        if (_pumping || _doc == null || _targetScale <= 0) return;
        // Remember which document this loop belongs to. Unload() clears _pumping so the next
        // document can start its own loop at once; a superseded loop must then exit without touching
        // the flag, otherwise two loops render the same document concurrently.
        int myGen = _docGen;
        _pumping = true;
        try
        {
            int corrections = 0;
            while (true)
            {
                PdfDocument? doc = _doc;
                if (doc == null || myGen != _docGen) break;
                if (PickNext() is not Job j) break;
                BitmapSource? bmp = null;
                try { bmp = await Task.Run(() => RenderAsync(doc, j)); }
                catch (Exception) { /* leave the piece blank rather than crash the viewer */ }
                if (myGen != _docGen) break;
                if (bmp != null && bmp.PixelWidth != j.PxW && corrections < 2)
                {
                    // The engine scaled by something other than the guess. Take its word for it and render again:
                    // first the resolution it wrote into the bitmap, then the size it returned for the size asked.
                    int byHeader = (int)Math.Round(bmp.DpiX);
                    int bySize = j.PxW >= 256 ? (int)Math.Round(bmp.PixelWidth * 96.0 / (j.PxW * 96 / j.EngineDpi)) : 0;
                    int measured = corrections == 0 && byHeader != j.EngineDpi ? byHeader : bySize;
                    if (measured >= 48 && measured <= 960 && measured != _engineDpi)
                    {
                        _engineDpi = measured;
                        foreach (PageSlot p in _pages)   // tiles are cut on a grid that follows this value
                        {
                            foreach (Piece t in p.Tiles) Discard(p, t);
                            p.Tiles.Clear();
                        }
                        corrections++;
                        continue;
                    }
                }
                Show(j, bmp);
            }
        }
        finally
        {
            if (myGen == _docGen) _pumping = false;   // only the loop that still owns the document releases it
        }
        if (myGen != _docGen) return;
        CollectIfWorthwhile();
    }

    /// <summary>
    /// Bitmap pixels live in native (WIC) memory that is only returned when the managed wrapper is
    /// finalized. Our managed allocation rate is tiny, so without a nudge the GC would let hundreds
    /// of megabytes of stale page renders pile up. Collect once enough has been dropped, at idle.
    /// </summary>
    private void CollectIfWorthwhile()
    {
        if (_releasedBytes < CollectThreshold) return;
        _releasedBytes = 0;
        Dispatcher.BeginInvoke(new Action(() => GC.Collect(2, GCCollectionMode.Forced, blocking: false)), DispatcherPriority.ApplicationIdle);
    }

    /// <summary>A document just let go holds its native memory until its wrapper is collected. Ask for that, at idle.</summary>
    private void CollectSoon()
    {
        _releasedBytes = CollectThreshold;
        CollectIfWorthwhile();
    }

    /// <summary>Puts a finished render on its page. A failed one leaves a blank piece, so it is not tried again at this scale.</summary>
    private void Show(Job j, BitmapSource? bmp)
    {
        PageSlot p = j.Page;
        if (bmp == null && j.Col < 0 && p.Sheet != null)
        {
            p.FailedSx = j.Sx;   // keep the sheet that is showing, soft as it is, over a blank page
            p.FailedSy = j.Sy;
            return;
        }
        var t = new Piece { Col = j.Col, Row = j.Row, X = j.X, Y = j.Y, W = j.W, H = j.H, Sx = j.Sx, Sy = j.Sy, Stripes = j.Stripes };
        t.Img = new Image { Source = bmp, Stretch = Stretch.Fill, SnapsToDevicePixels = true };
        RenderOptions.SetBitmapScalingMode(t.Img, BitmapScalingMode.HighQuality);
        if (bmp != null)
        {
            t.Bytes = (long)bmp.PixelWidth * bmp.PixelHeight * 4;
            GC.AddMemoryPressure(t.Bytes);
        }
        Place(p, t);
        if (j.Col < 0)
        {
            p.Layer.Children.Insert(0, t.Img);   // under the tiles
            if (p.Sheet != null) Discard(p, p.Sheet);
            p.Sheet = t;
            p.FailedSx = p.FailedSy = 0;      // a failure is remembered only as long as the sheet it spared
        }
        else
        {
            p.Layer.Children.Add(t.Img);         // over the sheet and over tiles of an older scale
            p.Tiles.Add(t);
        }
    }

    private void Discard(PageSlot p, Piece t)
    {
        p.Layer.Children.Remove(t.Img);
        t.Img.Source = null;
        if (t.Bytes > 0)
        {
            GC.RemoveMemoryPressure(t.Bytes);
            _releasedBytes += t.Bytes;
            t.Bytes = 0;
        }
    }

    private void Release(PageSlot p)
    {
        if (p.Sheet != null) Discard(p, p.Sheet);
        p.Sheet = null;
        p.FailedSx = p.FailedSy = 0;
        foreach (Piece t in p.Tiles) Discard(p, t);
        p.Tiles.Clear();
    }

    /// <summary>
    /// The next bitmap worth rendering, and a sweep of those no longer worth keeping. In order: the sheets
    /// of the pages on screen, nearest the middle first; the tiles on and just around the screen; the sheets
    /// of the pages within a screen above and below.
    /// </summary>
    private Job? PickNext()
    {
        if (_tops.Length != _pages.Count) return null;
        double vw = _scroll.ViewportWidth, vh = _scroll.ViewportHeight;
        double vTop = _scroll.VerticalOffset;
        double vBottom = vTop + vh;
        double keepTop = vTop - vh;          // keep one viewport of pages above and below
        double keepBottom = vBottom + vh;
        double center = vTop + vh / 2;
        int step = _engineDpi / Gcd(_engineDpi, 96);        // the engine returns the size asked for only in multiples of this
        int tile = Math.Max(step, TileEdge / step * step);
        int edge = Math.Max(step, MaxSheetEdge / step * step);   // the longest side a sheet may have, a size the engine returns
        // While a zoom is settling, only pages with nothing to show are rendered, and at the smaller of the
        // old and the passing scale, so that zooming out does not draw newly uncovered pages at the old, large size.
        bool settling = _zoomSettle.IsEnabled;
        double scale = settling ? Math.Min(_targetScale, _zoom * _dpi) : _targetScale;
        Job? best = null;
        double bestKey = double.MaxValue;
        for (int i = 0; i < _pages.Count; i++)
        {
            PageSlot p = _pages[i];
            double y0 = _tops[i];
            double y1 = y0 + p.Host.Height;
            if (y1 < keepTop || y0 > keepBottom)
            {
                Release(p);
                continue;
            }
            bool visible = y1 >= vTop && y0 <= vBottom;

            // The page at the target scale, in device pixels. Width and height are rounded one by one, as
            // ApplyLayout rounds the slot, so the two scales differ by a hair and the page fills its slot.
            int wpx = Pixels(p.W, scale);
            int hpx = Pixels(p.H, scale);
            double sx = wpx / p.W, sy = hpx / p.H;
            bool tiled = (long)wpx * hpx > SheetPixels || Math.Max(wpx, hpx) > edge;

            // The sheet is the page itself when one bitmap can hold it. Otherwise it is a stand-in of a size
            // that depends on the page alone: it shows at once and stays while tiles come and go.
            int sw = wpx, sh = hpx;
            if (tiled)
            {
                double fit = Math.Min(Math.Sqrt(StandInPixels / (p.W * p.H)), edge / Math.Max(p.W, p.H));
                sw = Math.Max(1, (int)(p.W * fit));
                sh = Math.Max(1, (int)(p.H * fit));
            }
            double ssx = sw / p.W, ssy = sh / p.H;
            int sheetStripes = tiled ? 0 : _stripes;   // a stand-in shows enlarged, and stripes are for a bitmap shown pixel for pixel
            bool sheetCurrent = p.Sheet != null && ((p.Sheet.Sx == ssx && p.Sheet.Sy == ssy && p.Sheet.Stripes == sheetStripes) || (p.FailedSx == ssx && p.FailedSy == ssy));
            if (!sheetCurrent && !(settling && p.Sheet != null))
            {
                // A page with nothing to show comes first. A tiled page still showing an older sheet waits for its tiles.
                double rank = !visible ? 2e9 : tiled && p.Sheet != null ? 1.5e9 : 0;
                double key = rank + Math.Abs((y0 + y1) / 2 - center);
                if (key < bestKey)
                {
                    bestKey = key;
                    int pw = RoundUp(sw, step), ph = RoundUp(sh, step);
                    best = new Job(p, -1, -1, 0, 0, pw / ssx, ph / ssy, ssx, ssy, pw, ph, _engineDpi, sheetStripes);
                }
            }
            bool inBand = y1 >= vTop - vh * TileWantY && y0 <= vBottom + vh * TileWantY;
            if (p.Tiles.Count == 0 && !(tiled && inBand)) continue;

            Point o = p.Host.TranslatePoint(new Point(0, 0), _scroll);   // where the page is on screen
            double ux = p.W / p.Host.Width, uy = p.H / p.Host.Height;    // page units per DIP on screen

            // Tiles: for a page too large for one bitmap, around the screen, once the zoom has settled.
            int missing = 0;
            if (tiled && inBand && !settling)
            {
                // the screen and a margin around it, in the page's device pixels at the target scale
                double xa = (-o.X - vw * TileWantX) * ux * sx, xb = (vw - o.X + vw * TileWantX) * ux * sx;
                double ya = (-o.Y - vh * TileWantY) * uy * sy, yb = (vh - o.Y + vh * TileWantY) * uy * sy;
                if (xb > 0 && xa < wpx && yb > 0 && ya < hpx)
                {
                    int c0 = Math.Max(0, (int)Math.Floor(xa / tile)), c1 = Math.Min((wpx - 1) / tile, (int)Math.Floor(xb / tile));
                    int r0 = Math.Max(0, (int)Math.Floor(ya / tile)), r1 = Math.Min((hpx - 1) / tile, (int)Math.Floor(yb / tile));
                    double mx = (vw / 2 - o.X) * ux * sx, my = (vh / 2 - o.Y) * uy * sy;   // the middle of the screen
                    for (int r = r0; r <= r1; r++)
                    {
                        for (int c = c0; c <= c1; c++)
                        {
                            if (HasTile(p, c, r, sx, sy, _stripes)) continue;
                            missing++;
                            double key = 1e9 + Math.Abs((c + 0.5) * tile - mx) + Math.Abs((r + 0.5) * tile - my);
                            if (key < bestKey)
                            {
                                bestKey = key;
                                best = new Job(p, c, r, c * tile / sx, r * tile / sy, tile / sx, tile / sy, sx, sy, tile, tile, _engineDpi, _stripes);
                            }
                        }
                    }
                }
            }

            // Let go of tiles away from the screen, and of tiles at an older scale once what replaces them is up.
            bool replaced = tiled ? inBand && !settling && missing == 0 : sheetCurrent;
            double kxa = (-o.X - vw * TileKeepX) * ux, kxb = (vw - o.X + vw * TileKeepX) * ux;   // in page units
            double kya = (-o.Y - vh * TileKeepY) * uy, kyb = (vh - o.Y + vh * TileKeepY) * uy;
            for (int k = p.Tiles.Count - 1; k >= 0; k--)
            {
                Piece t = p.Tiles[k];
                bool current = tiled && t.Sx == sx && t.Sy == sy && t.Stripes == _stripes;
                bool near = t.X < kxb && t.X + t.W > kxa && t.Y < kyb && t.Y + t.H > kya;
                if (near && (current || !replaced)) continue;
                Discard(p, t);
                p.Tiles.RemoveAt(k);
            }
        }
        return best;
    }

    private static bool HasTile(PageSlot p, int col, int row, double sx, double sy, int stripes)
    {
        foreach (Piece t in p.Tiles)
            if (t.Col == col && t.Row == row && t.Sx == sx && t.Sy == sy && t.Stripes == stripes) return true;
        return false;
    }

    /// <summary>A length in page units as whole device pixels. The slots and the bitmaps both come from here.</summary>
    private static int Pixels(double units, double scale) => (int)Math.Max(1, Math.Round(units * scale));

    private static int RoundUp(int value, int step) => (value + step - 1) / step * step;

    private static int Gcd(int a, int b)
    {
        while (b != 0) (a, b) = (b, a % b);
        return a;
    }

    /// <summary>
    /// Renders a rectangle of a page. Windows.Data.Pdf takes the destination size in device-independent
    /// units and multiplies it by a display scale of its own, 1.5 on a 150 % system, so the size to ask
    /// for is the pixel size divided by that scale; PickNext only asks for pixel sizes that divide evenly.
    /// The source rectangle may run past the right and bottom edges of the page: the engine keeps the
    /// scale and leaves the excess white, and the page's slot clips it.
    /// </summary>
    private static async Task<BitmapSource> RenderAsync(PdfDocument doc, Job j)
    {
        using PdfPage page = doc.GetPage((uint)j.Page.Index);
        if (j.Stripes != 0)
        {
            // Whatever stops the wider render, memory above all, the page is still worth drawing the plain way.
            try { if (await RenderStripesAsync(page, j) is BitmapSource sharp) return sharp; }
            catch (Exception) { }
        }
        // Sized for the bitmap to come, header and 32 bits a pixel: left to grow, the stream commits twice that.
        using var ras = new InMemoryRandomAccessStream { Size = 54 + (ulong)j.PxW * (ulong)j.PxH * 4 };
        var options = new PdfPageRenderOptions
        {
            SourceRect = new Windows.Foundation.Rect(j.X, j.Y, j.W, j.H),
            DestinationWidth = (uint)(j.PxW * 96 / j.EngineDpi),
            DestinationHeight = (uint)(j.PxH * 96 / j.EngineDpi),
            BitmapEncoderId = WinRTBitmapEncoder.BmpEncoderId,   // cheapest encode/decode round-trip
        };
        await page.RenderToStreamAsync(ras, options);
        ras.Seek(0);
        using Stream s = ras.AsStreamForRead();
        WpfBitmapFrame frame = WpfBitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }

    /// <summary>
    /// Renders a rectangle of a page with three times the detail across. A pixel of the panel is three stripes
    /// side by side, one for each colour, and Windows.Data.Pdf smooths an edge in whole pixels and in grey.
    /// So the engine is asked for a bitmap three times as wide, one sample for every stripe, and each colour
    /// of a pixel is taken from the samples around its own stripe: see Thirds. An upright stroke then stands
    /// where it belongs to a third of a pixel, as ClearType sets type and as other viewers draw their pages.
    ///
    /// A tile needs the samples just beyond its sides, so it is rendered with a margin there, of the least
    /// width the engine returns. The wide bitmap is asked for in bands from top to bottom, each about as
    /// large as a plain render of the whole would be, and is read from the engine's stream a few rows at a
    /// time, so that it is never held in memory a second time.
    ///
    /// Returns null when the engine answers with a size or a format that was not asked for. RenderAsync then
    /// renders the plain way, and the pump learns the engine's scale from that.
    /// </summary>
    private static async Task<BitmapSource?> RenderStripesAsync(PdfPage page, Job j)
    {
        int step = j.EngineDpi / Gcd(j.EngineDpi, 96);
        int left = j.X > 0 ? step : 0, right = j.Col >= 0 ? step : 0;   // the margins, in device pixels
        int samples = (j.PxW + left + right) * 3;
        // The row may run past the page's right edge, where the engine leaves white that is no part of the page.
        int onPage = Math.Min(samples, ((int)Math.Round((j.Page.W - j.X) * j.Sx) + left) * 3);
        int band = Math.Max(step, BandPixels / j.PxW / step * step);    // rows asked for at a time
        int stride = j.PxW * 4, wideStride = samples * 4;
        int rowsAtOnce = Math.Max(1, (1 << 20) / wideStride);
        byte[] wide = ArrayPool<byte>.Shared.Rent(rowsAtOnce * wideStride);
        byte[] line = new byte[stride];
        IntPtr pixels = Marshal.AllocHGlobal((IntPtr)((long)stride * j.PxH));
        try
        {
            for (int top = 0; top < j.PxH; top += band)
            {
                int rows = Math.Min(band, j.PxH - top);
                using var ras = new InMemoryRandomAccessStream { Size = 54 + (ulong)wideStride * (ulong)rows };
                var options = new PdfPageRenderOptions
                {
                    SourceRect = new Windows.Foundation.Rect(j.X - left / j.Sx, j.Y + top / j.Sy, j.W + (left + right) / j.Sx, rows / j.Sy),
                    DestinationWidth = (uint)(samples * 96 / j.EngineDpi),
                    DestinationHeight = (uint)(rows * 96 / j.EngineDpi),
                    BitmapEncoderId = WinRTBitmapEncoder.BmpEncoderId,
                };
                await page.RenderToStreamAsync(ras, options);
                ras.Seek(0);
                using Stream s = ras.AsStreamForRead(0);   // unbuffered: every read below goes straight into the array
                // A BMP file: 54 bytes of header, which hold the size of the picture and its depth, then the
                // rows. The engine writes 32 bits a pixel, uncompressed, the bottom row first.
                s.ReadExactly(wide, 0, 54);
                int width = BitConverter.ToInt32(wide, 18), height = BitConverter.ToInt32(wide, 22);
                if (wide[0] != 'B' || wide[1] != 'M' || BitConverter.ToInt32(wide, 10) != 54 || width != samples || Math.Abs(height) != rows
                    || BitConverter.ToInt16(wide, 28) != 32 || BitConverter.ToInt32(wide, 30) != 0) return null;
                for (int read = 0; read < rows;)
                {
                    int n = Math.Min(rowsAtOnce, rows - read);
                    s.ReadExactly(wide, 0, n * wideStride);
                    for (int r = 0; r < n; r++, read++)
                    {
                        Thirds(wide.AsSpan(r * wideStride, wideStride), line, left * 3, onPage, j.Stripes);
                        int y = top + (height > 0 ? rows - 1 - read : read);
                        Marshal.Copy(line, 0, pixels + (nint)((long)y * stride), stride);
                    }
                }
            }
            BitmapSource bmp = BitmapSource.Create(j.PxW, j.PxH, 96, 96, PixelFormats.Bgr32, null, pixels, stride * j.PxH, stride);
            bmp.Freeze();
            return bmp;
        }
        finally
        {
            Marshal.FreeHGlobal(pixels);
            ArrayPool<byte>.Shared.Return(wide);
        }
    }

    /// <summary>
    /// One row of device pixels from a row with three samples to the pixel, blue, green, red and a spare byte
    /// each, as the row to fill has them. A pixel's left stripe takes its colour from the first of the three
    /// samples and the right stripe from the third, green from the middle one, and each is the mean of that
    /// sample and the one to either side. Every sample so gives a third of itself to each colour, which keeps
    /// the colour at an edge faint and leaves a fine pattern, hatching or the dots of a scan, as grey as it
    /// was. <paramref name="skip"/> samples at the start of the row are margin, and the first
    /// <paramref name="onPage"/> samples lie on the page; where the page ends, its own last sample stands in
    /// for the neighbour it has not got.
    /// </summary>
    internal static void Thirds(ReadOnlySpan<byte> wide, Span<byte> row, int skip, int onPage, int stripes)
    {
        int leftColour = stripes > 0 ? 2 : 0, rightColour = 2 - leftColour;   // red is the third byte of a pixel, blue the first
        int last = Math.Clamp(onPage, 1, wide.Length / 4) - 1;
        for (int x = 0, o = 0, k = skip; o < row.Length; x++, o += 4, k += 3)
        {
            int a = Math.Max(k - 1, 0) * 4, b = k * 4, c = b + 4, d = b + 8, e = Math.Min(k + 3, last) * 4;
            row[o + leftColour] = (byte)((wide[a + leftColour] + wide[b + leftColour] + wide[c + leftColour] + 1) / 3);
            row[o + 1] = (byte)((wide[b + 1] + wide[c + 1] + wide[d + 1] + 1) / 3);
            row[o + rightColour] = (byte)((wide[c + rightColour] + wide[d + rightColour] + wide[e + rightColour] + 1) / 3);
            row[o + 3] = 255;
        }
    }

    // ======================================================================================
    // Input
    // ======================================================================================

    /// <summary>The wheel, from WndProc. <paramref name="at"/> is the pointer in viewport coordinates.</summary>
    private void Wheel(int delta, bool sideways, bool ctrl, bool shift, Point at)
    {
        if (_pages.Count == 0 || _panning) return;   // a drag in progress owns both offsets
        if (sideways) _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset + delta * WheelScrollFactor);
        else if (ctrl) SetZoom(_zoom * Math.Pow(WheelZoomStep, delta / 120.0), at);
        else if (shift) _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset - delta * WheelScrollFactor);
        else _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset - delta * WheelScrollFactor);
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        if (_guide != null && IsOn(_guide, e.OriginalSource as DependencyObject))
        {
            if (e.ClickCount == 1) OpenDefaultApps();
            e.Handled = true;
            return;
        }
        if (e.ClickCount == 2 && !_movedWindow)
        {
            ToggleMaximize();
            e.Handled = true;
            return;
        }
        _movedWindow = false;
        bool onPage = IsOnPage(e.OriginalSource as DependencyObject);
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        if (!onPage || ctrl || _pages.Count == 0)
        {
            if (WindowState == WindowState.Normal)
            {
                double left = Left, top = Top;
                try { DragMove(); } catch (InvalidOperationException) { }
                // The pointer has not moved over the window, so WPF would count the next press as the second
                // click of a double-click, and two quick moves of the window would maximize it.
                // A slip of a pixel or two during a click is not a move.
                _movedWindow = Math.Abs(Left - left) * _dpi >= DoubleClickSlack || Math.Abs(Top - top) * _dpi >= DoubleClickSlack;
            }
            e.Handled = true;
            return;
        }
        _panning = true;
        _panStart = e.GetPosition(this);
        _panH = _scroll.HorizontalOffset;
        _panV = _scroll.VerticalOffset;
        Cursor = Cursors.Hand;
        CaptureMouse();
        e.Handled = true;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_panning) return;
        Point p = e.GetPosition(this);
        _scroll.ScrollToHorizontalOffset(_panH - (p.X - _panStart.X));
        _scroll.ScrollToVerticalOffset(_panV - (p.Y - _panStart.Y));
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_panning) return;
        EndPan();
        e.Handled = true;
    }

    private void EndPan()
    {
        if (!_panning) return;
        _panning = false;
        Cursor = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    private static bool IsOnPage(DependencyObject? d)
    {
        while (d != null)
        {
            if (d is Border b && b.Tag is PageSlot) return true;
            d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    private static bool IsOn(DependencyObject ancestor, DependencyObject? d)
    {
        while (d != null)
        {
            if (ReferenceEquals(d, ancestor)) return true;
            d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        ModifierKeys mods = Keyboard.Modifiers;
        bool ctrl = (mods & ModifierKeys.Control) != 0;
        bool shift = (mods & ModifierKeys.Shift) != 0;
        bool alt = (mods & ModifierKeys.Alt) != 0;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (alt) return;   // leave Alt+F4, Alt+Space, Alt+Tab to Windows
        // A key held down repeats. Esc would restore a maximized window and then close it, and F11 would flicker.
        // WPF's IsRepeat only knows the keys WPF itself saw go down: an Esc that began in the Open dialog
        // arrives here as a first press. The message's own repeat bit knows better.
        bool held = e.IsRepeat || (ComponentDispatcher.CurrentKeyboardMessage.lParam.ToInt64() & 0x40000000) != 0;
        if (held && (key == Key.Escape || key == Key.F11 || (ctrl && (key == Key.W || key == Key.O))))
        {
            e.Handled = true;
            return;
        }
        // While the card of the first launch shows, Enter does what a click on it does, and Esc hides it
        // and leaves the window open.
        if (_guide != null && !ctrl && (key == Key.Enter || key == Key.Escape))
        {
            if (key == Key.Enter && !held) OpenDefaultApps();
            if (key == Key.Escape) HideGuide();
            e.Handled = true;
            return;
        }
        bool handled = true;
        double pageStep = _scroll.ViewportHeight * PageStepFraction;
        if (ctrl)
        {
            switch (key)
            {
                case Key.O: OpenDialog(); break;
                case Key.W: Close(); break;
                case Key.OemPlus: case Key.Add: SetZoom(_zoom * KeyZoomStep, null); break;
                case Key.OemMinus: case Key.Subtract: SetZoom(_zoom / KeyZoomStep, null); break;
                case Key.D0: case Key.NumPad0: ApplyFitWidth(); break;
                case Key.D1: case Key.NumPad1: SetZoom(1.0, null); break;
                case Key.Home: _scroll.ScrollToTop(); break;
                case Key.End: _scroll.ScrollToBottom(); break;
                default: handled = false; break;
            }
        }
        else
        {
            switch (key)
            {
                case Key.Escape:
                    if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal; else Close();
                    break;
                case Key.F11: ToggleMaximize(); break;
                case Key.Down: ScrollBy(0, ArrowScrollStep); break;
                case Key.Up: ScrollBy(0, -ArrowScrollStep); break;
                case Key.PageDown: ScrollBy(0, pageStep); break;
                case Key.PageUp: ScrollBy(0, -pageStep); break;
                case Key.Space: ScrollBy(0, shift ? -pageStep : pageStep); break;
                case Key.Back: ScrollBy(0, -pageStep); break;
                case Key.Home: _scroll.ScrollToTop(); break;
                case Key.End: _scroll.ScrollToBottom(); break;
                case Key.Right: if (HorizontallyScrollable) ScrollBy(ArrowScrollStep, 0); else GoPage(+1); break;
                case Key.Left: if (HorizontallyScrollable) ScrollBy(-ArrowScrollStep, 0); else GoPage(-1); break;
                default: handled = false; break;
            }
        }
        e.Handled = handled;
    }

    // ======================================================================================
    // Transient overlays (page counter / zoom level, scroll position indicator)
    // ======================================================================================

    private void ShowHud(string text)
    {
        _hud.Text = text;
        Show(_hudBox);
        _hudTimer.Stop();
        _hudTimer.Start();
    }

    private void UpdateThumb()
    {
        double ext = _scroll.ExtentHeight;
        double vh = _scroll.ViewportHeight;
        if (vh <= 0 || ext <= vh + 0.5) { _thumb.BeginAnimation(OpacityProperty, null); _thumb.Opacity = 0; return; }
        double track = vh - 4;
        double h = Math.Max(24, track * vh / ext);
        double top = 2 + (track - h) * (_scroll.VerticalOffset / (ext - vh));
        _thumb.Height = h;
        _thumb.Margin = new Thickness(0, top, 2, 0);
    }

    private static void Show(UIElement el)
    {
        el.BeginAnimation(OpacityProperty, null);
        el.Opacity = 1;
    }

    private static void FadeOut(UIElement el)
    {
        el.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(300)) { FillBehavior = FillBehavior.HoldEnd });
    }

    private static T Frozen<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }

    // ======================================================================================
    // Win32
    // ======================================================================================

    private const int MONITOR_DEFAULTTONEAREST = 2;
    private const int ABE_LEFT = 0, ABE_TOP = 1, ABE_RIGHT = 2, ABE_BOTTOM = 3;
    private const uint ABM_GETAUTOHIDEBAREX = 0x0B;
    private const uint SPI_GETFONTSMOOTHING = 0x004A, SPI_GETFONTSMOOTHINGTYPE = 0x200A, SPI_GETFONTSMOOTHINGORIENTATION = 0x2012;
    private const uint FE_FONTSMOOTHINGCLEARTYPE = 2, FE_FONTSMOOTHINGORIENTATIONBGR = 0;
    private const int ENUM_CURRENT_SETTINGS = -1;
    private const uint DMDO_DEFAULT = 0, DMDO_180 = 2;

    private long _barAsked = -10_000;   // see AutoHideEdge
    private RECT _barMonitor;
    private int _barEdge = -1;

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MINMAXINFO { public POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize; }
    [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public int dwFlags; }
    [StructLayout(LayoutKind.Sequential)] private struct APPBARDATA { public int cbSize; public IntPtr hWnd; public uint uCallbackMessage, uEdge; public RECT rc; public IntPtr lParam; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX { public int cbSize; public RECT rcMonitor, rcWork; public int dwFlags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice; }
    // DEVMODEW, of which only the way the display is turned is read
    [StructLayout(LayoutKind.Explicit, Size = 220)] private struct DEVMODE { [FieldOffset(68)] public ushort dmSize; [FieldOffset(84)] public uint dmDisplayOrientation; }

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX lpmi);
    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettings(string device, int mode, ref DEVMODE devMode);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] private static extern bool SystemParametersInfo(uint action, uint param, out uint value, uint winIni);
    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
    [DllImport("shell32.dll")] private static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);
}
