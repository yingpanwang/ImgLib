using ImgLib.Services;
using ImgLib.Tests.TestUtilities;

namespace ImgLib.Tests.Caching;

/// <summary>
/// 缓存测试集合：所有用例共享 <see cref="ThumbnailCacheService"/> 的静态测试配置，
/// 必须串行执行以避免容量/目录覆盖互相污染。
/// </summary>
[CollectionDefinition("ThumbnailCache", DisableParallelization = true)]
public sealed class ThumbnailCacheCollection
{
}

/// <summary>
/// B4-02：验证缓存身份隔离、单项删除、并发发布、损坏检测与旧签名兼容。
/// </summary>
[Collection("ThumbnailCache")]
public sealed class ThumbnailCacheIntegrityTests
{
    [Fact]
    public void RemoveInvalidatesOnlyMatchingSource()
    {
        using var temp = new TemporaryDirectory();
        using var scope = ThumbnailCacheService.UseTestConfiguration(temp.GetFilePath("cache"));

        string sourceA = TestImageAssetGenerator.CreatePng(temp.GetFilePath("a.png"));
        string sourceB = TestImageAssetGenerator.CreatePng(temp.GetFilePath("b.png"));
        SaveSource(sourceA);
        SaveSource(sourceB);

        Assert.NotNull(ThumbnailCacheService.TryGet(sourceA, File.GetLastWriteTimeUtc(sourceA)));
        Assert.NotNull(ThumbnailCacheService.TryGet(sourceB, File.GetLastWriteTimeUtc(sourceB)));

        ThumbnailCacheService.Remove(sourceA);

        // 删 A 保 B：A 不再命中，B 仍命中且内容可解码
        Assert.Null(ThumbnailCacheService.TryGet(sourceA, File.GetLastWriteTimeUtc(sourceA)));
        string? bCache = ThumbnailCacheService.TryGet(sourceB, File.GetLastWriteTimeUtc(sourceB));
        Assert.NotNull(bCache);
        Assert.True(File.Exists(bCache!));
    }

    [Fact]
    public async Task ConcurrentSavesForDistinctSourcesProduceValidCache()
    {
        using var temp = new TemporaryDirectory();
        using var scope = ThumbnailCacheService.UseTestConfiguration(temp.GetFilePath("cache"));

        const int count = 100;
        var sources = new string[count];
        for (int i = 0; i < count; i++)
            sources[i] = TestImageAssetGenerator.CreatePng(temp.GetFilePath($"s{i}.png"));

        await Task.WhenAll(sources.Select(source => Task.Run(() => SaveSource(source))));

        foreach (var source in sources)
            Assert.NotNull(ThumbnailCacheService.TryGet(source, File.GetLastWriteTimeUtc(source)));

        // 每个来源恰有一个独立缓存项，且无残留临时文件
        Assert.Equal(count, Directory.GetFiles(ThumbnailCacheService.CacheDirectory, "*.png").Length);
        Assert.Empty(Directory.GetFiles(ThumbnailCacheService.CacheDirectory, "*.tmp"));
    }

