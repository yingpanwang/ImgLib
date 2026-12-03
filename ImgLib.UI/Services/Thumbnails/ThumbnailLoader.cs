using Avalonia.Media.Imaging;
using ImgLib.Services;
using SkiaSharp;

namespace ImgLib.UI.Services.Thumbnails;

/// <summary>
/// 共享缩略图加载器：主列表与导出对话框共用同一份解码、缩放回退、缓存校验和错误语义。
/// <para>
/// 资源所有权：返回的 <see cref="Bitmap"/> 由调用方（列表项/对话框项）拥有并在替换或 Dispose 时释放；
/// 本类内部创建的 <see cref="SKBitmap"/>、<see cref="SKImage"/>、<see cref="SKData"/> 均在作用域内释放。
/// 缓存读写异常全部留在缓存边界内，缓存失败不阻断源图缩略图的正常返回。
/// </para>
/// <para>
/// 并发边界：单次调用在后台线程完成；同一列表项的任务唯一性由上层每实例 <c>Lazy&lt;Task&lt;Bitmap?&gt;&gt;</c> 保证，
/// 本类不承担去重职责。
/// </para>
/// </summary>
internal static class ThumbnailLoader
{
    /// <summary>
    /// 按请求加载缩略图。缓存命中走租约保护读取；未命中则缩放解码源图、物化 PNG、
    /// 在本次后台任务内同步写缓存（不再 fire-and-forget），再从物化数据构造独立位图返回。
    /// </summary>
    internal static Task<Bitmap?> LoadAsync(ThumbnailRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(() => Load(request, cancellationToken), cancellationToken);
    }

    private static Bitmap? Load(ThumbnailRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(request.FilePath) || !File.Exists(request.FilePath))
            return null;

        cancellationToken.ThrowIfCancellationRequested();

        // 1. 缓存命中：在租约保护下读取，避免读取期间被容量维护淘汰；缓存异常降级到源图。
        try
        {
            using var lease = ThumbnailCacheService.Acquire(
                request.FilePath,
                request.LastWriteTimeUtc,
                request.FileLength,
                request.Purpose,
                request.MaxWidth,
                request.MaxHeight);

            if (lease is not null)
            {
                // 先把缓存文件完整读入内存，再释放租约；位图从独立内存流构造，不依赖文件句柄生命周期。
                byte[] cacheBytes;
                using (lease)
                {
                    using var buffer = new MemoryStream();
                    lease.Stream.CopyTo(buffer);
                    cacheBytes = buffer.ToArray();
                }

                return new Bitmap(new MemoryStream(cacheBytes, writable: false));
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // 缓存读取失败不影响源图加载
        }

        cancellationToken.ThrowIfCancellationRequested();

        // 2. 从源图缩放解码并物化 PNG 字节
        byte[] pngBytes = DecodeThumbnail(request, cancellationToken);

        // 3. 在已处于后台的加载任务内同步写缓存（异常留在缓存边界内）
        try
        {
            ThumbnailCacheService.Save(
                request.FilePath,
                request.LastWriteTimeUtc,
                request.FileLength,
                request.Purpose,
                request.MaxWidth,
                request.MaxHeight,
                pngBytes);
        }
        catch
        {
            // 缓存写入失败不影响本次缩略图返回
        }

        // 4. 从物化的 PNG 构造独立位图，与写入缓存的内容一致，避免再次解码源图
        return new Bitmap(new MemoryStream(pngBytes, writable: false));
    }

    /// <summary>
    /// 使用 SKCodec 读取头部尺寸后按「最大宽高 + 保持比例」缩放解码；不支持缩放解码的格式回退全图缩放。
    /// 返回可写入缓存的 PNG 字节；解码失败抛异常，由上层映射为空缩略图。
    /// </summary>
    private static byte[] DecodeThumbnail(ThumbnailRequest request, CancellationToken cancellationToken)
    {
        using var sourceStream = File.OpenRead(request.FilePath);
        using var codec = SKCodec.Create(sourceStream)
            ?? throw new InvalidDataException("无法解码图像：" + request.FilePath);

        cancellationToken.ThrowIfCancellationRequested();

        int srcWidth = codec.Info.Width;
        int srcHeight = codec.Info.Height;
        if (srcWidth <= 0 || srcHeight <= 0)
            throw new InvalidDataException("图像尺寸无效：" + request.FilePath);

        ComputeTargetSize(srcWidth, srcHeight, request.MaxWidth, request.MaxHeight, out int dstWidth, out int dstHeight);
        var targetInfo = new SKImageInfo(dstWidth, dstHeight);

        // 优先请求 codec 直接解码到目标尺寸；不支持的格式回退全图缩放。
        SKBitmap? decoded = null;
        try
        {
            decoded = SKBitmap.Decode(codec, targetInfo);
        }
        catch
        {
            decoded = null;
        }

        decoded ??= DecodeFullThenResize(request.FilePath, dstWidth, dstHeight);
        if (decoded is null)
            throw new InvalidDataException("无法缩放图像：" + request.FilePath);

        using (decoded)
        using (var image = SKImage.FromBitmap(decoded))
        using (var pngData = image.Encode(SKEncodedImageFormat.Png, 90))
        {
            if (pngData is null || pngData.Size == 0)
                throw new InvalidDataException("缩略图编码失败：" + request.FilePath);

            using var memory = new MemoryStream();
            pngData.SaveTo(memory);
            return memory.ToArray();
        }
    }

    /// <summary>按最大宽高计算等比目标尺寸；宽高任一端 ≤0 时视为该方向不限制，最终不超过原图。</summary>
    private static void ComputeTargetSize(int srcWidth, int srcHeight, int maxWidth, int maxHeight, out int dstWidth, out int dstHeight)
    {
        float scaleW = maxWidth > 0 ? (float)maxWidth / srcWidth : float.MaxValue;
        float scaleH = maxHeight > 0 ? (float)maxHeight / srcHeight : float.MaxValue;
        float scale = Math.Min(scaleW, scaleH);
        if (float.IsNaN(scale) || scale <= 0f)
            scale = 1f;
        if (scale > 1f)
            scale = 1f;

        dstWidth = Math.Max(1, (int)(srcWidth * scale));
        dstHeight = Math.Max(1, (int)(srcHeight * scale));
    }

    /// <summary>回退方案：全图解码后缩放到目标尺寸（用于 SKCodec 不支持缩放解码的格式）。</summary>
    private static SKBitmap? DecodeFullThenResize(string path, int dstWidth, int dstHeight)
    {
        using var stream = File.OpenRead(path);
        using var full = SKBitmap.Decode(stream);
        if (full is null)
            return null;

        return full.Resize(
            new SKImageInfo(dstWidth, dstHeight),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
    }
}
