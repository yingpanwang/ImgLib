using ImgLib.WatermarkPipeline;
using SkiaSharp;

namespace ImgLib.Tests.Rendering;

public sealed class ClearBackgroundTests
{
    [Fact]
    public void ZeroBlurStillDrawsAnOpaqueVisibleJpegBackground()
    {
        var options = new ImageGenerateOption(0.7f, blurSigma: 0f, shadowSigma: 0f);
        WatermarkPipelineRunner pipeline = WatermarkPipelineRunner.FromOptions(options);
        var background = Assert.IsType<BlurBackgroundCommand>(pipeline.Commands[0]);
        Assert.Equal(0f, background.Sigma);

        using SKBitmap decoded = RenderJpeg(options);
        SKColor corner = decoded.GetPixel(1, 1);

        // 修复前零值没有背景命令，JPEG 会把透明区域落成黑色。
        Assert.Equal(byte.MaxValue, corner.Alpha);
        Assert.True(corner.Blue > 100 && corner.Green > 50,
            $"背景仍接近透明黑：{corner}");
    }

    [Fact]
    public void BackgroundAndDefaultCommandOrderRemainStable()
    {
        var options = new ImageGenerateOption(0.8f, blurSigma: 0f);
        options.WatermarkTexts.Add(new WatermarkTextItem
        {
            Template = "水印",
            ShowBorder = true,
        });

        Type[] commandTypes = WatermarkPipelineRunner.FromOptions(options).Commands
            .Select(command => command.GetType())
            .ToArray();

        Assert.Equal(
            [
                typeof(BlurBackgroundCommand),
                typeof(ImageShadowCommand),
                typeof(SaveCanvasCommand),
                typeof(ClipRoundedRectCommand),
                typeof(DrawImageCommand),
                typeof(RestoreCanvasCommand),
                typeof(TextWatermarkCommand),
                typeof(DebugBorderCommand),
            ],
            commandTypes);
    }

    [Theory]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void NegativeOrNonFiniteBlurIsRejectedAtEveryPublicPipelineEntry(float sigma)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            WatermarkPipelineRunner.FromOptions(new ImageGenerateOption(0.8f, blurSigma: sigma)));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new WatermarkPipelineRunner().AddBlurBackground(sigma));

        using var output = new SKBitmap(new SKImageInfo(20, 20));
        using var canvas = new SKCanvas(output);
        var context = new WatermarkRenderContext(canvas, output, output, 20, 20, 0.8f);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SkiaWatermarkRenderer().VisitBlurBackground(new BlurBackgroundCommand(sigma), context));
    }

    private static SKBitmap RenderJpeg(ImageGenerateOption options)
    {
        using var source = new SKBitmap(new SKImageInfo(80, 60, SKColorType.Rgba8888, SKAlphaType.Opaque));
        source.Erase(new SKColor(30, 120, 190));
        using (var sourceCanvas = new SKCanvas(source))
        using (var subjectPaint = new SKPaint { Color = new SKColor(220, 50, 40) })
        {
            // 非边缘主体用于区分原图背景与中央图，不参与边缘背景断言。
            sourceCanvas.DrawRect(SKRect.Create(25, 18, 30, 24), subjectPaint);
        }

        using var surface = SKSurface.Create(new SKImageInfo(source.Width, source.Height));
        var context = new WatermarkRenderContext(
            surface.Canvas, source, source, source.Width, source.Height, options.Scale);
        WatermarkPipelineRunner.FromOptions(options).Execute(context);

        using SKImage image = surface.Snapshot();
        using SKData data = image.Encode(SKEncodedImageFormat.Jpeg, 100);
        Assert.NotNull(data);
        Assert.True(data.Size > 0);
        using var stream = new MemoryStream(data.ToArray(), writable: false);
        return SKBitmap.Decode(stream) ?? throw new InvalidOperationException("测试 JPEG 无法解码。");
    }
}
