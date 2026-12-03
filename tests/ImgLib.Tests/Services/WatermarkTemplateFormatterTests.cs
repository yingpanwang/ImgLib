using ImgLib.Models;
using ImgLib.Services;
using ImgLib.Tests.TestDoubles;
using ImgLib.WatermarkPipeline;
using SkiaSharp;

namespace ImgLib.Tests.Services;

public sealed class WatermarkTemplateFormatterTests
{
    [Fact]
    public void LegacyAndPipelineRenderingShareNikonFinalText()
    {
        NikonExifInfo exif = MetadataDirectoryTestDoubles.CreateNikonExif(
            MetadataDirectoryTestDoubles.CreateCommonDirectory("NIKON TEST", "NEF DOUBLE"),
            MetadataDirectoryTestDoubles.CreateNikonDirectory());
        string? expectedLens = exif.LensType;
        string template = "{Make}|{ShutterCount}|{LensType}";
        string expected = $"NIKON TEST|12345|{expectedLens}";

        Assert.Equal(expected, WatermarkTemplateFormatter.Format(template, exif));
        Assert.Equal(expected, ImageService.ParseTemplate(template, exif));
        Assert.Equal(expected, SkiaWatermarkRenderer.ParseTemplate(template, exif));

        using var bitmap = new SKBitmap(new SKImageInfo(180, 100));
        using var canvas = new SKCanvas(bitmap);
        var context = new WatermarkRenderContext(canvas, bitmap, bitmap, 180, 100, 0.8f, exif);
        new SkiaWatermarkRenderer().VisitTextWatermark(new TextWatermarkCommand(template), context);
        TextBlockLayout layout = Assert.Single(context.TextBlockLayouts);
        Assert.Equal(expected, Assert.Single(layout.TextLines));
    }

    [Fact]
    public void FormatterUsesOneSnapshotAndConvertsNullValuesToNotAvailable()
    {
        var replacements = new Dictionary<string, string?>
        {
            ["Model"] = "旧型号",
            ["ShutterCount"] = null,
        };

        string result = WatermarkTemplateFormatter.Format("{Model}|{ShutterCount}", replacements);
        replacements["Model"] = "新型号";

        Assert.Equal("旧型号|N/A", result);
        Assert.Equal(string.Empty, WatermarkTemplateFormatter.Format(null, replacements));
    }
}
