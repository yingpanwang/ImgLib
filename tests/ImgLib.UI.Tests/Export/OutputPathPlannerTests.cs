using ImgLib.Tests.TestUtilities;
using ImgLib.UI.Services.Export;

namespace ImgLib.UI.Tests.Export;

public sealed class OutputPathPlannerTests
{
    private static readonly ExportSettingsSnapshot JpegSettings = new(
        ExportFormat.Jpeg,
        90,
        new ImageGenerateOption(0.89f));

    [Fact]
    public void SameNameThreeSourcesUseOriginalExtensionsAndNeverOverwriteOnReplay()
    {
        using var temp = new TemporaryDirectory();
        string output = Directory.CreateDirectory(temp.GetFilePath("output")).FullName;
        var request = new ExportBatchRequest(
            [temp.GetFilePath("photo.jpg"), temp.GetFilePath("photo.png"), temp.GetFilePath("photo.nef")],
            output,
            JpegSettings);

        var planner = new OutputPathPlanner();
        IReadOnlyList<ExportItemRequest> first = planner.Plan(request);

        Assert.Equal(
            ["photo_jpg_水印.jpg", "photo_png_水印.jpg", "photo_nef_水印.jpg"],
            first.Select(item => Path.GetFileName(item.OutputPath)).ToArray());

        byte[] originalContent = "既有输出不得改变"u8.ToArray();
        foreach (ExportItemRequest item in first)
            File.WriteAllBytes(item.OutputPath, originalContent);

        IReadOnlyList<ExportItemRequest> second = planner.Plan(request);
        Assert.Equal(3, second.Select(item => item.OutputPath).Distinct(ExportPathSemantics.Comparer).Count());
        Assert.All(second, item => Assert.DoesNotContain(item.OutputPath, first.Select(old => old.OutputPath)));
        Assert.All(first, item => Assert.Equal(originalContent, File.ReadAllBytes(item.OutputPath)));
    }

    [Fact]
    public void SameExtensionFromDifferentDirectoriesGetsDeterministicSequenceSuffix()
    {
        using var temp = new TemporaryDirectory();
        string firstDirectory = Directory.CreateDirectory(temp.GetFilePath("a")).FullName;
        string secondDirectory = Directory.CreateDirectory(temp.GetFilePath("b")).FullName;
        var request = new ExportBatchRequest(
            [Path.Combine(firstDirectory, "photo.jpg"), Path.Combine(secondDirectory, "photo.jpg")],
            temp.RootPath,
            JpegSettings);

        var planned = new OutputPathPlanner().Plan(request);

        Assert.Equal("photo_jpg_水印.jpg", Path.GetFileName(planned[0].OutputPath));
        Assert.Equal("photo_jpg_水印_2.jpg", Path.GetFileName(planned[1].OutputPath));
    }

    [Fact]
    public void ExistingTargetIsSkippedWithoutChangingItsContent()
    {
        using var temp = new TemporaryDirectory();
        string existing = temp.GetFilePath("photo_水印.jpg");
        byte[] content = [1, 2, 3, 4];
        File.WriteAllBytes(existing, content);
        var request = new ExportBatchRequest(
            [temp.GetFilePath("photo.png")],
            temp.RootPath,
            JpegSettings);

        ExportItemRequest planned = Assert.Single(new OutputPathPlanner().Plan(request));

        Assert.Equal("photo_水印_2.jpg", Path.GetFileName(planned.OutputPath));
        Assert.Equal(content, File.ReadAllBytes(existing));
        Assert.Equal(ExportTargetKind.BatchNoOverwrite, planned.TargetKind);
    }

    [Fact]
    public void CaseVariantsAreDistinctUnderPlatformComparisonSemantics()
    {
        using var temp = new TemporaryDirectory();
        var request = new ExportBatchRequest(
            [temp.GetFilePath("PHOTO.jpg"), temp.GetFilePath("photo.jpg")],
            temp.RootPath,
            JpegSettings);

        var planned = new OutputPathPlanner().Plan(request);

        Assert.Equal(2, planned.Select(item => item.OutputPath).Distinct(ExportPathSemantics.Comparer).Count());
        if (ExportPathSemantics.Comparer == StringComparer.OrdinalIgnoreCase)
        {
            Assert.Equal("PHOTO_jpg_水印.jpg", Path.GetFileName(planned[0].OutputPath));
            Assert.Equal("photo_jpg_水印_2.jpg", Path.GetFileName(planned[1].OutputPath));
        }
    }
}
