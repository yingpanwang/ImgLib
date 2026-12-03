using Avalonia.Headless.XUnit;
using ImgLib.Tests.TestUtilities;
using ImgLib.UI.Services.Export;
using ImgLib.UI.Tests.TestUtilities;
using ImgLib.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace ImgLib.UI.Tests.Export;

public sealed class ExportCommandTests
{
    [Fact]
    public void SaveDialogProvidesBothFormatsAndPlacesSystemDefaultFirst()
    {
        var settings = new ExportSettingsSnapshot(
            ExportFormat.Png,
            73,
            new ImageGenerateOption(0.89f));

        var options = MainWindowViewModel.CreateSingleSaveOptions("photo.nef", settings);

        Assert.Equal(".png", options.DefaultExtension);
        Assert.Equal("photo_水印", options.SuggestedFileName);
        Assert.Equal(2, options.FileTypeChoices?.Count);
        Assert.Equal(["*.png"], options.FileTypeChoices![0].Patterns);
        Assert.Equal(["*.jpg", "*.jpeg"], options.FileTypeChoices[1].Patterns);
    }

    [Fact]
    public void ExplicitExtensionOverridesDefaultAndInvalidExtensionUsesDefault()
    {
        var defaults = new ExportSettingsSnapshot(
            ExportFormat.Png,
            61,
            new ImageGenerateOption(0.89f));

        ExportItemRequest explicitJpeg = MainWindowViewModel.CreateSingleExportRequest(
            "source.png",
            "chosen.jpeg",
            defaults);
        ExportItemRequest explicitPng = MainWindowViewModel.CreateSingleExportRequest(
            "source.jpg",
            "chosen.PNG",
            defaults.WithFormat(ExportFormat.Jpeg));
        ExportItemRequest invalid = MainWindowViewModel.CreateSingleExportRequest(
            "source.jpg",
            "chosen.txt",
            defaults);
        ExportItemRequest missing = MainWindowViewModel.CreateSingleExportRequest(
            "source.jpg",
            "chosen",
            defaults);

        Assert.Equal(ExportFormat.Jpeg, explicitJpeg.Format);
        Assert.Equal(".jpeg", Path.GetExtension(explicitJpeg.OutputPath));
        Assert.Equal(ExportFormat.Png, explicitPng.Format);
        Assert.Equal(".PNG", Path.GetExtension(explicitPng.OutputPath));
        Assert.Equal(ExportFormat.Png, invalid.Format);
        Assert.Equal(".png", Path.GetExtension(invalid.OutputPath));
        Assert.Equal(".png", Path.GetExtension(missing.OutputPath));
        Assert.All(
            [explicitJpeg, explicitPng, invalid, missing],
            request => Assert.Equal(ExportTargetKind.ExplicitReplace, request.TargetKind));
    }

    [Fact]
    public async Task CorruptSingleRequestReturnsFailureInsteadOfSuccess()
    {
        using var temp = new TemporaryDirectory();
        string corrupt = TestImageAssetGenerator.CreateCorruptImage(temp.GetFilePath("broken.jpg"));
        var request = ExportItemRequest.CreateSingle(
            corrupt,
            temp.GetFilePath("output.jpg"),
            CreateSettings());
        MainWindowViewModel viewModel = CreateMainWindow(out _);

        ExportItemResult result = await viewModel.ExportSingleRequestAsync(request)
            .WaitAsync(UiTestDefaults.Timeout);

        Assert.Equal(ExportItemStatus.Failed, result.Status);
        Assert.False(File.Exists(request.OutputPath));
    }

    [AvaloniaFact]
    public async Task BatchCommandOrchestrationUpdatesAllBindingsFromOneSummary()
    {
        using var temp = new TemporaryDirectory();
        string valid = TestImageAssetGenerator.CreatePng(temp.GetFilePath("valid.png"));
        string corrupt = TestImageAssetGenerator.CreateCorruptImage(temp.GetFilePath("broken.jpg"));
        MainWindowViewModel viewModel = CreateMainWindow(out ExportProgressViewModel progress);
        var request = new ExportBatchRequest([valid, corrupt], temp.RootPath, CreateSettings());

        ExportBatchSummary summary = await viewModel.ExportBatchRequestAsync(
            request,
            showNotification: false).WaitAsync(UiTestDefaults.Timeout);

        Assert.Equal(1, summary.Succeeded);
        Assert.Equal(1, summary.Failed);
        Assert.Equal(0, summary.Cancelled);
        Assert.Equal(summary.Succeeded, progress.CompletedCount);
        Assert.Equal(summary.Failed, progress.FailedCount);
        Assert.Equal(summary.Cancelled, progress.CancelledCount);
        Assert.Equal(summary.Total, progress.TotalCount);
        Assert.Equal(0, progress.ActiveCount);
        Assert.Equal(0, progress.PendingCount);
        Assert.False(progress.IsExporting);
        Assert.True(progress.HasFailures);
        Assert.False(string.IsNullOrWhiteSpace(progress.ErrorMessage));
        Assert.Equal(ExportDefaults.MaxDegreeOfParallelism, progress.MaxConcurrency);
    }

    [Fact]
    public void CancellationKeepsCompletedCountAsSuccessAndClearsActivity()
    {
        using var cancellation = new CancellationTokenSource();
        var progress = new ExportProgressViewModel();
        progress.BeginExport(4, cancellation, ExportDefaults.MaxDegreeOfParallelism);
        var summary = new ExportBatchSummary(
        [
            new ExportItemResult("a", "a.jpg", ExportItemStatus.Succeeded, null),
            new ExportItemResult("b", "b.jpg", ExportItemStatus.Failed, "坏图"),
            new ExportItemResult("c", "c.jpg", ExportItemStatus.Cancelled, null),
            new ExportItemResult("d", "d.jpg", ExportItemStatus.Cancelled, null),
        ]);

        progress.ReportProgress(new ExportProgressSnapshot(4, 1, 1, 1, 1));
        progress.Complete(summary);

        Assert.Equal(1, progress.CompletedCount);
        Assert.Equal(1, progress.FailedCount);
        Assert.Equal(2, progress.CancelledCount);
        Assert.Equal(0, progress.ActiveCount);
        Assert.Equal(0, progress.PendingCount);
        Assert.Contains("2 取消", progress.StatusText);
        Assert.Equal("坏图", progress.ErrorMessage);

        // 终态后旧 CTS 已解除引用，重复取消不会访问已释放的批次资源。
        progress.CancelExport();
    }

    private static ExportSettingsSnapshot CreateSettings()
        => new(ExportFormat.Jpeg, 90, new ImageGenerateOption(1f) { BlurSigma = 0 });

    private static MainWindowViewModel CreateMainWindow(out ExportProgressViewModel progress)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IExportImageProcessor, SkiaExportImageProcessor>();
        services.AddSingleton<IImageExportService, ImageExportService>();
        ServiceProvider provider = services.BuildServiceProvider();
        progress = new ExportProgressViewModel();

        // 此入口只覆盖导出编排；其他主窗口依赖与对话框导航无关，保持设计时空构造兼容方式。
        return new MainWindowViewModel(
            null!,
            provider,
            null!,
            null!,
            progress,
            null!,
            null!,
            null!);
    }
}
