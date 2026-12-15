using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using IOPath = System.IO.Path;

namespace MinimalPdf;

/// <summary>
/// The card in the top left corner of the window that Setup opens at the end of a first install: how to make
/// Minimal PDF the PDF viewer of this PC. Windows lets no program make itself the default, so the card shows
/// the three choices on the page of Windows Settings that a click on it, or Enter, opens.
/// It is part of the empty window, as the hint in the middle is: it has no button, it leaves when a file
/// opens, when Esc is pressed or when Windows reports the choice made, and nothing remembers that it was
/// shown. The window is told to show it by Setup, with --welcome on the command line.
/// It is drawn as a pane of glass: round corners, an outline one device pixel wide, the grey of the window
/// showing through, light type, and a drawing made of the same one-pixel lines.
/// </summary>
internal sealed class DefaultGuide : Border
{
    public const double CardWidth = 256;           // DIPs
    public const double CardMargin = 16;           // DIPs from the window's left and top edges
    private const double Pad = 14;                 // DIPs between the outline and what it holds
    private const double CardRadius = 12;          // DIPs; the shapes inside have smaller corners, as they are smaller
    private const double StageWidth = CardWidth - 2 * Pad;
    private const double StageHeight = 120;
    private const double LoopSeconds = 8;          // the drawing plays its three clicks and starts over
    private const string RegisteredName = "Minimal PDF";   // the value Setup writes under Software\RegisteredApplications

