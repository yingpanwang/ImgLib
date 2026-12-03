using Avalonia;
using Avalonia.Headless.XUnit;
using ImgLib.Services;
using ImgLib.Tests.TestUtilities;
using ImgLib.UI.Services.Thumbnails;
using ImgLib.UI.Tests.TestUtilities;
using SkiaSharp;

namespace ImgLib.UI.Tests.Thumbnails;

/// <summary>
/// B4-01/B4-02 协同：验证共享加载器在两个入口的尺寸差异、缓存身份隔离、损坏回退与缓存不可写降级。
/// 所有用例共享 <see cref="ThumbnailCacheService"/> 静态测试配置，串行执行避免互相污染。
/// 说明：Avalonia Headless 下 <c>Bitmap.PixelSize</c> 恒为 1x1（不真正解码像素），
/// 因此尺寸断言改为解码缓存 PNG 的实际像素尺寸。
/// </summary>
[CollectionDefinition("ThumbnailCacheUi", DisableParallelization = true)]
public sealed class ThumbnailCacheUiCollection
{
}

[Collection("ThumbnailCacheUi")]
public sealed class ThumbnailLoaderTests
{
    [AvaloniaFact]
    public async Task ListAndExportShareSemanticsButKeepDistinctSizes()
    {
        using var temp = new TemporaryDirectory();
        using var scope = ThumbnailCacheService.UseTestConfiguration(temp.GetFilePath("cache"));

        string path = TestImageAssetGenerator.CreatePng(temp.GetFilePath("big.png"), 400, 300);
        var listRequest = ThumbnailRequest.Create(path, ThumbnailPurposes.List, 200, 120);
        var exportRequest = ThumbnailRequest.Create(path, ThumbnailPurposes.Export, 150, 100);

        using var listBitmap = await ThumbnailLoader
            .LoadAsync(listRequest, CancellationToken.None)
            .WaitAsync(UiTestDefaults.Timeout);
        using var exportBitmap = await ThumbnailLoader
            .LoadAsync(exportRequest, CancellationToken.None)
            .WaitAsync(UiTestDefaults.Timeout);

        Assert.NotNull(listBitmap);
        Assert.NotNull(exportBitmap);

        // 主列表目标 200x120、导出目标 150x100，按最小比例缩放后尺寸不同
        string listCache = ThumbnailCacheService.GetCacheFilePath(
            listRequest.FilePath, listRequest.LastWriteTimeUtc, listRequest.FileLength, listRequest.Purpose, listRequest.MaxWidth, listRequest.MaxHeight);
        string exportCache = ThumbnailCacheService.GetCacheFilePath(
            exportRequest.FilePath, exportRequest.LastWriteTimeUtc, exportRequest.FileLength, exportRequest.Purpose, exportRequest.MaxWidth, exportRequest.MaxHeight);

        Assert.Equal(new PixelSize(160, 120), ReadPngSize(listCache));
        Assert.Equal(new PixelSize(133, 100), ReadPngSize(exportCache));

        // 用途进入缓存身份：同一来源的两个用途各占一个缓存项
        Assert.Equal(2, Directory.GetFiles(ThumbnailCacheService.CacheDirectory, "*.png").Length);
    }

    [AvaloniaFact]
    public async Task CorruptCacheFallsBackToSourceAndRebuilds()
    {
        using var temp = new TemporaryDirectory();
        using var scope = ThumbnailCacheService.UseTestConfiguration(temp.GetFilePath("cache"));

        string path = TestImageAssetGenerator.CreatePng(temp.GetFilePath("corrupt-cache.png"), 400, 300);
        var request = ThumbnailRequest.Create(path, ThumbnailPurposes.List, 200, 120);

        using (var first = await ThumbnailLoader
            .LoadAsync(request, CancellationToken.None)
            .WaitAsync(UiTestDefaults.Timeout))
        {
            Assert.NotNull(first);
        }

        string cacheFile = ThumbnailCacheService.GetCacheFilePath(
            request.FilePath, request.LastWriteTimeUtc, request.FileLength, request.Purpose, request.MaxWidth, request.MaxHeight);
        Assert.True(File.Exists(cacheFile));
        File.WriteAllBytes(cacheFile, new byte[] { 0x00, 0x01, 0x02, 0x03, 0x04 });

        // 损坏缓存不得返回给界面：回退源图重新生成有效缩略图
        using var second = await ThumbnailLoader
            .LoadAsync(request, CancellationToken.None)
            .WaitAsync(UiTestDefaults.Timeout);

        Assert.NotNull(second);
        Assert.True(File.Exists(cacheFile));
        Assert.Equal(new PixelSize(160, 120), ReadPngSize(cacheFile));
    }

    [AvaloniaFact]
    public async Task MissingSourceReturnsNull()
    {
        using var temp = new TemporaryDirectory();
        using var scope = ThumbnailCacheService.UseTestConfiguration(temp.GetFilePath("cache"));

        var request = ThumbnailRequest.Create(temp.GetFilePath("missing.png"), ThumbnailPurposes.List, 200, 120);
        var result = await ThumbnailLoader
            .LoadAsync(request, CancellationToken.None)
            .WaitAsync(UiTestDefaults.Timeout);

        Assert.Null(result);
    }

    [AvaloniaFact]
    public async Task UnwritableCacheDoesNotBlockSourceThumbnail()
    {
        using var temp = new TemporaryDirectory();
        string source = TestImageAssetGenerator.CreatePng(temp.GetFilePath("source.png"), 400, 300);

        // 用一个普通文件冒充缓存目录，使 Directory.CreateDirectory 必然失败，验证缓存不可写不影响源图浏览
        string bogusDirectory = temp.GetFilePath("not-a-directory");
        File.WriteAllText(bogusDirectory, "x");
        using var scope = ThumbnailCacheService.UseTestConfiguration(bogusDirectory);

        var request = ThumbnailRequest.Create(source, ThumbnailPurposes.List, 200, 120);
        using var bitmap = await ThumbnailLoader
            .LoadAsync(request, CancellationToken.None)
            .WaitAsync(UiTestDefaults.Timeout);

        // 缓存写入失败仍返回源图缩略图；缓存目录未被创建
        Assert.NotNull(bitmap);
        Assert.False(Directory.Exists(bogusDirectory));
    }

    /// <summary>用 SkiaSharp 读取缓存 PNG 的实际像素尺寸，替代 Headless 下不可用的 Bitmap.PixelSize。</summary>
    private static PixelSize ReadPngSize(string pngPath)
    {
        using var stream = File.OpenRead(pngPath);
        using var codec = SKCodec.Create(stream) ?? throw new InvalidDataException("缓存 PNG 不可解码：" + pngPath);
        return new PixelSize(codec.Info.Width, codec.Info.Height);
    }
}
