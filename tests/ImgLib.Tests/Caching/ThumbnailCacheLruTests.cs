using ImgLib.Services;
using ImgLib.Tests.TestUtilities;

namespace ImgLib.Tests.Caching;

/// <summary>
/// B4-03：验证 256 MiB LRU 的容量维护、最近使用排序与租约占用保护。
/// 通过内部小容量构造验证，绝不真实写满 256 MiB。
/// </summary>
[Collection("ThumbnailCache")]
public sealed class ThumbnailCacheLruTests
{
    [Fact]
    public void CapacityMaintenanceEvictsLeastRecentlyUsedFirst()
    {
        using var temp = new TemporaryDirectory();
        // 先给足容量完成全部写入，再缩小容量并手动维护，从而精确控制淘汰顺序
        using var scope = ThumbnailCacheService.UseTestConfiguration(temp.GetFilePath("cache"), capacityBytes: long.MaxValue);

        var entries = SaveFiveDistinctSources(temp);
        long fileSize = new FileInfo(entries[0].CachePath).Length;

        // 明确的最近使用顺序：s0 最旧 ... s4 最新
        var baseTime = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < entries.Count; i++)
            File.SetLastWriteTimeUtc(entries[i].CachePath, baseTime.AddMinutes(i));

        ThumbnailCacheService.SetCapacityForTests(fileSize * 3);
        ThumbnailCacheService.MaintainCapacity();

        // 只保留最新的三个（s2、s3、s4），最久未使用先淘汰
        Assert.False(File.Exists(entries[0].CachePath));
        Assert.False(File.Exists(entries[1].CachePath));
        Assert.True(File.Exists(entries[2].CachePath));
        Assert.True(File.Exists(entries[3].CachePath));
        Assert.True(File.Exists(entries[4].CachePath));
        Assert.True(ThumbnailCacheService.GetCacheSize() <= fileSize * 3);
    }

    [Fact]
    public async Task LeasedItemIsSkippedDuringMaintenance()
    {
        using var temp = new TemporaryDirectory();
        using var scope = ThumbnailCacheService.UseTestConfiguration(temp.GetFilePath("cache"), capacityBytes: long.MaxValue);

        var entries = SaveFiveDistinctSources(temp);
        long fileSize = new FileInfo(entries[0].CachePath).Length;

        var baseTime = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < entries.Count; i++)
            File.SetLastWriteTimeUtc(entries[i].CachePath, baseTime.AddMinutes(i));

        // 对最旧项取得读取租约；租约存续期间容量维护不得淘汰它
        string source = entries[0].SourcePath;
        DateTime lastWrite = File.GetLastWriteTimeUtc(source);
        long length = new FileInfo(source).Length;
        using var lease = ThumbnailCacheService.Acquire(source, lastWrite, length, "default", 0, 0);
        Assert.NotNull(lease);
        Assert.True(File.Exists(entries[0].CachePath));

        // 上限压到半个文件大小，迫使维护尝试淘汰被租约保护的最旧项
        ThumbnailCacheService.SetCapacityForTests(fileSize / 2);
        ThumbnailCacheService.MaintainCapacity();

        // 租约项被跳过保留，其他非租约项被删除；总量可能暂时超过上限但绝不删除使用中文件
        Assert.True(File.Exists(entries[0].CachePath));
        Assert.False(File.Exists(entries[1].CachePath));
        Assert.False(File.Exists(entries[2].CachePath));
        Assert.True(ThumbnailCacheService.GetCacheSize() >= fileSize);

        lease!.Dispose();
    }

    [Fact]
    public void CacheHitUpdatesRecencyTimestamp()
    {
        using var temp = new TemporaryDirectory();
        using var scope = ThumbnailCacheService.UseTestConfiguration(temp.GetFilePath("cache"));

        string source = TestImageAssetGenerator.CreatePng(temp.GetFilePath("hit.png"));
        byte[] bytes = File.ReadAllBytes(source);
        DateTime lastWrite = File.GetLastWriteTimeUtc(source);
        ThumbnailCacheService.Save(source, lastWrite, bytes);

        string cacheFile = ThumbnailCacheService.GetCacheFilePath(source, lastWrite, bytes.Length, "default", 0, 0);
        var old = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(cacheFile, old);

        string? hit = ThumbnailCacheService.TryGet(source, lastWrite);

        Assert.Equal(cacheFile, hit);
        // 命中即视为最近使用，缓存文件自身 UTC 时间被刷新
        Assert.True(File.GetLastWriteTimeUtc(cacheFile) > old);
    }

    private static List<CacheEntry> SaveFiveDistinctSources(TemporaryDirectory temp)
    {
        var entries = new List<CacheEntry>();
        for (int i = 0; i < 5; i++)
        {
            string source = TestImageAssetGenerator.CreatePng(temp.GetFilePath($"s{i}.png"));
            byte[] bytes = File.ReadAllBytes(source);
            DateTime lastWrite = File.GetLastWriteTimeUtc(source);
            ThumbnailCacheService.Save(source, lastWrite, bytes);
            entries.Add(new CacheEntry(
                source,
                ThumbnailCacheService.GetCacheFilePath(source, lastWrite, bytes.Length, "default", 0, 0)));
        }

        return entries;
    }

    private sealed record CacheEntry(string SourcePath, string CachePath);
}
