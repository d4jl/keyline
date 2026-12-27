using System.Collections.Specialized;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace AutoClicker.App.Controls;

/// <summary>
/// Lightweight CPS sparkline: last <see cref="MaxSamples"/> samples, accent line with a soft fill,
/// hairline baseline grid and a dot on the latest sample. Draws an empty state when there are fewer than two samples.
/// </summary>
public sealed class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IEnumerable<double>), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnValuesChanged));

    public static readonly DependencyProperty AccentBrushProperty = DependencyProperty.Register(
        nameof(AccentBrush), typeof(Brush), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(
        nameof(GridBrush), typeof(Brush), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty EmptyTextBrushProperty = DependencyProperty.Register(
        nameof(EmptyTextBrush), typeof(Brush), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty EmptyTextProperty = DependencyProperty.Register(
        nameof(EmptyText), typeof(string), typeof(Sparkline),
        new FrameworkPropertyMetadata("No samples yet", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TextFontFamilyProperty = DependencyProperty.Register(
        nameof(TextFontFamily), typeof(FontFamily), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MaxSamplesProperty = DependencyProperty.Register(
        nameof(MaxSamples), typeof(int), typeof(Sparkline),
        new FrameworkPropertyMetadata(60, FrameworkPropertyMetadataOptions.AffectsRender));

    private INotifyCollectionChanged? _observed;

    public IEnumerable<double>? Values
    {
        get => (IEnumerable<double>?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public Brush? AccentBrush
    {
        get => (Brush?)GetValue(AccentBrushProperty);
        set => SetValue(AccentBrushProperty, value);
    }

    public Brush? GridBrush
    {
        get => (Brush?)GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    public Brush? EmptyTextBrush
    {
        get => (Brush?)GetValue(EmptyTextBrushProperty);
        set => SetValue(EmptyTextBrushProperty, value);
    }

    public string EmptyText
    {
        get => (string)GetValue(EmptyTextProperty);
        set => SetValue(EmptyTextProperty, value);
    }

    public FontFamily? TextFontFamily
    {
        get => (FontFamily?)GetValue(TextFontFamilyProperty);
        set => SetValue(TextFontFamilyProperty, value);
    }

    public int MaxSamples
    {
        get => (int)GetValue(MaxSamplesProperty);
        set => SetValue(MaxSamplesProperty, value);
    }

    private static void OnValuesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var sparkline = (Sparkline)d;
        if (sparkline._observed is not null)
        {
            sparkline._observed.CollectionChanged -= sparkline.OnCollectionChanged;
            sparkline._observed = null;
        }

        if (e.NewValue is INotifyCollectionChanged notify)
        {
            sparkline._observed = notify;
            notify.CollectionChanged += sparkline.OnCollectionChanged;
        }
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => InvalidateVisual();

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var grid = GridBrush;
        if (grid is not null)
        {
            var gridPen = new Pen(grid, 1.0);
            for (var i = 1; i <= 3; i++)
            {
                var y = Math.Round(height * i / 4.0) + 0.5;
                drawingContext.DrawLine(gridPen, new Point(0, y), new Point(width, y));
            }

            drawingContext.DrawLine(gridPen, new Point(0, height - 0.5), new Point(width, height - 0.5));
        }

        var series = new List<double>();
        if (Values is not null)
        {
            foreach (var value in Values)
            {
                if (!double.IsNaN(value) && !double.IsInfinity(value))
                {
                    series.Add(Math.Max(0.0, value));
                }
            }
        }

        var accent = AccentBrush;
        if (series.Count < 2 || accent is null)
        {
            DrawEmptyText(drawingContext, width, height);
            return;
        }

        var maxSamples = Math.Max(2, MaxSamples);
        if (series.Count > maxSamples)
        {
            series.RemoveRange(0, series.Count - maxSamples);
        }

        const double topPadding = 5.0;
        const double bottomPadding = 3.0;
        var plotHeight = Math.Max(1.0, height - topPadding - bottomPadding);
        var maxValue = Math.Max(1.0, series.Max());
        var step = width / (maxSamples - 1);

        var points = new List<Point>(series.Count);
        for (var i = 0; i < series.Count; i++)
        {
            var x = i * step;
            var y = height - bottomPadding - series[i] / maxValue * plotHeight;
            points.Add(new Point(x, y));
        }

        // Soft accent area fill under the line.
        var fillBrush = CreateFillBrush(accent);
        if (fillBrush is not null)
        {
            var area = new StreamGeometry();
            using (var context = area.Open())
            {
                context.BeginFigure(new Point(points[0].X, height - 1.0), true, true);
                foreach (var point in points)
                {
                    context.LineTo(point, true, false);
                }

                context.LineTo(new Point(points[^1].X, height - 1.0), true, false);
            }

            area.Freeze();
            drawingContext.DrawGeometry(fillBrush, null, area);
        }

        // Accent line.
        var line = new StreamGeometry();
        using (var context = line.Open())
        {
            context.BeginFigure(points[0], false, false);
            for (var i = 1; i < points.Count; i++)
            {
                context.LineTo(points[i], true, true);
            }
        }

        line.Freeze();
        var linePen = new Pen(accent, 1.75)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        drawingContext.DrawGeometry(null, linePen, line);

        // Latest sample dot.
        var last = points[^1];
        drawingContext.DrawEllipse(accent, null, last, 2.6, 2.6);
    }

    private void DrawEmptyText(DrawingContext drawingContext, double width, double height)
    {
        var brush = EmptyTextBrush;
        var text = EmptyText;
        if (brush is null || string.IsNullOrEmpty(text))
        {
            return;
        }

        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var family = TextFontFamily ?? new FontFamily("Segoe UI");
        var typeface = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 10.5, brush, pixelsPerDip);
        drawingContext.DrawText(formatted, new Point(Math.Max(0, (width - formatted.Width) / 2.0), Math.Max(0, (height - formatted.Height) / 2.0)));
    }

    private static Brush? CreateFillBrush(Brush accent)
    {
        if (accent is SolidColorBrush solid)
        {
            var color = solid.Color;
            var fill = new SolidColorBrush(Color.FromArgb(0x30, color.R, color.G, color.B));
            fill.Freeze();
            return fill;
        }

        return null;
    }
}