    private static readonly Brush Ink = Frozen(new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x14)));
    private static readonly Brush Quiet = Frozen(new SolidColorBrush(Color.FromRgb(0x5A, 0x5A, 0x5A)));
    private static readonly Brush Faint = Frozen(new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x8A)));
    private static readonly Brush Glass = Frozen(new SolidColorBrush(Color.FromArgb(0x4D, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush Mark = Frozen(new SolidColorBrush(Color.FromArgb(0x59, 0xE4, 0x67, 0x4A)));   // the coral of minimalsoftware.org, a third there
    private static readonly Brush Pick = Frozen(new SolidColorBrush(Color.FromArgb(0x14, 0x14, 0x14, 0x14)));

    private Storyboard _film = new();
    private bool _playing;
    private double _px;                            // one device pixel, in DIPs: the width of every line here

    /// <param name="dpi">Device pixels per DIP on the monitor the window is on.</param>
    public DefaultGuide(double dpi)
    {
        Width = CardWidth;
        Margin = new Thickness(CardMargin, CardMargin, 0, 0);
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Background = Glass;
        BorderBrush = Brushes.Black;
        CornerRadius = new CornerRadius(CardRadius);
        Padding = new Thickness(Pad);
        Cursor = Cursors.Hand;
        SnapsToDevicePixels = true;
        TextElement.SetFontWeight(this, FontWeights.Light);
        Opacity = 0;
        Build(dpi);

        Loaded += (_, _) =>
        {
            BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(250)));
            StartFilm();
        };
        Unloaded += (_, _) => StopFilm();
    }

    /// <summary>On another monitor a device pixel is another size, and every line is drawn again.</summary>
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Build(newDpi.DpiScaleX);
        if (IsLoaded) StartFilm();
    }

    private void Build(double dpi)
    {
        StopFilm();
        _film = new Storyboard { Duration = TimeSpan.FromSeconds(LoopSeconds), RepeatBehavior = RepeatBehavior.Forever };
        _px = 1 / Math.Max(dpi, 0.5);
        BorderThickness = new Thickness(_px);

        var words = new StackPanel();
        words.Children.Add(BuildStage());
        words.Children.Add(new TextBlock
        {
            Text = "Make this your PDF viewer",
            Foreground = Ink,
            FontSize = 15,
            Margin = new Thickness(0, 14, 0, 0),
        });
        // The sentence, with a mark behind its first words. The mark holds the same words, unseen, in the same
        // type, so it is exactly as wide as they are; it reaches 3 DIPs past them on either side.
        var sentence = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        sentence.Children.Add(new Border
        {
            Background = Mark,
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(3, 0, 3, 0),
            Margin = new Thickness(-3, 1, 0, 0),
            Height = 16,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock { Text = Here, Foreground = Brushes.Transparent, FontSize = 12.5 },
        });
        sentence.Children.Add(new TextBlock
        {
            Text = Steps,
            Foreground = Ink,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 18,
        });
        words.Children.Add(sentence);
        words.Children.Add(new TextBlock
        {
            Text = "click or Enter  open it      Esc  hide",
            Foreground = Quiet,
            FontSize = 11.5,
            Margin = new Thickness(0, 8, 0, 0),
        });
        Child = words;
    }

    // ---- what the card says and opens -------------------------------------------------------

    /// <summary>Windows 11 has a page for each program, with one row for .pdf. Windows 10 has a list of file types.</summary>
    private static bool AppPage => Environment.OSVersion.Version.Build >= 22000;

    private const string Here = "Click here";      // the first words of the sentence, which stand on a red mark

    private static string Steps => AppPage
        ? Here + ". On the Windows page that opens, choose .pdf, then Minimal PDF, then Set default."
        : Here + ". On the Windows page that opens, go to Choose default apps by file type, then choose .pdf and Minimal PDF.";

    /// <summary>
    /// The page of Windows Settings where the default is chosen. On Windows 11 it is Minimal PDF's own page there,
    /// https://learn.microsoft.com/windows/apps/develop/launch/launch-default-apps-settings, by the name Setup
    /// registers. A Windows that does not know the name shows the list of all programs.
    /// </summary>
    public static string SettingsUri => AppPage
        ? "ms-settings:defaultapps?registeredAppUser=" + Uri.EscapeDataString(RegisteredName)
        : "ms-settings:defaultapps";

    /// <summary>True when Windows opens .pdf files with this very program.</summary>
    public static bool IsDefault()
    {
        try
        {
            var buffer = new char[1024];
            uint length = (uint)buffer.Length;
            if (AssocQueryStringW(0, AssocStrExecutable, ".pdf", null, buffer, ref length) != 0) return false;
            int end = Array.IndexOf(buffer, '\0');
            string opener = new string(buffer, 0, end < 0 ? buffer.Length : end);
            string? self = Environment.ProcessPath;
            return opener.Length > 0 && self != null &&
                   string.Equals(IOPath.GetFullPath(opener), IOPath.GetFullPath(self), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception) { return false; }
    }

    /// <summary>Fades the card out, then calls <paramref name="gone"/>.</summary>
    public void Leave(Action gone)
    {
        IsHitTestVisible = false;
        StopFilm();
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(200));
        fade.Completed += (_, _) => gone();
        BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Where Windows has its animations turned off, the drawing rests on its last picture.</summary>
    private void StartFilm()
    {
        if (_playing || !SystemParameters.ClientAreaAnimation) return;
        _film.Begin(this, true);
        _playing = true;
    }

    private void StopFilm()
    {
        if (!_playing) return;
        _playing = false;
        _film.Remove(this);
    }

    // ---- the drawing ------------------------------------------------------------------------

    /// <summary>
    /// The three clicks, drawn in lines one device pixel wide: the .pdf row, Minimal PDF in the list that opens,
    /// and Set default. It carries no name or mark of any other program.
    /// </summary>
    private Canvas BuildStage()
    {
        var canvas = new Canvas { Width = StageWidth, Height = StageHeight };

        // The row of the file type, with the program that opens it now.
        Put(canvas, Frame(StageWidth, 30, 6, Ink), 0, 0);
        Put(canvas, Words(".pdf", 12, Ink), 10, 7);
        var other = new Canvas();
        Put(other, Frame(11, 11, 3, Faint), 96, 10);
        Put(other, Rule(44, Faint), 114, 15);
        canvas.Children.Add(other);
        var ours = new Canvas { Opacity = 0 };
        Put(ours, Glyph(), 96, 8);
        Put(ours, Words("Minimal PDF", 12, Ink), 114, 7);
        canvas.Children.Add(ours);
        Put(canvas, Stroke("M0,0 L4,4 L0,8", Faint), 212, 11);

        // The list that the row opens.
        var list = new Canvas { Opacity = 0, RenderTransform = new TranslateTransform(0, -4) };
        Put(list, Frame(StageWidth, 84, 6, Ink), 0, 36);
        Put(list, Frame(11, 11, 3, Faint), 10, 47);
        Put(list, Rule(44, Faint), 28, 52);
        var pick = new Border { Width = StageWidth - 8, Height = 24, CornerRadius = new CornerRadius(4), Background = Pick, Opacity = 0 };
        Put(list, pick, 4, 62);
        Put(list, Glyph(), 10, 67);
        Put(list, Words("Minimal PDF", 12, Ink), 28, 66);
        Path check = Stroke("M0,4 L3.2,7.2 L9,0.5", Ink);
        check.Opacity = 0;
        Put(list, check, 204, 70);
        Put(list, Pill(Brushes.Transparent, Ink), 150, 92);
        Border pressed = Pill(Ink, Brushes.White);
        pressed.Opacity = 0;
        Put(list, pressed, 150, 92);
        canvas.Children.Add(list);

        // The three places the pointer clicks, and the ring each click leaves.
        Point onRow = new(180, 16), onName = new(130, 75), onPill = new(208, 106), rest = new(150, 84);
        Ellipse ring1 = Ring(canvas, onRow), ring2 = Ring(canvas, onName), ring3 = Ring(canvas, onPill);
        var pointer = new Path
        {
            Data = Geometry.Parse("M0,0 L0,14 L3.4,10.9 L5.7,16 L7.9,15 L5.6,10 L10,10 Z"),
            Fill = Ink,
            Stroke = Brushes.White,
            StrokeThickness = 1,
            StrokeLineJoin = PenLineJoin.Round,
            RenderTransform = new TranslateTransform(rest.X, rest.Y),
            Opacity = 0,
        };
        canvas.Children.Add(pointer);

        // The film: seconds and values, in pairs. A value held is written twice.
        Play(pointer, Fade, false, 0, 0, 0.3, 0, 0.5, 1, 4.3, 1, 4.6, 0, LoopSeconds, 0);
        Play(pointer, MoveX, true,
             0, rest.X, 0.5, rest.X, 1.2, onRow.X, 1.9, onRow.X, 2.5, onName.X, 3.1, onName.X, 3.6, onPill.X, LoopSeconds, onPill.X);
        Play(pointer, MoveY, true,
             0, rest.Y, 0.5, rest.Y, 1.2, onRow.Y, 1.9, onRow.Y, 2.5, onName.Y, 3.1, onName.Y, 3.6, onPill.Y, LoopSeconds, onPill.Y);
        Click(ring1, 1.25);
        Click(ring2, 2.55);
        Click(ring3, 3.65);
        Play(list, Fade, false, 0, 0, 1.4, 0, 1.6, 1, 4.0, 1, 4.25, 0, LoopSeconds, 0);
        Play(list, MoveY, true, 0, -4, 1.4, -4, 1.6, 0, LoopSeconds, 0);
        Play(pick, Fade, false, 0, 0, 2.55, 0, 2.7, 1, 5.0, 1, 5.01, 0, LoopSeconds, 0);
        Play(check, Fade, false, 0, 0, 2.7, 0, 2.85, 1, 5.0, 1, 5.01, 0, LoopSeconds, 0);
        Play(pressed, Fade, false, 0, 0, 3.65, 0, 3.7, 1, 3.9, 1, 4.0, 0, LoopSeconds, 0);
        Play(other, Fade, false, 0, 1, 4.1, 1, 4.35, 0, 7.4, 0, 7.8, 1, LoopSeconds, 1);
        Play(ours, Fade, false, 0, 0, 4.1, 0, 4.35, 1, 7.4, 1, 7.8, 0, LoopSeconds, 0);

        // The picture the drawing rests on where it does not play: the row, with the choice made.
        if (!SystemParameters.ClientAreaAnimation) { other.Opacity = 0; ours.Opacity = 1; }
        return canvas;
    }

    private static void Put(Canvas on, UIElement what, double left, double top)
    {
        Canvas.SetLeft(what, left);
        Canvas.SetTop(what, top);
        on.Children.Add(what);
    }

    /// <summary>An empty rectangle with round corners and an outline one device pixel wide.</summary>
    private Border Frame(double width, double height, double radius, Brush line) => new()
    {
        Width = width,
        Height = height,
        CornerRadius = new CornerRadius(radius),
        BorderBrush = line,
        BorderThickness = new Thickness(_px),
        SnapsToDevicePixels = true,
    };

    /// <summary>A level line one device pixel high.</summary>
    private Border Rule(double width, Brush line) =>
        new() { Width = width, Height = _px, Background = line, SnapsToDevicePixels = true };

    private static TextBlock Words(string text, double size, Brush brush) =>
        new() { Text = text, FontSize = size, Foreground = brush };

    /// <summary>The words Set default in their box, as Windows shows them, outlined or filled.</summary>
    private Border Pill(Brush fill, Brush ink)
    {
        Border box = Frame(68, 20, 5, Ink);
        box.Background = fill;
        box.Child = new TextBlock
        {
            Text = "Set default",
            Foreground = ink,
            FontSize = 10.5,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        return box;
    }

    private static Path Stroke(string figure, Brush brush) => new()
    {
        Data = Geometry.Parse(figure),
        Stroke = brush,
        StrokeThickness = 1,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round,
    };

    /// <summary>The page with the folded corner of app.ico, 14 DIPs high, in outline.</summary>
    private static Path Glyph() => new()
    {
        Data = Geometry.Parse("M7,3 L19,3 L25,9 L25,29 L7,29 Z M19,3 L19,9 L25,9"),
        Width = 14,
        Height = 14,
        Stretch = Stretch.Uniform,
        Stroke = Ink,
        StrokeThickness = 1,
        StrokeLineJoin = PenLineJoin.Round,
    };

    private static Ellipse Ring(Canvas on, Point at)
    {
        var ring = new Ellipse
        {
            Width = 20,
            Height = 20,
            Stroke = Ink,
            StrokeThickness = 1,
            Opacity = 0,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new ScaleTransform(0.3, 0.3),
        };
        Put(on, ring, at.X - 10, at.Y - 10);
        return ring;
    }

    private void Click(Ellipse ring, double at)
    {
        Play(ring, Fade, false, 0, 0, at, 0, at + 0.01, 0.6, at + 0.35, 0, LoopSeconds, 0);
        Play(ring, GrowX, false, 0, 0.3, at, 0.3, at + 0.35, 1, LoopSeconds, 1);
        Play(ring, GrowY, false, 0, 0.3, at, 0.3, at + 0.35, 1, LoopSeconds, 1);
    }

    // What the film moves, each a path of its own from the shape to the number.
    private static PropertyPath Fade => new(OpacityProperty);
    private static PropertyPath MoveX => new("(0).(1)", RenderTransformProperty, TranslateTransform.XProperty);
    private static PropertyPath MoveY => new("(0).(1)", RenderTransformProperty, TranslateTransform.YProperty);
    private static PropertyPath GrowX => new("(0).(1)", RenderTransformProperty, ScaleTransform.ScaleXProperty);
    private static PropertyPath GrowY => new("(0).(1)", RenderTransformProperty, ScaleTransform.ScaleYProperty);

    /// <summary>
    /// Adds one track to the film: <paramref name="secondsAndValues"/> in pairs, joined by straight lines, or by
    /// lines that start and stop gently where <paramref name="glide"/> is set.
    /// </summary>
    private void Play(DependencyObject target, PropertyPath property, bool glide, params double[] secondsAndValues)
    {
        var track = new DoubleAnimationUsingKeyFrames { Duration = _film.Duration };
        for (int i = 0; i + 1 < secondsAndValues.Length; i += 2)
        {
            KeyTime at = KeyTime.FromTimeSpan(TimeSpan.FromSeconds(secondsAndValues[i]));
            double value = secondsAndValues[i + 1];
            track.KeyFrames.Add(glide
                ? new SplineDoubleKeyFrame(value, at, new KeySpline(0.3, 0, 0.2, 1))
                : new LinearDoubleKeyFrame(value, at));
        }
        Storyboard.SetTarget(track, target);
        Storyboard.SetTargetProperty(track, property);
        _film.Children.Add(track);
    }

    private static T Frozen<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }

    private const int AssocStrExecutable = 2;   // ASSOCSTR_EXECUTABLE: the program a file type opens with

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int AssocQueryStringW(int flags, int str, string assoc, string? extra, [Out] char[] result, ref uint length);
}