    [Fact]
    public async Task ConcurrentSavesForSameSourceDoNotCorrupt()
    {
        using var temp = new TemporaryDirectory();
        using var scope = ThumbnailCacheService.UseTestConfiguration(temp.GetFilePath("cache"));

        string source = TestImageAssetGenerator.CreatePng(temp.GetFilePath("same.png"));
        byte[] bytes = File.ReadAllBytes(source);
        DateTime lastWrite = File.GetLastWriteTimeUtc(source);

        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(
            () => ThumbnailCacheService.Save(source, lastWrite, bytes))));

        string? cache = ThumbnailCacheService.TryGet(source, lastWrite);
        Assert.NotNull(cache);
        Assert.True(File.Exists(cache!));
        Assert.Single(Directory.GetFiles(ThumbnailCacheService.CacheDirectory, "*.png"));
        Assert.Empty(Directory.GetFiles(ThumbnailCacheService.CacheDirectory, "*.tmp"));
    }

    [Fact]
    public void EmptyCacheFileIsTreatedAsMissAndRemoved()
    {
        using var temp = new TemporaryDirectory();
        using var scope = ThumbnailCacheService.UseTestConfiguration(temp.GetFilePath("cache"));

        AssertCorruptCacheTreatedAsMiss(temp, Array.Empty<byte>());
    }

    [Fact]
    public void RandomContentCacheFileIsTreatedAsMissAndRemoved()
    {
        using var temp = new TemporaryDirectory();
        using var scope = ThumbnailCacheService.UseTestConfiguration(temp.GetFilePath("cache"));

        AssertCorruptCacheTreatedAsMiss(temp, new byte[] { 0xDE, 0xAD, 0xBE, 0xEF, 0x01, 0x02, 0x03 });
    }

    [Fact]
    public void TruncatedPngCacheFileIsTreatedAsMissAndRemoved()
    {
        using var temp = new TemporaryDirectory();
        using var scope = ThumbnailCacheService.UseTestConfiguration(temp.GetFilePath("cache"));

        string truncated = TestImageAssetGenerator.CreateTruncatedPng(temp.GetFilePath("truncated.png"));
        AssertCorruptCacheTreatedAsMiss(temp, File.ReadAllBytes(truncated), sourceFileName: "corrupt-target.png");
    }

    [Fact]
    public void LegacySaveAndTryGetSignaturesStillWork()
    {
        using var temp = new TemporaryDirectory();
        using var scope = ThumbnailCacheService.UseTestConfiguration(temp.GetFilePath("cache"));

        string source = TestImageAssetGenerator.CreatePng(temp.GetFilePath("legacy.png"));
        SaveSource(source);

        string? cache = ThumbnailCacheService.TryGet(source, File.GetLastWriteTimeUtc(source));
        Assert.NotNull(cache);
        Assert.True(File.Exists(cache!));
    }

    [Fact]
    public void CacheIdentityIncludesFileVersion()
    {
        using var temp = new TemporaryDirectory();
        using var scope = ThumbnailCacheService.UseTestConfiguration(temp.GetFilePath("cache"));

        string source = TestImageAssetGenerator.CreatePng(temp.GetFilePath("version.png"));
        byte[] bytes = File.ReadAllBytes(source);

        DateTime older = new(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        DateTime newer = older.AddMinutes(10);
        ThumbnailCacheService.Save(source, older, bytes);
        ThumbnailCacheService.Save(source, newer, bytes);

        string olderCache = ThumbnailCacheService.GetCacheFilePath(source, older, bytes.Length, "default", 0, 0);
        string newerCache = ThumbnailCacheService.GetCacheFilePath(source, newer, bytes.Length, "default", 0, 0);

        Assert.NotEqual(olderCache, newerCache);
        Assert.True(File.Exists(olderCache));
        Assert.True(File.Exists(newerCache));
    }

    private static void SaveSource(string sourcePath)
    {
        byte[] png = File.ReadAllBytes(sourcePath);
        ThumbnailCacheService.Save(sourcePath, File.GetLastWriteTimeUtc(sourcePath), png);
    }

    /// <summary>
    /// 先写入一项合法缓存，再用给定损坏内容覆盖该缓存文件，验证：TryGet 返回 null 且损坏文件被删除。
    /// </summary>
    private static void AssertCorruptCacheTreatedAsMiss(
        TemporaryDirectory temp,
        byte[] corruptContent,
        string sourceFileName = "target.png")
    {
        string source = TestImageAssetGenerator.CreatePng(temp.GetFilePath(sourceFileName));
        SaveSource(source);

        DateTime lastWrite = File.GetLastWriteTimeUtc(source);
        string cacheFile = ThumbnailCacheService.GetCacheFilePath(source, lastWrite, new FileInfo(source).Length, "default", 0, 0);
        Assert.True(File.Exists(cacheFile));

        File.WriteAllBytes(cacheFile, corruptContent);

        Assert.Null(ThumbnailCacheService.TryGet(source, lastWrite));
        Assert.False(File.Exists(cacheFile));
    }
}
