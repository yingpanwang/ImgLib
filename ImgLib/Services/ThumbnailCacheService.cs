using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using SkiaSharp;

namespace ImgLib.Services;

/// <summary>
/// 缩略图磁盘缓存服务。
/// <para>
/// 缓存身份由「规范化完整路径的来源哈希前缀 + 文件版本（最后写入 UTC + 长度）+ 用途/尺寸哈希」组成：
/// 前缀用于按来源单项失效，版本用于文件更新后不再命中旧图，用途/尺寸用于隔离主列表与导出对话框等不同用途。
/// </para>
/// <para>
/// 并发与边界约定：所有缓存读写异常都必须留在本类型内部（只输出诊断/静默降级），
/// 绝不向上传播阻断源图浏览；每次写入使用独立 GUID 临时文件，校验后在同目录原子发布；
/// 淘汰维护使用进程内维护锁限制竞争，跨进程场景以「删除失败跳过 + 下次打开重新校验」兜底。
/// </para>
/// </summary>
public static class ThumbnailCacheService
{
    /// <summary>默认容量上限：256 MiB（OQ-04 默认决策；测试通过内部小容量构造，不真实写满）。</summary>
    internal const long DefaultCapacityBytes = 256L * 1024 * 1024;

    /// <summary>旧静态入口使用的默认用途标识，保证旧调用与新的用途感知逻辑复用同一套实现。</summary>
    private const string DefaultPurpose = "default";

