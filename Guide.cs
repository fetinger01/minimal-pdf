using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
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
/// </summary>
internal sealed class DefaultGuide : Border
{
    public const double CardWidth = 280;           // DIPs
    public const double CardMargin = 16;           // DIPs from the window's left and top edges
    private const double StageWidth = 260;
    private const double StageHeight = 150;
    private const double LoopSeconds = 8;          // the drawing plays its three clicks and starts over
    private const string RegisteredName = "Minimal PDF";   // the value Setup writes under Software\RegisteredApplications

    private static readonly Brush Ink = Frozen(new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)));
    private static readonly Brush Body = Frozen(new SolidColorBrush(Color.FromRgb(0x5A, 0x5A, 0x5A)));
    private static readonly Brush Foot = Frozen(new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x8A)));
    private static readonly Brush StageBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xED, 0xED, 0xED)));
    private static readonly Brush TileBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xC6, 0xC6, 0xC6)));
    private static readonly Brush BarBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xDA, 0xDA, 0xDA)));
    private static readonly Brush PickBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xEF, 0xEF, 0xEF)));
    private static readonly Brush ChevronBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0x9A)));
    private static readonly Brush PaperBrush = Frozen(new SolidColorBrush(Color.FromRgb(0xFA, 0xFA, 0xFA)));

    private readonly Storyboard _film = new() { Duration = TimeSpan.FromSeconds(LoopSeconds), RepeatBehavior = RepeatBehavior.Forever };
    private bool _playing;

    public DefaultGuide()
    {
        Width = CardWidth;
        Margin = new Thickness(CardMargin, CardMargin, 0, 0);
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Background = Brushes.White;
        CornerRadius = new CornerRadius(12);
        Padding = new Thickness(10, 10, 10, 12);
        Cursor = Cursors.Hand;
        SnapsToDevicePixels = true;
        Opacity = 0;

        var words = new StackPanel();
        words.Children.Add(BuildStage());
        words.Children.Add(new TextBlock
        {
            Text = "Make this your PDF viewer",
            Foreground = Ink,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(4, 12, 4, 0),
        });
        words.Children.Add(new TextBlock
        {
            Text = Steps,
            Foreground = Body,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 18,
            Margin = new Thickness(4, 4, 4, 0),
        });
        words.Children.Add(new TextBlock
        {
            Text = "click or Enter  open it      Esc  hide",
            Foreground = Foot,
            FontSize = 11.5,
            Margin = new Thickness(4, 8, 4, 0),
        });
        Child = words;

        Loaded += (_, _) =>
        {
            BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(250)));
            // Where Windows has its animations turned off, the drawing rests on its last picture.
            if (SystemParameters.ClientAreaAnimation) { _film.Begin(this, true); _playing = true; }
        };
        Unloaded += (_, _) => StopFilm();
    }

    // ---- what the card says and opens -------------------------------------------------------

    /// <summary>Windows 11 has a page for each program, with one row for .pdf. Windows 10 has a list of file types.</summary>
    private static bool AppPage => Environment.OSVersion.Version.Build >= 22000;

    private static string Steps => AppPage
        ? "Click this card. On the Windows page that opens, choose .pdf, then Minimal PDF, then Set default."
        : "Click this card. On the Windows page that opens, go to Choose default apps by file type, then choose .pdf and Minimal PDF.";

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

    private void StopFilm()
    {
        if (!_playing) return;
        _playing = false;
        _film.Remove(this);
    }

    // ---- the drawing ------------------------------------------------------------------------

    /// <summary>
    /// The three clicks, drawn: the .pdf row, Minimal PDF in the list that opens, and Set default. Everything is
    /// plain shapes in the greys of the window, with no name or mark of any other program.
    /// </summary>
    private Border BuildStage()
    {
        var canvas = new Canvas { Width = StageWidth, Height = StageHeight };

        // The row of the file type, with the program that opens it now.
        Put(canvas, Box(236, 34, 6, Brushes.White), 12, 12);
        Put(canvas, Words(".pdf", 12, Ink, FontWeights.SemiBold), 24, 21);
        var other = new Canvas();
        Put(other, Box(14, 14, 3, TileBrush), 110, 22);
        Put(other, Box(48, 6, 3, BarBrush), 130, 26);
        canvas.Children.Add(other);
        var ours = new Canvas { Opacity = 0 };
        Put(ours, Glyph(), 110, 22);
        Put(ours, Words("Minimal PDF", 12, Ink, FontWeights.Normal), 130, 21);
        canvas.Children.Add(ours);
        Put(canvas, Stroke("M0,0 L4,4 L0,8", ChevronBrush, 1.25), 230, 25);

        // The list that the row opens.
        var slide = new TranslateTransform(0, -4);
        var list = new Canvas { Opacity = 0, RenderTransform = slide };
        Put(list, Box(236, 88, 6, Brushes.White), 12, 52);
        Put(list, Box(14, 14, 3, TileBrush), 24, 62);
        Put(list, Box(48, 6, 3, BarBrush), 44, 66);
        Rectangle pick = Box(228, 26, 4, PickBrush);
        pick.Opacity = 0;
        Put(list, pick, 16, 82);
        Put(list, Glyph(), 24, 88);
        Put(list, Words("Minimal PDF", 12, Ink, FontWeights.Normal), 44, 87);
        Path check = Stroke("M0,4 L3.2,7.2 L9,0.5", Ink, 1.5);
        check.Opacity = 0;
        Put(list, check, 222, 91);
        var pill = new Border
        {
            Width = 70,
            Height = 20,
            CornerRadius = new CornerRadius(5),
            Background = Ink,
            Child = new TextBlock
            {
                Text = "Set default",
                Foreground = Brushes.White,
                FontSize = 10.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        Put(list, pill, 170, 114);
        canvas.Children.Add(list);

        // The three places the pointer clicks, and the ring each click leaves.
        Point onRow = new(196, 31), onName = new(150, 96), onPill = new(229, 128), rest = new(150, 132);
        Ellipse ring1 = Ring(canvas, onRow), ring2 = Ring(canvas, onName), ring3 = Ring(canvas, onPill);
        var move = new TranslateTransform(rest.X, rest.Y);
        var pointer = new Path
        {
            Data = Geometry.Parse("M0,0 L0,14 L3.4,10.9 L5.7,16 L7.9,15 L5.6,10 L10,10 Z"),
            Fill = Ink,
            Stroke = Brushes.White,
            StrokeThickness = 1,
            StrokeLineJoin = PenLineJoin.Round,
            RenderTransform = move,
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
        Play(pill, Fade, false, 0, 1, 3.65, 1, 3.75, 0.55, 3.9, 1, LoopSeconds, 1);
        Play(other, Fade, false, 0, 1, 4.1, 1, 4.35, 0, 7.4, 0, 7.8, 1, LoopSeconds, 1);
        Play(ours, Fade, false, 0, 0, 4.1, 0, 4.35, 1, 7.4, 1, 7.8, 0, LoopSeconds, 0);

        // The picture the drawing rests on where it does not play: the row, with the choice made.
        if (!SystemParameters.ClientAreaAnimation) { other.Opacity = 0; ours.Opacity = 1; }

        return new Border
        {
            Width = StageWidth,
            Height = StageHeight,
            Background = StageBrush,
            CornerRadius = new CornerRadius(6),
            Clip = new RectangleGeometry(new Rect(0, 0, StageWidth, StageHeight), 6, 6),
            Child = canvas,
        };
    }

    private static void Put(Canvas on, UIElement what, double left, double top)
    {
        Canvas.SetLeft(what, left);
        Canvas.SetTop(what, top);
        on.Children.Add(what);
    }

    private static Rectangle Box(double width, double height, double radius, Brush fill) =>
        new() { Width = width, Height = height, RadiusX = radius, RadiusY = radius, Fill = fill };

    private static TextBlock Words(string text, double size, Brush brush, FontWeight weight) =>
        new() { Text = text, FontSize = size, Foreground = brush, FontWeight = weight };

    private static Path Stroke(string figure, Brush brush, double thickness) => new()
    {
        Data = Geometry.Parse(figure),
        Stroke = brush,
        StrokeThickness = thickness,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
        StrokeLineJoin = PenLineJoin.Round,
    };

    /// <summary>The page with the folded corner of app.ico, 14 DIPs high.</summary>
    private static Path Glyph() => new()
    {
        Data = Geometry.Parse("M7,3 L19,3 L25,9 L25,29 L7,29 Z M19,3 L19,9 L25,9"),
        Width = 14,
        Height = 14,
        Stretch = Stretch.Uniform,
        Fill = PaperBrush,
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
            StrokeThickness = 1.25,
            Opacity = 0,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new ScaleTransform(0.3, 0.3),
        };
        Put(on, ring, at.X - 10, at.Y - 10);
        return ring;
    }

    private void Click(Ellipse ring, double at)
    {
        Play(ring, Fade, false, 0, 0, at, 0, at + 0.01, 0.5, at + 0.35, 0, LoopSeconds, 0);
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
