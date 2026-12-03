using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using ImgLib.Models;
using ImgLib.Tests.TestUtilities;
using ImgLib.UI.Tests.TestDoubles;
using ImgLib.UI.Tests.TestUtilities;

namespace ImgLib.UI.Tests.Preview;

public sealed class InitialPreviewLoadTests
{
    [AvaloniaFact]
    public async Task LateInitialLoadDoesNotOverwriteNewerSelectionAndIsReleased()
    {
        using var temp = new TemporaryDirectory();
        string pathA = TestImageAssetGenerator.CreateJpeg(temp.GetFilePath("a.jpg"));
        string pathB = TestImageAssetGenerator.CreateJpeg(temp.GetFilePath("b.jpg"));

        var gateA = new AsyncGate();
        TrackingLoadedImage? loadedA = null;
        TrackingLoadedImage? loadedB = null;

        var loader = new DelegatingPreviewImageLoader
        {
            Handler = async (path, _) =>
            {
                if (path == pathA)
                {
                    // 不响应取消令牌：返回后由 ViewModel 在提交边界复核代次并释放。
                    await gateA.WaitAsync(UiTestDefaults.Timeout);
                    loadedA = new TrackingLoadedImage(
                        ImageFile.GetImageFile(pathA), PreviewTestFactory.LoadBitmap(pathA));
                    return loadedA;
                }

                loadedB = new TrackingLoadedImage(
                    ImageFile.GetImageFile(pathB), PreviewTestFactory.LoadBitmap(pathB));
                return loadedB;
            },
        };

        using var viewModel = PreviewTestFactory.CreateDesignViewModel(loader);

        viewModel.PreviewFilePath = pathA;
        Task loadA = viewModel.PendingPreviewLoad;

        viewModel.PreviewFilePath = pathB;
        await viewModel.PendingPreviewLoad.WaitAsync(UiTestDefaults.Timeout);
        Bitmap? committedB = viewModel.PreviewImageSource;
        Assert.NotNull(committedB);

        gateA.Release();
        await loadA.WaitAsync(UiTestDefaults.Timeout);

        // A 晚于 B 完成也必须被丢弃，最终预览仍是 B 的位图。
        Assert.Same(committedB, viewModel.PreviewImageSource);
        Assert.NotNull(loadedA);
        Assert.Equal(1, loadedA!.DisposeCount);
        Assert.NotNull(loadedB);
        Assert.Equal(0, loadedB!.DisposeCount);
    }

    [AvaloniaFact]
    public async Task EmptyPathCancelsAndClearsPreviewState()
    {
        using var temp = new TemporaryDirectory();
        string path = TestImageAssetGenerator.CreateJpeg(temp.GetFilePath("only.jpg"));

        using var viewModel = PreviewTestFactory.CreateDesignViewModel();
        viewModel.PreviewFilePath = path;
        await viewModel.PendingPreviewLoad.WaitAsync(UiTestDefaults.Timeout);
        await viewModel.PendingExifPreload.WaitAsync(UiTestDefaults.Timeout);

        Assert.NotNull(viewModel.PreviewImageSource);
        Assert.False(viewModel.IsLoading);
        Assert.NotNull(viewModel.WatermarkSettingsViewModel.ExifInfo);

        viewModel.PreviewFilePath = null;

        Assert.Null(viewModel.PreviewImageSource);
        Assert.False(viewModel.IsLoading);
        Assert.Null(viewModel.WatermarkSettingsViewModel.ExifInfo);
    }

    [AvaloniaFact]
    public async Task NonNikonImageKeepsGenericExifWithoutForgedNikonFields()
    {
        using var temp = new TemporaryDirectory();
        string path = TestImageAssetGenerator.CreateJpeg(temp.GetFilePath("generic.jpg"));

        var loader = new DelegatingPreviewImageLoader
        {
            Handler = (filePath, _) => Task.FromResult<ImgLib.UI.ViewModels.Preview.PreviewLoadedImage>(
                new TrackingLoadedImage(
                    ImageFile.GetImageFile(filePath), PreviewTestFactory.LoadBitmap(filePath))),
        };

        using var viewModel = PreviewTestFactory.CreateDesignViewModel(loader);
        viewModel.PreviewFilePath = path;
        await viewModel.PendingPreviewLoad.WaitAsync(UiTestDefaults.Timeout);

        Assert.IsType<ExifInfo>(viewModel.WatermarkSettingsViewModel.ExifInfo);
    }

    [AvaloniaFact]
    public async Task NikonSourceDirectlyAdoptsNikonExifFromFactory()
    {
        var loader = new DelegatingPreviewImageLoader
        {
            Handler = (filePath, _) => Task.FromResult<ImgLib.UI.ViewModels.Preview.PreviewLoadedImage>(
                new TrackingLoadedImage(
                    ImageFile.GetImageFile(filePath), PreviewTestFactory.LoadBitmap(
                        TestImageAssetGenerator.CreateJpeg(
                            Path.Combine(Path.GetTempPath(), $"ImgLib.Nikon.{Guid.NewGuid():N}.jpg"))))),
        };

        using var viewModel = PreviewTestFactory.CreateDesignViewModel(loader);

        // 仅用扩展名驱动统一工厂选择 Nikon 子类型；不实际读取该虚构路径的元数据。
        viewModel.PreviewFilePath = "unused-preview-source.nef";
        await viewModel.PendingPreviewLoad.WaitAsync(UiTestDefaults.Timeout);

        Assert.IsType<NikonExifInfo>(viewModel.WatermarkSettingsViewModel.ExifInfo);
    }
}
