using ImgLib.WatermarkPipeline;
using SkiaSharp;

namespace ImgLib.Tests.Rendering;

public sealed class WatermarkTilingTests
{
    public static IEnumerable<object[]> InvalidSpacings()
    {
        yield return [0f];
        yield return [-1f];
        yield return [float.NaN];
        yield return [float.PositiveInfinity];
        yield return [float.NegativeInfinity];
        yield return [float.MaxValue];
        yield return [float.Epsilon];
    }

    [Theory]
    [MemberData(nameof(InvalidSpacings))]
    public async Task AdvancedAndSimpleTilingRejectInvalidSpacingWithinFiveSeconds(float spacing)
    {
        foreach (bool advanced in new[] { false, true })
        {
            foreach (bool horizontal in new[] { false, true })
            {
                await Assert.ThrowsAnyAsync<ArgumentException>(async () =>
                {
                    // WaitAsync 是防回归挂死门槛；修复前零/非有限步长会在这里超时。
                    await Task.Run(() => RenderInvalid(advanced, horizontal, spacing))
                        .WaitAsync(TimeSpan.FromSeconds(5));
                });
            }
        }
    }

    [Theory]
    [InlineData(false, 0.5f)]
    [InlineData(true, 0.85f)]
    [InlineData(false, 1f)]
    public void ValidTilingProducesMoreVisibleTextThanSingleWatermark(bool advanced, float scale)
    {
        using SKBitmap single = RenderText(CreateCommand(advanced, repeat: false), scale);
        using SKBitmap repeated = RenderText(CreateCommand(advanced, repeat: true), scale);

        int singlePixels = CountRedPixels(single);
        int repeatedPixels = CountRedPixels(repeated);
        Assert.True(singlePixels > 0 || scale == 1f, $"普通水印未产生可见像素：{singlePixels}");
        Assert.True(repeatedPixels > singlePixels * 1.5f,
            $"平铺水印未形成可见重复：单张={singlePixels}，平铺={repeatedPixels}");
    }

    [Fact]
    public void CancelledContextStopsBeforeFontMeasurement()
    {
        using var output = CreateOutputBitmap();
        using var source = CreateSourceBitmap();
        using var canvas = new SKCanvas(output);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var context = CreateContext(canvas, source, 0.8f, cancellation.Token);

        Assert.ThrowsAny<OperationCanceledException>(() =>
            new SkiaWatermarkRenderer().VisitTextWatermark(CreateCommand(true, true), context));
    }

    [Fact]
    public void SavedCanvasStateIsRestoredWhenDrawingThrows()
    {
        using var bitmap = CreateOutputBitmap();
        using var canvas = new SKCanvas(bitmap);
        int originalSaveCount = canvas.SaveCount;

        Assert.Throws<InvalidOperationException>(() =>
            SkiaCanvasState.DrawWithSave(canvas, _ => throw new InvalidOperationException("注入绘制失败")));
        Assert.Equal(originalSaveCount, canvas.SaveCount);
    }

    [Fact]
    public void DenseTilingIsRejectedByThePreAllocationBudgetCheck()
    {
        var options = new ImageGenerateOption(0.8f);
        options.WatermarkTexts.Add(new WatermarkTextItem
        {
            Template = "W",
            Repeat = true,
            UseAdvancedPositioning = true,
            RepeatSpacingX = 0.001f,
            RepeatSpacingY = 0.001f,
        });

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            WatermarkRenderValidation.ValidateTilingBudget(options, 1600, 1200));
    }

    private static void RenderInvalid(bool advanced, bool horizontal, float spacing)
    {
        TextWatermarkCommand command = CreateCommand(advanced, repeat: true);
        if (horizontal)
            command.RepeatSpacingX = spacing;
        else
            command.RepeatSpacingY = spacing;

        using SKBitmap output = RenderText(command, 0.8f);
    }

    private static TextWatermarkCommand CreateCommand(bool advanced, bool repeat)
    {
        return new TextWatermarkCommand("W")
        {
            UseAdvancedPositioning = advanced,
            Repeat = repeat,
            RepeatSpacingX = 0.5f,
            RepeatSpacingY = 0.5f,
            FontSizeRatio = 0.12f,
            ColorHex = "#FF0000",
            ShadowColorHex = "#00000000",
            ShadowOffsetX = 0,
            ShadowOffsetY = 0,
            ShadowSigma = 0,
            AutoFitFont = false,
        };
    }

    private static SKBitmap RenderText(TextWatermarkCommand command, float scale)
    {
        SKBitmap output = CreateOutputBitmap();
        try
        {
            using var source = CreateSourceBitmap();
            using var canvas = new SKCanvas(output);
            canvas.Clear(SKColors.White);
            WatermarkRenderContext context = CreateContext(canvas, source, scale, CancellationToken.None);
            new SkiaWatermarkRenderer().VisitTextWatermark(command, context);
            canvas.Flush();
            return output;
        }
        catch
        {
            output.Dispose();
            throw;
        }
    }

    private static WatermarkRenderContext CreateContext(
        SKCanvas canvas, SKBitmap source, float scale, CancellationToken cancellationToken)
    {
        return new WatermarkRenderContext(canvas, source, source, 160, 120, scale)
        {
            CancellationToken = cancellationToken,
        };
    }

    private static SKBitmap CreateOutputBitmap()
        => new(new SKImageInfo(160, 120, SKColorType.Rgba8888, SKAlphaType.Premul));

    private static SKBitmap CreateSourceBitmap()
    {
        var source = CreateOutputBitmap();
        source.Erase(new SKColor(40, 100, 180));
        return source;
    }

    private static int CountRedPixels(SKBitmap bitmap)
    {
        int count = 0;
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                SKColor pixel = bitmap.GetPixel(x, y);
                if (pixel.Red > 180 && pixel.Green < 100 && pixel.Blue < 100)
                    count++;
            }
        }
        return count;
    }
}
