using ImgLib.WatermarkPipeline;
using SkiaSharp;

namespace ImgLib.Tests.Rendering;

public sealed class AdvancedTextPositionTests
{
    [Theory]
    [InlineData("Left", "Top")]
    [InlineData("Left", "Center")]
    [InlineData("Left", "Bottom")]
    [InlineData("Center", "Top")]
    [InlineData("Center", "Center")]
    [InlineData("Center", "Bottom")]
    [InlineData("Right", "Top")]
    [InlineData("Right", "Center")]
    [InlineData("Right", "Bottom")]
    public void OversizedTextUsesDeterministicAnchorsForAllNineAlignments(
        string horizontalAlignment, string verticalAlignment)
    {
        foreach (bool relativeToCanvas in new[] { false, true })
        {
            // 分别覆盖超长单行和多行超高，修复前二者都会形成反向 Clamp 边界。
            AssertPosition(new string('W', 400), horizontalAlignment, verticalAlignment,
                relativeToCanvas, expectOverflowX: true, expectOverflowY: false);
            AssertPosition(string.Join('\n', Enumerable.Repeat("行", 40)),
                horizontalAlignment, verticalAlignment, relativeToCanvas,
                expectOverflowX: false, expectOverflowY: true);
        }
    }

    [Fact]
    public void ContainedTextKeepsTheExistingClampBehavior()
    {
        TextBlockLayout layout = Render("短文本", "Left", "Top", relativeToCanvas: false,
            positionX: 2f, positionY: -1f);
        SKRect reference = CreateImageRect();

        Assert.Equal(reference.Right - layout.MaxLineWidth, layout.TextX, 3);
        Assert.Equal(reference.Top, layout.FirstLineBaselineY - layout.AscentAbove, 3);
    }

    private static void AssertPosition(
        string text, string horizontalAlignment, string verticalAlignment,
        bool relativeToCanvas, bool expectOverflowX, bool expectOverflowY)
    {
        TextBlockLayout layout = Render(
            text, horizontalAlignment, verticalAlignment, relativeToCanvas);
        SKRect reference = relativeToCanvas
            ? new SKRect(0, 0, 160, 120)
            : CreateImageRect();

        if (expectOverflowX)
        {
            Assert.True(layout.MaxLineWidth > reference.Width);
            float expectedX = horizontalAlignment switch
            {
                "Left" => reference.Left,
                "Right" => reference.Right,
                _ => reference.MidX,
            };
            Assert.Equal(expectedX, layout.TextX, 3);
        }

        if (expectOverflowY)
        {
            Assert.True(layout.TotalBlockHeight > reference.Height);
            float actualTop = layout.FirstLineBaselineY - layout.AscentAbove;
            float expectedTop = verticalAlignment switch
            {
                "Top" => reference.Top,
                "Bottom" => reference.Bottom - layout.TotalBlockHeight,
                _ => reference.MidY - layout.TotalBlockHeight / 2f,
            };
            Assert.Equal(expectedTop, actualTop, 3);
        }
    }

    private static TextBlockLayout Render(
        string text, string horizontalAlignment, string verticalAlignment,
        bool relativeToCanvas, float positionX = 0.5f, float positionY = 0.5f)
    {
        using var output = new SKBitmap(new SKImageInfo(160, 120));
        using var source = new SKBitmap(new SKImageInfo(160, 120));
        using var canvas = new SKCanvas(output);
        var context = new WatermarkRenderContext(canvas, source, source, 160, 120, 0.85f);
        var command = new TextWatermarkCommand(text)
        {
            UseAdvancedPositioning = true,
            AdvancedHAlign = horizontalAlignment,
            AdvancedVAlign = verticalAlignment,
            PositionX = positionX,
            PositionY = positionY,
            RelativeToCanvas = relativeToCanvas,
            FontSizeRatio = 0.12f,
            AutoFitFont = false,
            ShadowSigma = 0,
            ShadowColorHex = "#00000000",
        };

        new SkiaWatermarkRenderer().VisitTextWatermark(command, context);
        return Assert.Single(context.TextBlockLayouts);
    }

    private static SKRect CreateImageRect()
    {
        const float size = 160 * 0.85f;
        const float height = 120 * 0.85f;
        return new SKRect((160 - size) / 2f, (120 - height) / 2f,
            (160 + size) / 2f, (120 + height) / 2f);
    }
}