    private static readonly string CacheDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ImgLib",
        "thumbnails");

    /// <summary>测试可覆盖的缓存目录；生产环境始终为 null，仅使用 <see cref="CacheDir"/>。</summary>
    private static string? _cacheDirOverride;

    /// <summary>当前生效的容量上限；测试可通过内部方法缩小以验证 LRU。</summary>
    private static long _capacityBytes = DefaultCapacityBytes;

    /// <summary>限制本进程内的淘汰/删除竞争，避免同一文件被并发维护重复处理。</summary>
    private static readonly object MaintenanceLock = new();

    /// <summary>正在被读取（租约持有）的缓存文件集合，容量维护必须跳过这些项。</summary>
    private static readonly object LeaseLock = new();
    private static readonly HashSet<string> ActiveLeases = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 缩略图缓存目录路径。测试覆盖后返回临时目录，生产返回用户本地缓存目录。
    /// </summary>
    public static string CacheDirectory => _cacheDirOverride ?? CacheDir;

    private static string EffectiveCacheDirectory => _cacheDirOverride ?? CacheDir;

    // ───────────────────────────── 缓存键与文件名 ─────────────────────────────

    /// <summary>规范化来源路径：以完整路径为基准，Windows 下忽略大小写以让同一文件的不同写法命中同一前缀。</summary>
    private static string NormalizeSourcePath(string filePath)
    {
        string normalized;
        try
        {
            normalized = Path.GetFullPath(filePath);
        }
        catch
        {
            normalized = filePath;
        }

        return OperatingSystem.IsWindows() ? normalized.ToLowerInvariant() : normalized;
    }

    /// <summary>来源哈希前缀，作为缓存文件名可匹配前缀用于单项删除。</summary>
    private static string SourcePrefix(string filePath)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(NormalizeSourcePath(filePath)));
        return Convert.ToHexString(hash)[..16];
    }

    /// <summary>文件版本哈希：最后写入 UTC + 长度，任一变化都产生新的缓存身份。</summary>
    private static string VersionHash(DateTime lastWriteTimeUtc, long fileLength)
    {
        var raw = $"{lastWriteTimeUtc.Ticks}|{fileLength}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..16];
    }

    /// <summary>用途/尺寸哈希：用途与最大宽高共同决定，避免不同入口把尺寸不同的缩略图误认为同一项。</summary>
    private static string PurposeHash(string purpose, int maxWidth, int maxHeight)
    {
        var raw = $"{purpose}|{maxWidth}x{maxHeight}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..16];
    }

    /// <summary>构造缓存文件名：以来源前缀开头，后接版本与用途哈希。</summary>
    internal static string GetCacheFilePath(
        string filePath,
        DateTime lastWriteTimeUtc,
        long fileLength,
        string purpose,
        int maxWidth,
        int maxHeight)
    {
        string fileName =
            $"{SourcePrefix(filePath)}-{VersionHash(lastWriteTimeUtc, fileLength)}-{PurposeHash(purpose, maxWidth, maxHeight)}.png";
        return Path.Combine(EffectiveCacheDirectory, fileName);
    }

    // ───────────────────────────── 旧静态兼容入口 ─────────────────────────────

    /// <summary>
    /// 尝试从缓存获取缩略图路径。未命中或缓存损坏返回 null。
    /// 旧签名保留，作为默认用途包装；命中前会做完整解码校验，损坏项直接删除。
    /// </summary>
    public static string? TryGet(string filePath, DateTime lastWriteTimeUtc)
    {
        try
        {
            long length = GetExistingLength(filePath);
            var cacheFile = GetCacheFilePath(filePath, lastWriteTimeUtc, length, DefaultPurpose, 0, 0);
            if (!File.Exists(cacheFile))
                return null;

            if (ValidateCacheFile(cacheFile))
            {
                TouchCacheFile(cacheFile);
                return cacheFile;
            }

            // 缓存存在但不可解码：视为未命中并清理，调用方随后回退源图。
            TryDelete(cacheFile);
            return null;
        }
        catch
        {
            // 缓存异常留在边界内，不阻断源图浏览
            return null;
        }
    }

    /// <summary>
    /// 将缩略图 PNG 数据写入缓存。旧签名保留，作为默认用途包装。
    /// 写入使用「唯一 GUID 临时文件 + CreateNew」，写完校验后同目录原子发布，最后维护容量。
    /// </summary>
    public static void Save(string filePath, DateTime lastWriteTimeUtc, byte[] pngData)
    {
        long length = GetExistingLength(filePath);
        Save(filePath, lastWriteTimeUtc, length, DefaultPurpose, 0, 0, pngData);
    }

    /// <summary>获取缓存目录下所有文件（含临时文件）的总大小（字节）。</summary>
    public static long GetCacheSize()
    {
        try
        {
            if (!System.IO.Directory.Exists(EffectiveCacheDirectory))
                return 0;

            var dir = new DirectoryInfo(EffectiveCacheDirectory);
            return dir.EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// 删除指定来源路径的所有缓存项及其关联临时文件。
    /// 只按「来源哈希前缀」匹配删除，绝不遍历删除全部缓存，从而保证删 A 保 B。
    /// </summary>
    public static void Remove(string filePath)
    {
        try
        {
            if (!System.IO.Directory.Exists(EffectiveCacheDirectory))
                return;

            string prefix = SourcePrefix(filePath) + "-";
            foreach (var cacheFile in System.IO.Directory.EnumerateFiles(EffectiveCacheDirectory, "*", SearchOption.TopDirectoryOnly))
            {
                string name = Path.GetFileName(cacheFile);
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    TryDelete(cacheFile);
            }
        }
        catch
        {
            // 单项失效失败不影响其他项与主流程
        }
    }

    // ───────────────────────────── 用途感知写入 / 读取租约 ─────────────────────────────

    /// <summary>
    /// 用途感知保存。每次写入使用 <c>cacheFile + 唯一 GUID + .tmp</c> 的独立临时文件（CreateNew），
    /// 写完并完整解码校验后，在同目录原子发布；即使同一来源有多个写入者也不会共享临时名或发布半文件。
    /// </summary>
    internal static void Save(
        string filePath,
        DateTime lastWriteTimeUtc,
        long fileLength,
        string purpose,
        int maxWidth,
        int maxHeight,
        ReadOnlySpan<byte> pngData)
    {
        string? tempFile = null;
        try
        {
            if (pngData.Length == 0)
                return;

            System.IO.Directory.CreateDirectory(EffectiveCacheDirectory);

            var cacheFile = GetCacheFilePath(filePath, lastWriteTimeUtc, fileLength, purpose, maxWidth, maxHeight);
            tempFile = cacheFile + "." + Guid.NewGuid().ToString("N") + ".tmp";

            using (var stream = new FileStream(tempFile, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(pngData);
                stream.Flush(flushToDisk: true);
            }

            // 发布前校验，避免把不可解码的半成品暴露为命中项
            if (!ValidateCacheFile(tempFile))
            {
                TryDelete(tempFile);
                return;
            }

            File.Move(tempFile, cacheFile, overwrite: true);
            tempFile = null;

            // 发布即视为最近使用，再触发一次容量维护
            TouchCacheFile(cacheFile);
            MaintainCapacity();
        }
        catch
        {
            // 缓存写入失败不影响主流程
        }
        finally
        {
            if (tempFile is not null)
                TryDelete(tempFile);
        }
    }

    /// <summary>
    /// 尝试获取已校验的缓存文件读取租约。命中后持有文件流，读取期间容量维护不会淘汰该文件；
    /// 未命中或校验失败返回 null，并删除损坏项。调用方必须 <see cref="ThumbnailCacheLease.Dispose"/> 释放租约。
    /// </summary>
    internal static ThumbnailCacheLease? Acquire(
        string filePath,
        DateTime lastWriteTimeUtc,
        long fileLength,
        string purpose,
        int maxWidth,
        int maxHeight)
    {
        try
        {
            var cacheFile = GetCacheFilePath(filePath, lastWriteTimeUtc, fileLength, purpose, maxWidth, maxHeight);
            if (!File.Exists(cacheFile))
                return null;

            if (!ValidateCacheFile(cacheFile))
            {
                TryDelete(cacheFile);
                return null;
            }

            FileStream stream;
            try
            {
                stream = new FileStream(cacheFile, FileMode.Open, FileAccess.Read, FileShare.Read);
            }
            catch
            {
                return null;
            }

            var lease = new ThumbnailCacheLease(cacheFile, stream);
            RegisterLease(cacheFile);
            TouchCacheFile(cacheFile);
            return lease;
        }
        catch
        {
            return null;
        }
    }

    // ───────────────────────────── 容量维护（LRU） ─────────────────────────────

    /// <summary>
    /// 按缓存文件自身的 UTC 时间戳（最近使用顺序）维护容量：总量超过上限时从最旧开始淘汰，
    /// 跳过租约占用与删除失败项，任何失败都不影响源图浏览。
    /// </summary>
    internal static void MaintainCapacity()
    {
        lock (MaintenanceLock)
        {
            try
            {
                var dir = EffectiveCacheDirectory;
                if (!System.IO.Directory.Exists(dir))
                    return;

                var files = new DirectoryInfo(dir)
                    .GetFiles("*", SearchOption.TopDirectoryOnly)
                    .OrderBy(f => f.LastWriteTimeUtc)
                    .ToList();

                long total = 0;
                foreach (var file in files)
                    total += file.Length;

                if (total <= _capacityBytes)
                    return;

                foreach (var file in files)
                {
                    if (total <= _capacityBytes)
                        break;

                    // 正在被读取的缓存项不允许淘汰
                    if (IsLeased(file.FullName))
                        continue;

                    long size = file.Length;
                    if (TryDelete(file.FullName))
                        total -= size;
                }
            }
            catch
            {
                // 容量维护异常留在边界内
            }
        }
    }

    // ───────────────────────────── 测试用构造 ─────────────────────────────

    /// <summary>
    /// 测试专用：将缓存目录重定向到临时目录并设置容量上限，返回的作用域释放后恢复生产默认值。
    /// 测试必须在 using 作用域内调用，避免污染其他用例。
    /// </summary>
    internal static IDisposable UseTestConfiguration(string cacheDirectory, long capacityBytes = DefaultCapacityBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheDirectory);
        return new ThumbnailCacheTestScope(cacheDirectory, capacityBytes);
    }

    /// <summary>测试专用：仅调整当前容量上限（用于已经保存后再验证 LRU）。</summary>
    internal static void SetCapacityForTests(long capacityBytes)
        => _capacityBytes = capacityBytes;

    private sealed class ThumbnailCacheTestScope : IDisposable
    {
        private readonly string? _previousDirectory;
        private readonly long _previousCapacity;
        private int _disposed;

        internal ThumbnailCacheTestScope(string cacheDirectory, long capacityBytes)
        {
            _previousDirectory = _cacheDirOverride;
            _previousCapacity = _capacityBytes;
            _cacheDirOverride = cacheDirectory;
            _capacityBytes = capacityBytes;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            _cacheDirOverride = _previousDirectory;
            _capacityBytes = _previousCapacity;
        }
    }

    // ───────────────────────────── 内部工具 ─────────────────────────────

    private static long GetExistingLength(string filePath)
    {
        try
        {
            var info = new FileInfo(filePath);
            return info.Exists ? info.Length : 0;
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>完整解码校验：只有能被实际解码且尺寸有效的 PNG 才算命中，空文件/随机内容/截断均判为损坏。</summary>
    private static bool ValidateCacheFile(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var bitmap = SKBitmap.Decode(stream);
            return bitmap is not null && bitmap.Width > 0 && bitmap.Height > 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>更新缓存文件自身 UTC 时间为当前时刻，作为可跨进程持久化的最近使用标记。</summary>
    private static void TouchCacheFile(string path)
    {
        try
        {
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);
        }
        catch
        {
            // LRU 时间戳更新失败不影响读取
        }
    }

    private static void RegisterLease(string path)
    {
        lock (LeaseLock)
            ActiveLeases.Add(path);
    }

    internal static void UnregisterLease(string path)
    {
        lock (LeaseLock)
            ActiveLeases.Remove(path);
    }

    private static bool IsLeased(string path)
    {
        lock (LeaseLock)
            return ActiveLeases.Contains(path);
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch
        {
            // 跨进程占用/权限拒绝：跳过该项继续，不阻断其他淘汰
            return false;
        }
    }
}

/// <summary>
/// 缓存文件读取租约：持有期间文件流保持打开，容量维护据此跳过该文件，
/// 避免正在读取的有效项被淘汰。Dispose 关闭流并注销占用标记，可重复调用。
/// </summary>
internal sealed class ThumbnailCacheLease : IDisposable
{
    private readonly string _path;
    private FileStream? _stream;
    private int _disposed;

    internal ThumbnailCacheLease(string path, FileStream stream)
    {
        _path = path;
        _stream = stream;
    }

    /// <summary>缓存文件路径；租约存续期间该文件不会被容量维护删除。</summary>
    internal string Path => _path;

    /// <summary>打开的文件流；租约释放后不可再访问。</summary>
    internal FileStream Stream => _stream ?? throw new ObjectDisposedException(nameof(ThumbnailCacheLease));

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _stream?.Dispose();
        _stream = null;
        ThumbnailCacheService.UnregisterLease(_path);
    }
}
