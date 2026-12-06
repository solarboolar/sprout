using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Sprout.Core.Moods;

namespace Sprout.App.Report;

/// <summary>
/// One day of the timeline as a strip: midnight on the left, the next midnight on the
/// right, a coloured stretch for every run of a mood. Where nothing was recorded the track
/// shows through. Resting the mouse on a stretch says what it is and how long it lasted;
/// the row's text beside the strip says the same in words, so colour is never the only cue.
/// </summary>
/// <remarks>
/// Drawn by hand rather than built from one element per stretch: a week can hold hundreds
/// of runs, and seven strips of rectangles would cost far more than seven drawings.
/// </remarks>
internal sealed class MoodStrip : FrameworkElement
{
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(IReadOnlyList<TimelineSegment>), typeof(MoodStrip),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty NowAtProperty = DependencyProperty.Register(
        nameof(NowAt), typeof(double?), typeof(MoodStrip),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty = RegisterBrush(nameof(TrackBrush));
    public static readonly DependencyProperty NowBrushProperty = RegisterBrush(nameof(NowBrush));
    public static readonly DependencyProperty ThrivingBrushProperty = RegisterBrush(nameof(ThrivingBrush));
    public static readonly DependencyProperty WiltedBrushProperty = RegisterBrush(nameof(WiltedBrush));
    public static readonly DependencyProperty ScorchedBrushProperty = RegisterBrush(nameof(ScorchedBrush));
    public static readonly DependencyProperty DrowsyBrushProperty = RegisterBrush(nameof(DrowsyBrush));
    public static readonly DependencyProperty RootBoundBrushProperty = RegisterBrush(nameof(RootBoundBrush));

    /// <summary>A problem that lasted a minute or two must still be visible in a whole day.</summary>
    private const double MinProblemWidth = 2;

    /// <summary>The "now" marker pokes out of the strip by this much, above and below.</summary>
    private const double NowOverhang = 3;

    private readonly ToolTip _tip = new();
    private TimelineSegment? _under;

    public MoodStrip()
    {
        ToolTip = _tip;
        ToolTipService.SetInitialShowDelay(this, 150);
        ToolTipService.SetBetweenShowDelay(this, 0);
        ToolTipService.SetShowDuration(this, 30000);
    }

    public IReadOnlyList<TimelineSegment>? Segments
    {
        get => (IReadOnlyList<TimelineSegment>?)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    /// <summary>Today only: how far through the day it is (0 to 1).</summary>
    public double? NowAt
    {
        get => (double?)GetValue(NowAtProperty);
        set => SetValue(NowAtProperty, value);
    }

    public Brush? TrackBrush { get => (Brush?)GetValue(TrackBrushProperty); set => SetValue(TrackBrushProperty, value); }

    public Brush? NowBrush { get => (Brush?)GetValue(NowBrushProperty); set => SetValue(NowBrushProperty, value); }

    public Brush? ThrivingBrush { get => (Brush?)GetValue(ThrivingBrushProperty); set => SetValue(ThrivingBrushProperty, value); }

    public Brush? WiltedBrush { get => (Brush?)GetValue(WiltedBrushProperty); set => SetValue(WiltedBrushProperty, value); }

    public Brush? ScorchedBrush { get => (Brush?)GetValue(ScorchedBrushProperty); set => SetValue(ScorchedBrushProperty, value); }

    public Brush? DrowsyBrush { get => (Brush?)GetValue(DrowsyBrushProperty); set => SetValue(DrowsyBrushProperty, value); }

    public Brush? RootBoundBrush { get => (Brush?)GetValue(RootBoundBrushProperty); set => SetValue(RootBoundBrushProperty, value); }

    /// <summary>Where a stretch is drawn, in the strip's own units. Shared by drawing and by the mouse.</summary>
    internal static (double Left, double Width) Place(TimelineSegment segment, double stripWidth)
    {
        var left = Math.Clamp(segment.From, 0, 1) * stripWidth;
        var width = (Math.Clamp(segment.To, 0, 1) * stripWidth) - left;
        if (segment.Mood != Mood.Thriving && width < MinProblemWidth)
        {
            width = MinProblemWidth;
            left = Math.Min(left, Math.Max(0, stripWidth - width));
        }

        return (left, Math.Max(0, width));
    }

    /// <summary>
    /// The stretch at a horizontal position, or null where nothing was recorded. A short
    /// problem is drawn over the fine stretch beside it, so it also wins here.
    /// </summary>
    internal static TimelineSegment? SegmentAt(IReadOnlyList<TimelineSegment>? segments, double x, double stripWidth)
    {
        if (segments is null || stripWidth <= 0)
        {
            return null;
        }

        TimelineSegment? found = null;
        foreach (var segment in segments)
        {
            var (left, width) = Place(segment, stripWidth);
            if (x >= left && x < left + width && (found is null || segment.Mood != Mood.Thriving))
            {
                found = segment;
            }
        }

        return found;
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var width = ActualWidth;
        var height = ActualHeight - (2 * NowOverhang);
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var strip = new Rect(0, NowOverhang, width, height);
        var corners = new RectangleGeometry(strip, 3, 3);

        // Transparent across the whole element, so the mouse is felt above and below too.
        drawing.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, ActualHeight));
        drawing.DrawGeometry(TrackBrush, null, corners);

        if (NowAt is { } now && now < 1)
        {
            // The rest of today hasn't happened: a fainter track than "not recorded".
            var future = new Rect(now * width, NowOverhang, width - (now * width), height);
            drawing.PushClip(corners);
            drawing.PushOpacity(0.55);
            drawing.DrawRectangle(Background(), null, future);
            drawing.Pop();
            drawing.Pop();
        }

        drawing.PushClip(corners);
        if (Segments is { } segments)
        {
            // Fine stretches first, so that a two-pixel problem is never painted over.
            foreach (var problems in new[] { false, true })
            {
                foreach (var segment in segments)
                {
                    if ((segment.Mood != Mood.Thriving) != problems)
                    {
                        continue;
                    }

                    var (left, segmentWidth) = Place(segment, width);
                    if (segmentWidth <= 0)
                    {
                        continue;
                    }

                    // A hairline of track between neighbours keeps two runs from reading as one.
                    var gap = segmentWidth >= 4 ? 1 : 0;
                    drawing.DrawRectangle(BrushFor(segment.Mood), null, new Rect(left, NowOverhang, segmentWidth - gap, height));
                }
            }
        }

        drawing.Pop();

        if (NowAt is { } at && NowBrush is { } nowBrush)
        {
            var x = Math.Clamp(Math.Round(at * width), 1, width - 1);
            drawing.DrawRectangle(nowBrush, null, new Rect(x - 1, 0, 2, ActualHeight));
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var segment = SegmentAt(Segments, e.GetPosition(this).X, ActualWidth);
        if (!ReferenceEquals(segment, _under) || _tip.Content is null)
        {
            _under = segment;
            _tip.Content = segment?.Tip ?? "Not recorded";
        }
    }

    private static DependencyProperty RegisterBrush(string name) => DependencyProperty.Register(
        name, typeof(Brush), typeof(MoodStrip),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private Brush? BrushFor(Mood mood) => mood switch
    {
        Mood.Wilted => WiltedBrush,
        Mood.Scorched => ScorchedBrush,
        Mood.Drowsy => DrowsyBrush,
        Mood.RootBound => RootBoundBrush,
        _ => ThrivingBrush,
    };

    /// <summary>What is behind the strip, to fade the part of today that hasn't happened.</summary>
    private Brush? Background() => TryFindResource("CardBrush") as Brush;
}

/// <summary>The hours under the timeline: 00, 06, 12, 18 and 24, lined up with the strips above.</summary>
internal sealed class HourAxis : FrameworkElement
{
    public static readonly DependencyProperty ForegroundProperty = DependencyProperty.Register(
        nameof(Foreground), typeof(Brush), typeof(HourAxis),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Typeface Face = new("Segoe UI");

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width, 18);

    protected override void OnRender(DrawingContext drawing)
    {
        var width = ActualWidth;
        if (width <= 0)
        {
            return;
        }

        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        for (var hour = 0; hour <= 24; hour += 6)
        {
            var text = new FormattedText(
                hour.ToString("00", CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                Face,
                11,
                Foreground,
                pixelsPerDip);

            // The first and last label stay inside the strip's ends; the others are centred on their hour.
            var x = width * hour / 24.0;
            var left = hour == 0 ? 0 : hour == 24 ? width - text.Width : x - (text.Width / 2);
            drawing.DrawRectangle(Foreground, null, new Rect(Math.Clamp(Math.Round(x), 0, width - 1), 0, 1, 3));
            drawing.DrawText(text, new Point(left, 4));
        }
    }
}
