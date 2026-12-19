using System.Globalization;
using System.Windows;
using System.Windows.Media;
using AmbilightControl.Models;

namespace AmbilightControl.Controls;

/// <summary>
/// 灯带预览控件：中间显示 160×90 桌面缩略图，四边按 CH_A / CH_B 逐颗绘制灯珠，
/// 并用半透明高亮框标出采样带位置。
/// </summary>
public sealed class LedPreviewControl : FrameworkElement
{
    private static readonly Brush BackdropBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x08, 0x0B, 0x10)));
    private static readonly Pen BackdropPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF))), 1));
    private static readonly Brush ScreenFallbackBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x0D, 0x11, 0x17)));
    private static readonly Brush ScreenDimBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x70, 0x02, 0x05, 0x09)));
    private static readonly Brush BandBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x1F, 0x4C, 0xB6, 0xFF)));
    private static readonly Pen BandPen = CreateBandPen();
    private static readonly Pen ScreenBorderPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromArgb(0x8C, 0x4C, 0xB6, 0xFF))), 1.4));
    private static readonly Brush CaptionBrush = Freeze(new SolidColorBrush(Color.FromArgb(0xB0, 0xC9, 0xD4, 0xE2)));
    private static readonly Brush DimCaptionBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x8A, 0x8A, 0x99, 0xAA)));

    public static readonly DependencyProperty FrameProperty = DependencyProperty.Register(
        nameof(Frame),
        typeof(ColorFrame),
        typeof(LedPreviewControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty PreviewImageProperty = DependencyProperty.Register(
        nameof(PreviewImage),
        typeof(ImageSource),
        typeof(LedPreviewControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty HorizontalBandRatioProperty = DependencyProperty.Register(
        nameof(HorizontalBandRatio),
        typeof(double),
        typeof(LedPreviewControl),
        new FrameworkPropertyMetadata(0.075, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty VerticalBandRatioProperty = DependencyProperty.Register(
        nameof(VerticalBandRatio),
        typeof(double),
        typeof(LedPreviewControl),
        new FrameworkPropertyMetadata(0.075, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BandInsetProperty = DependencyProperty.Register(
        nameof(BandInset),
        typeof(double),
        typeof(LedPreviewControl),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowSamplingProperty = DependencyProperty.Register(
        nameof(ShowSampling),
        typeof(bool),
        typeof(LedPreviewControl),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public ColorFrame? Frame
    {
        get => (ColorFrame?)GetValue(FrameProperty);
        set => SetValue(FrameProperty, value);
    }

    public ImageSource? PreviewImage
    {
        get => (ImageSource?)GetValue(PreviewImageProperty);
        set => SetValue(PreviewImageProperty, value);
    }

    public double HorizontalBandRatio
    {
        get => (double)GetValue(HorizontalBandRatioProperty);
        set => SetValue(HorizontalBandRatioProperty, value);
    }

    public double VerticalBandRatio
    {
        get => (double)GetValue(VerticalBandRatioProperty);
        set => SetValue(VerticalBandRatioProperty, value);
    }

    public double BandInset
    {
        get => (double)GetValue(BandInsetProperty);
        set => SetValue(BandInsetProperty, value);
    }

    public bool ShowSampling
    {
        get => (bool)GetValue(ShowSamplingProperty);
        set => SetValue(ShowSamplingProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (width < 40 || height < 40)
        {
            return;
        }

        drawingContext.DrawRoundedRectangle(BackdropBrush, BackdropPen, new Rect(0, 0, width, height), 16, 16);

        Rect content = Fit16By9(new Rect(38, 38, Math.Max(1, width - 76), Math.Max(1, height - 76)));
        if (content.Width < 60)
        {
            return;
        }

        ColorFrame? frame = Frame;
        if (frame is not null)
        {
            Color glow = AverageColor(frame);
            var glowBrush = new SolidColorBrush(Color.FromArgb(0x30, glow.R, glow.G, glow.B));
            glowBrush.Freeze();
            drawingContext.DrawRoundedRectangle(glowBrush, null, Inflate(content, 18), 26, 26);
        }

        if (PreviewImage is not null)
        {
            drawingContext.PushClip(new RectangleGeometry(content, 9, 9));
            drawingContext.DrawImage(PreviewImage, content);
            drawingContext.Pop();
            drawingContext.DrawRoundedRectangle(ScreenDimBrush, null, content, 9, 9);
        }
        else
        {
            drawingContext.DrawRoundedRectangle(ScreenFallbackBrush, null, content, 9, 9);
            DrawCenteredText(drawingContext, content, "等待桌面画面…", DimCaptionBrush, 13);
        }

        double horizontal = Math.Clamp(HorizontalBandRatio, 0.01, 0.3);
        double vertical = Math.Clamp(VerticalBandRatio, 0.01, 0.3);
        double insetRatio = Math.Clamp(BandInset, 0.0, 0.45);
        if (ShowSampling)
        {
            double bandH = content.Height * horizontal;
            double bandW = content.Width * vertical;
            double inset = content.Height * insetRatio;
            double sideHeight = Math.Max(1.0, content.Height - (inset * 2.0));
            drawingContext.DrawRectangle(BandBrush, BandPen, new Rect(content.Left, content.Top + inset, content.Width, bandH));
            drawingContext.DrawRectangle(BandBrush, BandPen, new Rect(content.Left, content.Bottom - inset - bandH, content.Width, bandH));
            drawingContext.DrawRectangle(BandBrush, BandPen, new Rect(content.Left, content.Top + inset, bandW, sideHeight));
            drawingContext.DrawRectangle(BandBrush, BandPen, new Rect(content.Right - bandW, content.Top + inset, bandW, sideHeight));
        }

        drawingContext.DrawRoundedRectangle(null, ScreenBorderPen, content, 9, 9);

        if (frame is not null)
        {
            DrawLeds(drawingContext, content, frame);
        }

        DrawCaption(drawingContext, content);
    }

    private void DrawLeds(DrawingContext dc, Rect content, ColorFrame frame)
    {
        const double thickness = 7.0;
        const double gap = 1.0;
        double topY = content.Top - 14;
        double bottomY = content.Bottom + 7;
        double leftX = content.Left - 14;
        double rightX = content.Right + 7;

        // 上沿: CH_A 0..110, 0 号在右上角, 向左走
        double topSegment = content.Width / LedLayout.TopCount;
        for (int i = 0; i < LedLayout.TopCount; i++)
        {
            Color color = GetColor(frame.ChannelA, LedLayout.TopStartA + i);
            int x = LedLayout.TopCount - 1 - i;
            dc.DrawRoundedRectangle(BrushFor(color), null,
                new Rect(content.Left + (x * topSegment) + 0.4, topY, Math.Max(1.0, topSegment - gap), thickness), 2, 2);
        }

        // 下沿: CH_B 77..187, 77 号在右下角, 向左走
        double bottomSegment = content.Width / LedLayout.BottomCount;
        for (int i = 0; i < LedLayout.BottomCount; i++)
        {
            Color color = GetColor(frame.ChannelB, LedLayout.BottomStartB + i);
            int x = LedLayout.BottomCount - 1 - i;
            dc.DrawRoundedRectangle(BrushFor(color), null,
                new Rect(content.Left + (x * bottomSegment) + 0.4, bottomY, Math.Max(1.0, bottomSegment - gap), thickness), 2, 2);
        }

        // 左沿: CH_A 111..187, 从上往下
        double sideSegment = content.Height / LedLayout.LeftCount;
        for (int i = 0; i < LedLayout.LeftCount; i++)
        {
            Color color = GetColor(frame.ChannelA, LedLayout.LeftStartA + i);
            dc.DrawRoundedRectangle(BrushFor(color), null,
                new Rect(leftX, content.Top + (i * sideSegment) + 0.4, thickness, Math.Max(1.0, sideSegment - gap)), 2, 2);

            // 右沿: CH_B 0..76, 从上往下
            Color rightColor = GetColor(frame.ChannelB, LedLayout.RightStartB + i);
            dc.DrawRoundedRectangle(BrushFor(rightColor), null,
                new Rect(rightX, content.Top + (i * sideSegment) + 0.4, thickness, Math.Max(1.0, sideSegment - gap)), 2, 2);
        }
    }

    private void DrawCaption(DrawingContext dc, Rect content)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var caption = new FormattedText(
            "CH_A · 188  |  CH_B · 188",
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),
            10.5,
            CaptionBrush,
            dpi.PixelsPerDip);

        dc.DrawText(caption, new Point(content.Left + 10, content.Top + 8));

        var sample = new FormattedText(
            $"DXGI 160×90 · 上下带 {Math.Round(HorizontalBandRatio * 100)}% · 左右带 {Math.Round(VerticalBandRatio * 100)}% · 黑边 {Math.Round(BandInset * 100)}%",
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),
            10.5,
            DimCaptionBrush,
            dpi.PixelsPerDip);

        dc.DrawText(sample, new Point(content.Right - sample.Width - 10, content.Bottom - sample.Height - 7));
    }

    private void DrawCenteredText(DrawingContext dc, Rect content, string text, Brush brush, double size)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var formatted = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),
            size,
            brush,
            dpi.PixelsPerDip);

        dc.DrawText(formatted, new Point(
            content.Left + ((content.Width - formatted.Width) / 2),
            content.Top + ((content.Height - formatted.Height) / 2)));
    }

    private static Color GetColor(byte[] channel, int ledIndex)
    {
        int offset = ledIndex * 3;
        return Color.FromRgb(channel[offset], channel[offset + 1], channel[offset + 2]);
    }

    private static Brush BrushFor(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Color AverageColor(ColorFrame frame)
    {
        long r = 0;
        long g = 0;
        long b = 0;
        int count = 0;

        for (int i = 0; i < LedLayout.LedsPerChannel; i += 8)
        {
            int offset = i * 3;
            r += frame.ChannelA[offset];
            g += frame.ChannelA[offset + 1];
            b += frame.ChannelA[offset + 2];
            r += frame.ChannelB[offset];
            g += frame.ChannelB[offset + 1];
            b += frame.ChannelB[offset + 2];
            count += 2;
        }

        if (count == 0)
        {
            return Color.FromRgb(0, 0, 0);
        }

        return Color.FromRgb((byte)(r / count), (byte)(g / count), (byte)(b / count));
    }

    private static Rect Fit16By9(Rect bounds)
    {
        double scale = Math.Min(bounds.Width / 16.0, bounds.Height / 9.0);
        double width = 16.0 * scale;
        double height = 9.0 * scale;
        return new Rect(
            bounds.Left + ((bounds.Width - width) / 2.0),
            bounds.Top + ((bounds.Height - height) / 2.0),
            width,
            height);
    }

    private static Rect Inflate(Rect rect, double amount)
        => new(rect.Left - amount, rect.Top - amount, rect.Width + (amount * 2), rect.Height + (amount * 2));

    private static Pen CreateBandPen()
    {
        var pen = new Pen(Freeze(new SolidColorBrush(Color.FromArgb(0x7A, 0x4C, 0xB6, 0xFF))), 1)
        {
            DashStyle = new DashStyle(new double[] { 3, 3 }, 0),
        };

        pen.Freeze();
        return pen;
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
