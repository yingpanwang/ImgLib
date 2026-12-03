using ImgLib.WatermarkPipeline;
using SkiaSharp;

namespace ImgLib.Tests.Rendering;

public sealed class ColorConsistencyTests
{
    [Theory]
    [InlineData("#1aF", 255, 17, 170, 255)]
    [InlineData("#112233", 255, 17, 34, 51)]
    [InlineData("#80112233", 128, 17, 34, 51)]
    [InlineData("#GG0000", 255, 255, 255, 255)]
    [InlineData(null, 255, 255, 255, 255)]
    [InlineData("#12345", 255, 255, 255, 255)]
    public void LegacyAndPipelineParsersShareChannelsAndWhiteFallback(
        string? text, byte alpha, byte red, byte green, byte blue)
    {
        var expected = new SKColor(red, green, blue, alpha);

        Assert.Equal(expected, ImageService.ParseColor(text));
        Assert.Equal(expected, SkiaWatermarkRenderer.ParseColor(text, SKColors.White));
    }

    [Theory]
    [InlineData("#GG0000")]
    [InlineData("")]
    [InlineData(null)]
    public void PipelineParserKeepsEachLogicalFallback(string? text)
    {
        var textFallback = SKColors.White;
        var shadowFallback = SKColors.Black.WithAlpha(128);
        var borderFallback = SKColors.Lime;

        Assert.Equal(textFallback, SkiaWatermarkRenderer.ParseColor(text, textFallback));
        Assert.Equal(shadowFallback, SkiaWatermarkRenderer.ParseColor(text, shadowFallback));
        Assert.Equal(borderFallback, SkiaWatermarkRenderer.ParseColor(text, borderFallback));
    }
}
