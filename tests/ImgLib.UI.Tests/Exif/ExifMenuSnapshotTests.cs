using Avalonia.Headless.XUnit;
using ImgLib.Models;
using ImgLib.Tests.TestDoubles;
using ImgLib.Tests.TestUtilities;
using ImgLib.UI.Tests.TestDoubles;
using ImgLib.UI.Tests.TestUtilities;
using ImgLib.UI.ViewModels;
using ImgLib.UI.ViewModels.Preview;

namespace ImgLib.UI.Tests.Exif;

public sealed class ExifMenuSnapshotTests
{
    [AvaloniaFact]
    public void BuildExifFieldValuesCallsReplacementsExactlyOnce()
    {
        var viewModel = new WatermarkSettingsViewModel();
        var exif = new CountingExifInfo(new Dictionary<string, string?>
        {
            ["Model"] = "ONE-CALL MODEL",
        });

        int fieldCount = viewModel.ExifFieldItems.Count;
        Assert.True(fieldCount > 0);

        IReadOnlyList<ExifMenuEntry> values = viewModel.BuildExifFieldValues(exif);

        Assert.Equal(1, exif.ReplacementsCallCount);
        Assert.Equal(fieldCount, values.Count);

        ExifMenuEntry? model = values.FirstOrDefault(entry => entry.Key == "Model");
        Assert.NotNull(model);
        Assert.Equal("ONE-CALL MODEL", model!.ResolvedValue);
    }

    [AvaloniaFact]
    public void MenuStaysNotReadyUntilSnapshotIsPublished()
    {
        var viewModel = new WatermarkSettingsViewModel();
        // 置空选中项，避免元数据变化触发预览文本替换而掩盖"菜单不触发 Lazy"的断言。
        viewModel.SelectedWatermarkTextIndex = -1;

        var exif = new CountingExifInfo();
        viewModel.ExifInfo = exif;

        Assert.False(viewModel.IsExifMenuReady);
        Assert.Empty(viewModel.ExifFieldValues);
        Assert.Equal(0, exif.ReplacementsCallCount);

        IReadOnlyList<ExifMenuEntry> values = viewModel.BuildExifFieldValues(exif);
        viewModel.PublishExifFieldValues(values);

        Assert.True(viewModel.IsExifMenuReady);
        Assert.Same(values, viewModel.ExifFieldValues);
    }

    [AvaloniaFact]
    public void NikonInfoTreeSerializesRuntimeTypeAndKeepsDedicatedFields()
    {
        var viewModel = new WatermarkSettingsViewModel();
        NikonExifInfo nikon = MetadataDirectoryTestDoubles.CreateNikonExif(
            MetadataDirectoryTestDoubles.CreateCommonDirectory("NIKON TEST", "NIKON BODY"),
            MetadataDirectoryTestDoubles.CreateNikonDirectory(shutterCount: "12345"));

        viewModel.ExifInfo = nikon;
        viewModel.BuildExifInfoTree();

        Assert.Contains(viewModel.ExifInfoTree, node => node.Name == "Model" && node.Value == "NIKON BODY");
        Assert.Contains(viewModel.ExifInfoTree, node => node.Name == "ShutterCount" && node.Value == "12345");
    }

    [AvaloniaFact]
    public async Task LoadingImagePublishesMenuSnapshotAndEmptyPathResetsIt()
    {
        using var temp = new TemporaryDirectory();
        string path = TestImageAssetGenerator.CreateJpeg(temp.GetFilePath("menu.jpg"));

        using var viewModel = PreviewTestFactory.CreateDesignViewModel();
        viewModel.PreviewFilePath = path;
        await viewModel.PendingPreviewLoad.WaitAsync(UiTestDefaults.Timeout);
        await viewModel.PendingExifPreload.WaitAsync(UiTestDefaults.Timeout);

        WatermarkSettingsViewModel settings = viewModel.WatermarkSettingsViewModel;
        Assert.True(settings.IsExifMenuReady);
        Assert.Equal(settings.ExifFieldItems.Count, settings.ExifFieldValues.Count);

        viewModel.PreviewFilePath = null;

        Assert.False(settings.IsExifMenuReady);
        Assert.Empty(settings.ExifFieldValues);
    }

    [AvaloniaFact]
    public async Task PreviewTextAndMenuShareSingleReplacementSnapshotPerContext()
    {
        using var temp = new TemporaryDirectory();
        string path = TestImageAssetGenerator.CreateJpeg(temp.GetFilePath("shared.jpg"));

        var counting = new CountingExifInfo(new Dictionary<string, string?>
        {
            ["Model"] = "SHARED MODEL",
        });

        var loader = new DelegatingPreviewImageLoader
        {
            Handler = (sourcePath, _) =>
            {
                // 用受控 EXIF 替换工厂结果，验证预览文本与菜单只触发一次替换快照。
                ImageFile imageFile = new JpegFile(sourcePath) { Exif = counting };
                return Task.FromResult<PreviewLoadedImage>(
                    new TrackingLoadedImage(imageFile, PreviewTestFactory.LoadBitmap(sourcePath)));
            },
        };

        using var viewModel = PreviewTestFactory.CreateDesignViewModel(loader);
        viewModel.PreviewFilePath = path;
        await viewModel.PendingPreviewLoad.WaitAsync(UiTestDefaults.Timeout);
        await viewModel.PendingExifPreload.WaitAsync(UiTestDefaults.Timeout);

        Assert.True(viewModel.WatermarkSettingsViewModel.IsExifMenuReady);
        Assert.Equal(1, counting.ReplacementsCallCount);
    }
}
