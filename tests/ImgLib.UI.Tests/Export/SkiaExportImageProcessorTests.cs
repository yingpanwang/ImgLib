using ImgLib.Models;
using ImgLib.Services;
using ImgLib.Tests.TestDoubles;
using ImgLib.Tests.TestUtilities;
using ImgLib.UI.Services.Export;
using ImgLib.UI.Tests.TestUtilities;
using ImgLib.WatermarkPipeline;
using SkiaSharp;

namespace ImgLib.UI.Tests.Export;

public sealed class SkiaExportImageProcessorTests
{
    [Fact]
    public async Task JpegQualityTwentyAndNinetyFiveAreDecodableAndDifferent()
    {
        using var temp = new TemporaryDirectory();
        string source = TestImageAssetGenerator.CreateJpeg(temp.GetFilePath("source.jpg"));
        string lowPath = temp.GetFilePath("low.jpg");
        string highPath = temp.GetFilePath("high.jpg");
        var processor = new SkiaExportImageProcessor();

        ExportItemResult low = await processor.ProcessAsync(
            ExportItemRequest.CreateSingle(source, lowPath, CreateSettings(ExportFormat.Jpeg, 20)),
            CancellationToken.None).WaitAsync(UiTestDefaults.Timeout);
        ExportItemResult high = await processor.ProcessAsync(
            ExportItemRequest.CreateSingle(source, highPath, CreateSettings(ExportFormat.Jpeg, 95)),
            CancellationToken.None).WaitAsync(UiTestDefaults.Timeout);

        Assert.Equal(ExportItemStatus.Succeeded, low.Status);
        Assert.Equal(ExportItemStatus.Succeeded, high.Status);
        AssertEncodedImage(lowPath, SKEncodedImageFormat.Jpeg);
        AssertEncodedImage(highPath, SKEncodedImageFormat.Jpeg);
        Assert.False(File.ReadAllBytes(lowPath).AsSpan().SequenceEqual(File.ReadAllBytes(highPath)),
            "JPEG 20 与 95 不应产生完全相同的编码内容。");
    }

    [Fact]
    public async Task PngKeepsTransparencyAndDoesNotConsumeJpegQuality()
    {
        using var temp = new TemporaryDirectory();
        string source = TestImageAssetGenerator.CreateTransparentPng(temp.GetFilePath("transparent.png"));
        string firstPath = temp.GetFilePath("first.png");
        string secondPath = temp.GetFilePath("second.png");
        var processor = new SkiaExportImageProcessor();

        ExportItemResult first = await processor.ProcessAsync(
            ExportItemRequest.CreateSingle(source, firstPath, CreateSettings(ExportFormat.Png, 1)),
            CancellationToken.None).WaitAsync(UiTestDefaults.Timeout);
        ExportItemResult second = await processor.ProcessAsync(
            ExportItemRequest.CreateSingle(source, secondPath, CreateSettings(ExportFormat.Png, 100)),
            CancellationToken.None).WaitAsync(UiTestDefaults.Timeout);

        Assert.Equal(ExportItemStatus.Succeeded, first.Status);
        Assert.Equal(ExportItemStatus.Succeeded, second.Status);
        using (var bitmap = AssertEncodedImage(firstPath, SKEncodedImageFormat.Png))
            Assert.Equal(0, bitmap.GetPixel(0, 0).Alpha);
        Assert.True(File.ReadAllBytes(firstPath).AsSpan().SequenceEqual(File.ReadAllBytes(secondPath)),
            "同一 PNG 输入不应因 JPEG 质量设置而产生不同内容。");
    }

