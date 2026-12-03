using ImgLib.Tests.TestUtilities;
using ImgLib.UI.Services.Export;

namespace ImgLib.UI.Tests.Export;

public sealed class ExportContractTests
{
    [Fact]
    public void RequestFreezesSourceOrderPathsAndWatermarkGraph()
    {
        using var temp = new TemporaryDirectory();
        var sourcePaths = new List<string>
        {
            temp.GetFilePath("first.jpg"),
            temp.GetFilePath("second.png"),
        };
        var originalOptions = new ImageGenerateOption(0.8f)
        {
            BlurSigma = 12f,
            WatermarkTexts =
            [
                new WatermarkTextItem { Template = "{Model}", ColorHex = "#112233" },
            ],
        };
        var settings = new ExportSettingsSnapshot(ExportFormat.Png, 95, originalOptions);
        var request = new ExportBatchRequest(sourcePaths, temp.RootPath, settings);

        // 启动后修改原集合和整个水印对象图，均不得影响已冻结请求。
        string frozenFirstSource = request.Sources[0].SourcePath;
        sourcePaths[0] = temp.GetFilePath("changed.jpg");
        sourcePaths.Add(temp.GetFilePath("third.jpg"));
        originalOptions.Scale = 0.2f;
        originalOptions.WatermarkTexts[0].Template = "已修改";
        originalOptions.WatermarkTexts.Clear();

        Assert.Equal(2, request.Sources.Count);
        Assert.Equal(frozenFirstSource, request.Sources[0].SourcePath);
        Assert.True(Path.IsPathFullyQualified(frozenFirstSource));

        ImageGenerateOption firstRead = request.Settings.CreateOptionsCopy();
        Assert.Equal(0.8f, firstRead.Scale);
        Assert.Equal("{Model}", Assert.Single(firstRead.WatermarkTexts).Template);
        firstRead.WatermarkTexts[0].Template = "修改快照返回值";
        Assert.Equal("{Model}", request.Settings.CreateOptionsCopy().WatermarkTexts[0].Template);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(101, 100)]
    [InlineData(48, 48)]
    public void JpegQualityIsNormalized(int requested, int expected)
    {
        var snapshot = new ExportSettingsSnapshot(
            (ExportFormat)999,
            requested,
            new ImageGenerateOption(0.89f));

        Assert.Equal(ExportFormat.Jpeg, snapshot.Format);
        Assert.Equal(expected, snapshot.JpegQuality);
        Assert.Equal(".jpg", snapshot.Extension);
    }

    [Fact]
    public void PngAndExplicitExtensionsFollowDeterministicRules()
    {
        Assert.Equal(ExportFormat.Png, ExportFormatRules.FromSettingsIndex(1));
        Assert.Equal(ExportFormat.Jpeg, ExportFormatRules.FromSettingsIndex(99));
        Assert.True(ExportFormatRules.TryGetExplicitFormat("result.PNG", out ExportFormat png));
        Assert.Equal(ExportFormat.Png, png);
        Assert.True(ExportFormatRules.TryGetExplicitFormat("result.jpeg", out ExportFormat jpeg));
        Assert.Equal(ExportFormat.Jpeg, jpeg);
        Assert.False(ExportFormatRules.TryGetExplicitFormat("result.txt", out _));
    }

    [Fact]
    public void ProgressAndSummaryPreserveTotalAndTerminalExclusivity()
    {
        var progress = new ExportProgressSnapshot(5, 1, 1, 1, 1);
        Assert.Equal(2, progress.Pending);

        var results = new[]
        {
            new ExportItemResult("a", "a-out", ExportItemStatus.Succeeded, null),
            new ExportItemResult("b", "b-out", ExportItemStatus.Failed, "损坏"),
            new ExportItemResult("c", "c-out", ExportItemStatus.Cancelled, null),
        };
        var summary = new ExportBatchSummary(results);

        Assert.Equal(3, summary.Total);
        Assert.Equal(1, summary.Succeeded);
        Assert.Equal(1, summary.Failed);
        Assert.Equal(1, summary.Cancelled);
        Assert.Equal(summary.Total, summary.Succeeded + summary.Failed + summary.Cancelled);
        Assert.Equal(0, summary.ToProgress().Pending);
        Assert.Throws<ArgumentException>(() => new ExportProgressSnapshot(2, 1, 1, 1, 0));
    }
}
