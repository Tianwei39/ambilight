using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace AmbilightControl.Controls;

/// <summary>可变段数频谱条 + 峰值保持 + 总电平表 + 节拍指示；横轴显示当前频率范围。</summary>
public sealed class SpectrumControl : FrameworkElement
{
    private static readonly Brush BackdropBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x08, 0x0B, 0x10)));
    private static readonly Pen BackdropPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF))), 1));
    private static readonly Pen GridPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF))), 1));
    private static readonly Brush TrackBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush LabelBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x80, 0x9A, 0xA7, 0xB8)));
    private static readonly Brush PeakBrush = Freeze(new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush BeatOnBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x9F)));
    private static readonly Brush BeatOffBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x40, 0x9A, 0xA7, 0xB8)));
    private static readonly LinearGradientBrush LevelBrush = CreateLevelBrush();

    private float[] _peaks = Array.Empty<float>();

    public static readonly DependencyProperty SpectrumProperty = DependencyProperty.Register(
        nameof(Spectrum),
        typeof(float[]),
        typeof(SpectrumControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
        nameof(Level),
        typeof(double),
        typeof(SpectrumControl),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BeatActiveProperty = DependencyProperty.Register(
        nameof(BeatActive),
        typeof(bool),
        typeof(SpectrumControl),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FftSizeProperty = DependencyProperty.Register(
        nameof(FftSize),
        typeof(int),
        typeof(SpectrumControl),
        new FrameworkPropertyMetadata(2048, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BandCountProperty = DependencyProperty.Register(
        nameof(BandCount),
        typeof(int),
        typeof(SpectrumControl),
        new FrameworkPropertyMetadata(32, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MinFrequencyProperty = DependencyProperty.Register(
        nameof(MinFrequency),
        typeof(double),
        typeof(SpectrumControl),
        new FrameworkPropertyMetadata(40.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MaxFrequencyProperty = DependencyProperty.Register(
        nameof(MaxFrequency),
        typeof(double),
        typeof(SpectrumControl),
        new FrameworkPropertyMetadata(16000.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BinWidthProperty = DependencyProperty.Register(
        nameof(BinWidth),
        typeof(double),
        typeof(SpectrumControl),
        new FrameworkPropertyMetadata(23.4, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ScaleTextProperty = DependencyProperty.Register(
        nameof(ScaleText),
        typeof(string),
        typeof(SpectrumControl),
        new FrameworkPropertyMetadata("LOG", FrameworkPropertyMetadataOptions.AffectsRender));

    public float[]? Spectrum
    {
        get => (float[]?)GetValue(SpectrumProperty);
        set => SetValue(SpectrumProperty, value);
    }

    public double Level
    {
        get => (double)GetValue(LevelProperty);
        set => SetValue(LevelProperty, value);
    }

    public bool BeatActive
    {
        get => (bool)GetValue(BeatActiveProperty);
        set => SetValue(BeatActiveProperty, value);
    }

    public int FftSize
    {
        get => (int)GetValue(FftSizeProperty);
        set => SetValue(FftSizeProperty, value);
    }

    public int BandCount
    {
        get => (int)GetValue(BandCountProperty);
        set => SetValue(BandCountProperty, value);
    }

    public double MinFrequency
    {
        get => (double)GetValue(MinFrequencyProperty);
        set => SetValue(MinFrequencyProperty, value);
    }

    public double MaxFrequency
    {
        get => (double)GetValue(MaxFrequencyProperty);
        set => SetValue(MaxFrequencyProperty, value);
    }

    public double BinWidth
    {
        get => (double)GetValue(BinWidthProperty);
        set => SetValue(BinWidthProperty, value);
    }

    public string ScaleText
    {
        get => (string)GetValue(ScaleTextProperty);
        set => SetValue(ScaleTextProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (width < 80 || height < 80)
        {
            return;
        }

        drawingContext.DrawRoundedRectangle(BackdropBrush, BackdropPen, new Rect(0, 0, width, height), 16, 16);

        const double padding = 24.0;
        const double topLabel = 26.0;
        const double bottomMeter = 42.0;
        var barsArea = new Rect(
            padding,
            padding + topLabel,
            Math.Max(1, width - (padding * 2)),
            Math.Max(1, height - (padding * 2) - topLabel - bottomMeter));

        string header = $"{BandCount}-BAND SPECTRUM · {FftSize} FFT · {BinWidth:0.#} Hz/bin · {ScaleText}";
        drawingContext.DrawText(MakeText(header, 10.5, LabelBrush), new Point(padding, padding));

        for (int line = 1; line < 4; line++)
        {
            double y = barsArea.Top + (barsArea.Height * line / 4.0);
            drawingContext.DrawLine(GridPen, new Point(barsArea.Left, y), new Point(barsArea.Right, y));
        }

        float[]? spectrum = Spectrum;
        int count = Math.Max(1, BandCount);
        if (_peaks.Length != count)
        {
            _peaks = new float[count];
        }

        double gap = count <= 32 ? 3.0 : 2.0;
        double barWidth = Math.Max(1.5, (barsArea.Width - (gap * (count - 1))) / count);

        for (int i = 0; i < count; i++)
        {
            double value = spectrum is not null && spectrum.Length > i ? Math.Clamp(spectrum[i], 0.0, 1.0) : 0.0;
            double barHeight = Math.Max(3.0, barsArea.Height * value);
            double x = barsArea.Left + (i * (barWidth + gap));
            double y = barsArea.Bottom - barHeight;

            double hue = 0.58 - (0.50 * i / Math.Max(1, count - 1));
            var (r, g, b) = Services.ColorMath.HsvToRgb(hue, 0.78, 0.98);
            var coreBrush = new SolidColorBrush(Color.FromRgb(r, g, b));
            coreBrush.Freeze();

            var glowBrush = new SolidColorBrush(Color.FromArgb(0x38, r, g, b));
            glowBrush.Freeze();

            drawingContext.DrawRoundedRectangle(glowBrush, null,
                new Rect(x - 2, y - 3, barWidth + 4, barHeight + 6), 5, 5);
            drawingContext.DrawRoundedRectangle(coreBrush, null,
                new Rect(x, y, barWidth, barHeight), 3, 3);

            _peaks[i] = Math.Max((float)value, _peaks[i] * 0.94f);
            double peakY = barsArea.Bottom - Math.Max(0.02, _peaks[i]) * barsArea.Height;
            drawingContext.DrawRoundedRectangle(PeakBrush, null,
                new Rect(x, Math.Max(barsArea.Top, peakY - 1.5), barWidth, 2.5), 1, 1);
        }

        // 总电平表
        var meter = new Rect(padding, height - padding - 14, Math.Max(1, width - (padding * 2) - 120), 6);
        drawingContext.DrawRoundedRectangle(TrackBrush, null, meter, 3, 3);
        double level = Math.Clamp(Level, 0.0, 1.0);
        if (level > 0.001)
        {
            var fill = new Rect(meter.Left, meter.Top, Math.Max(2, meter.Width * level), meter.Height);
            drawingContext.DrawRoundedRectangle(LevelBrush, null, fill, 3, 3);
        }

        drawingContext.DrawText(MakeText("LEVEL", 10.5, LabelBrush), new Point(meter.Right + 14, meter.Top - 5));

        var beatCenter = new Point(width - padding - 8, padding + 8);
        drawingContext.DrawEllipse(BeatActive ? BeatOnBrush : BeatOffBrush, null, beatCenter, 5, 5);
        var beatText = MakeText(BeatActive ? "BEAT" : "—", 10.5, BeatActive ? BeatOnBrush : LabelBrush);
        drawingContext.DrawText(beatText, new Point(beatCenter.X - beatText.Width - 14, beatCenter.Y - (beatText.Height / 2)));

        var low = MakeText(Services.SpectrumText.FormatFrequency(MinFrequency), 10, LabelBrush);
        var high = MakeText(Services.SpectrumText.FormatFrequency(MaxFrequency), 10, LabelBrush);
        drawingContext.DrawText(low, new Point(barsArea.Left, barsArea.Bottom + 8));
        drawingContext.DrawText(high, new Point(barsArea.Right - high.Width, barsArea.Bottom + 8));
    }

    private FormattedText MakeText(string text, double size, Brush brush)
        => new(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),
            size,
            brush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static LinearGradientBrush CreateLevelBrush()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
        };
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x3F, 0xA9, 0xF5), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x9B, 0x7B, 0xFF), 0.6));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0xFF, 0x6B, 0x9F), 1.0));
        brush.Freeze();
        return brush;
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
