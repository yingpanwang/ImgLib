using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using ImgLib.Models;
using ImgLib.Tests.TestUtilities;
using ImgLib.UI.Tests.TestUtilities;
using ImgLib.UI.ViewModels;

namespace ImgLib.UI.Tests.Thumbnails;

/// <summary>
/// B3-06：验证主列表项与导出对话框项的缩略图任务唯一性、释放归属与晚完成竞争。
/// </summary>
public sealed class ThumbnailLifetimeTests
{
    [AvaloniaFact]
    public async Task RepeatedPropertyReadsReuseOneTaskForMainListItem()
    {
        using var temp = new TemporaryDirectory();
        string path = TestImageAssetGenerator.CreatePng(temp.GetFilePath("main.png"));
        var item = ImgListItemViewModel.CreateFromPath(path);

        Task<Bitmap?> first = item.ImageSource;
        Task<Bitmap?> second = item.ImageSource;

        // 绑定重复读取必须复用同一任务实例，不触发重复解码
        Assert.Same(first, second);

        Bitmap? bitmap = await first.WaitAsync(UiTestDefaults.Timeout);
        Assert.NotNull(bitmap);

        item.Dispose();
    }

    [AvaloniaFact]
    public async Task RepeatedPropertyReadsReuseOneTaskForExportItem()
    {
        using var temp = new TemporaryDirectory();
        string path = TestImageAssetGenerator.CreatePng(temp.GetFilePath("export.png"));
        var item = new ExportDialogItemViewModel(path);

        Task<Bitmap?> first = item.Thumbnail;
        Task<Bitmap?> second = item.Thumbnail;

        Assert.Same(first, second);

        Bitmap? bitmap = await first.WaitAsync(UiTestDefaults.Timeout);
        Assert.NotNull(bitmap);

        item.Dispose();
    }

    [AvaloniaFact]
    public async Task DisposeBeforeLateCompletionReleasesProducedBitmap()
    {
        using var temp = new TemporaryDirectory();
        string path = TestImageAssetGenerator.CreatePng(temp.GetFilePath("late.png"));
        var gate = new AsyncGate();
        Bitmap? produced = null;

        var item = new ImgListItemViewModel(new JpegFile(path), async _ =>
        {
            // 忽略取消：模拟无法中断的同步解码，验证“晚完成任务自行释放结果”
            await gate.WaitAsync(UiTestDefaults.Timeout);
            produced = NewBitmap(path);
            return produced;
        });

        Task<Bitmap?> task = item.ImageSource;
        item.Dispose(); // 先标记已释放并取消
        gate.Release();

        Bitmap? result = await task.WaitAsync(UiTestDefaults.Timeout);

        // 晚完成结果不得交给界面
        Assert.Null(result);
        Assert.NotNull(produced);
        Assert.True(IsDisposed(produced!));
    }

    [AvaloniaFact]
    public async Task DisposeAfterCompletionReleasesOwnedBitmap()
    {
        using var temp = new TemporaryDirectory();
        string path = TestImageAssetGenerator.CreatePng(temp.GetFilePath("done.png"));
        Bitmap produced = NewBitmap(path);

        var item = new ImgListItemViewModel(new JpegFile(path), _ => Task.FromResult<Bitmap?>(produced));
        Bitmap? result = await item.ImageSource.WaitAsync(UiTestDefaults.Timeout);

        Assert.Same(produced, result);
        Assert.False(IsDisposed(produced));

        item.Dispose();
        Assert.True(IsDisposed(produced));
    }

    [AvaloniaFact]
    public async Task FaultedLoaderIsObservedAndMapsToNull()
    {
        using var temp = new TemporaryDirectory();
        string path = TestImageAssetGenerator.CreatePng(temp.GetFilePath("fault.png"));

        var item = new ImgListItemViewModel(new JpegFile(path), _ =>
            Task.FromException<Bitmap?>(new InvalidDataException("坏图")));

        // 异常被观察并映射为空缩略图，不向上抛出
        Bitmap? result = await item.ImageSource.WaitAsync(UiTestDefaults.Timeout);
        Assert.Null(result);

        item.Dispose();
    }

    [AvaloniaFact]
    public async Task DisposeIsIdempotentForExportItem()
    {
        using var temp = new TemporaryDirectory();
        string path = TestImageAssetGenerator.CreatePng(temp.GetFilePath("idem.png"));

        var item = new ExportDialogItemViewModel(path);
        Bitmap? bitmap = await item.Thumbnail.WaitAsync(UiTestDefaults.Timeout);
        Assert.NotNull(bitmap);

        item.Dispose();
        item.Dispose(); // 重复释放安全

        Assert.True(IsDisposed(bitmap!));
    }

    private static Bitmap NewBitmap(string path)
    {
        using var stream = File.OpenRead(path);
        return new Bitmap(stream);
    }

    /// <summary>
    /// Avalonia Bitmap 释放后其平台实现不可再访问；以重新编码是否失败判断是否已释放。
    /// 未释放的有效 PNG 可以成功编码，释放后访问平台实现会抛异常。
    /// </summary>
    private static bool IsDisposed(Bitmap bitmap)
    {
        try
        {
            using var stream = new MemoryStream();
            bitmap.Save(stream, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            return false;
        }
        catch
        {
            return true;
        }
    }
}