    [Fact]
    public async Task CorruptImageAndEmptyEncodingNeverReturnSuccessOrLeaveTemporaryFiles()
    {
        using var temp = new TemporaryDirectory();
        string corrupt = TestImageAssetGenerator.CreateCorruptImage(temp.GetFilePath("corrupt.jpg"));
        string corruptOutput = temp.GetFilePath("corrupt-output.jpg");
        string valid = TestImageAssetGenerator.CreatePng(temp.GetFilePath("valid.png"));
        string emptyOutput = temp.GetFilePath("empty-output.jpg");

        ExportItemResult corruptResult = await new SkiaExportImageProcessor().ProcessAsync(
            ExportItemRequest.CreateSingle(corrupt, corruptOutput, CreateSettings(ExportFormat.Jpeg, 90)),
            CancellationToken.None).WaitAsync(UiTestDefaults.Timeout);
        ExportItemResult emptyResult = await new EmptyEncodingProcessor().ProcessAsync(
            ExportItemRequest.CreateSingle(valid, emptyOutput, CreateSettings(ExportFormat.Jpeg, 90)),
            CancellationToken.None).WaitAsync(UiTestDefaults.Timeout);

        Assert.Equal(ExportItemStatus.Failed, corruptResult.Status);
        Assert.Equal(ExportItemStatus.Failed, emptyResult.Status);
        Assert.False(File.Exists(corruptOutput));
        Assert.False(File.Exists(emptyOutput));
        Assert.Empty(Directory.GetFiles(temp.RootPath, ".imglib-*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task BatchPublishConflictPreservesExistingFileAndExplicitSingleCanReplaceIt()
    {
        using var temp = new TemporaryDirectory();
        string source = TestImageAssetGenerator.CreateJpeg(temp.GetFilePath("source.jpg"));
        string output = temp.GetFilePath("target.jpg");
        byte[] existing = [9, 8, 7, 6];
        File.WriteAllBytes(output, existing);
        var processor = new SkiaExportImageProcessor();

        ExportItemResult batch = await processor.ProcessAsync(
            ExportItemRequest.CreateBatchItem(source, output, CreateSettings(ExportFormat.Jpeg, 90)),
            CancellationToken.None).WaitAsync(UiTestDefaults.Timeout);

        Assert.Equal(ExportItemStatus.Failed, batch.Status);
        Assert.Equal(existing, File.ReadAllBytes(output));

        ExportItemResult single = await processor.ProcessAsync(
            ExportItemRequest.CreateSingle(source, output, CreateSettings(ExportFormat.Jpeg, 90)),
            CancellationToken.None).WaitAsync(UiTestDefaults.Timeout);

        Assert.Equal(ExportItemStatus.Succeeded, single.Status);
        AssertEncodedImage(output, SKEncodedImageFormat.Jpeg);
        Assert.Empty(Directory.GetFiles(temp.RootPath, ".imglib-*.tmp"));
    }

    [Fact]
    public async Task CancellationAtEncodingBoundaryLeavesNoOutputOrTemporaryFile()
    {
        using var temp = new TemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        string source = TestImageAssetGenerator.CreatePng(temp.GetFilePath("source.png"));
        string output = temp.GetFilePath("cancelled.jpg");
        var processor = new CancelDuringEncodingProcessor(cancellation);

        ExportItemResult result = await processor.ProcessAsync(
            ExportItemRequest.CreateSingle(source, output, CreateSettings(ExportFormat.Jpeg, 90)),
            cancellation.Token).WaitAsync(UiTestDefaults.Timeout);

        Assert.Equal(ExportItemStatus.Cancelled, result.Status);
        Assert.False(File.Exists(output));
        Assert.Empty(Directory.GetFiles(temp.RootPath, ".imglib-*.tmp"));
    }

    [Fact]
    public async Task NikonMetadataDoubleProducesSameFinalTextAsPreviewFormatter()
    {
        using var temp = new TemporaryDirectory();
        // 没有真实 NEF 样本时，仅以 .nef 路径选择模型，文件像素仍由确定的 PNG 编码提供。
        string source = TestImageAssetGenerator.CreatePng(temp.GetFilePath("photo.nef"));
        string output = temp.GetFilePath("nef.jpg");
        NikonExifInfo metadata = MetadataDirectoryTestDoubles.CreateNikonExif(
            MetadataDirectoryTestDoubles.CreateCommonDirectory("NIKON TEST", "NEF DOUBLE"),
            MetadataDirectoryTestDoubles.CreateNikonDirectory());
        const string template = "{Make}|{ShutterCount}|{LensType}";
        var processor = new InspectingNikonProcessor(metadata);

        ExportItemResult result = await processor.ProcessAsync(
            ExportItemRequest.CreateSingle(
                source,
                output,
                CreateSettings(ExportFormat.Jpeg, 90, template)),
            CancellationToken.None).WaitAsync(UiTestDefaults.Timeout);

        string expected = WatermarkTemplateFormatter.Format(template, metadata);
        Assert.Equal(ExportItemStatus.Succeeded, result.Status);
        Assert.Equal(expected, processor.FinalText);
        Assert.Equal(SkiaWatermarkRenderer.ParseTemplate(template, metadata), processor.FinalText);
        Assert.DoesNotContain("{ShutterCount}", processor.FinalText);
        Assert.DoesNotContain("{LensType}", processor.FinalText);
    }

    private static ExportSettingsSnapshot CreateSettings(
        ExportFormat format,
        int quality,
        string? template = null)
    {
        var options = new ImageGenerateOption(1f)
        {
            CornerRadius = 0,
            BlurSigma = 0,
            ShadowOffsetX = 50,
            ShadowOffsetY = 50,
            ShadowSigma = 0,
            WatermarkTexts = [],
        };
        if (template is not null)
        {
            options.WatermarkTexts.Add(new WatermarkTextItem
            {
                Template = template,
                FontSizeRatio = 0.08f,
                UseAdvancedPositioning = true,
                PositionX = 0.5f,
                PositionY = 0.5f,
            });
        }

        return new ExportSettingsSnapshot(format, quality, options);
    }

    private static SKBitmap AssertEncodedImage(string path, SKEncodedImageFormat expectedFormat)
    {
        using var stream = File.OpenRead(path);
        using var codec = SKCodec.Create(stream);
        Assert.NotNull(codec);
        Assert.Equal(expectedFormat, codec.EncodedFormat);
        var bitmap = SKBitmap.Decode(codec);
        Assert.NotNull(bitmap);
        Assert.True(bitmap.Width > 0 && bitmap.Height > 0);
        return bitmap;
    }

    private sealed class EmptyEncodingProcessor : SkiaExportImageProcessor
    {
        internal override SKData? EncodeImage(SKImage image, ExportItemRequest request) => null;
    }

    private sealed class CancelDuringEncodingProcessor(CancellationTokenSource cancellation)
        : SkiaExportImageProcessor
    {
        internal override SKData? EncodeImage(SKImage image, ExportItemRequest request)
        {
            cancellation.Cancel();
            return base.EncodeImage(image, request);
        }
    }

    private sealed class InspectingNikonProcessor(NikonExifInfo metadata) : SkiaExportImageProcessor
    {
        internal string? FinalText { get; private set; }

        internal override ImageFile CreateImageFile(string sourcePath)
            => new RAWFile(sourcePath) { Exif = metadata };

        internal override void ExecutePipeline(
            WatermarkPipelineRunner pipeline,
            WatermarkRenderContext context)
        {
            base.ExecutePipeline(pipeline, context);
            FinalText = Assert.Single(Assert.Single(context.TextBlockLayouts).TextLines);
        }
    }
}
