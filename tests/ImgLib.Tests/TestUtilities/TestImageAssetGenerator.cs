using SkiaSharp;

namespace ImgLib.Tests.TestUtilities;

/// <summary>
/// 以固定像素和固定编码参数生成测试图片，不依赖开发机上的私人照片或外部下载。
/// </summary>
public static class TestImageAssetGenerator
{
    private static readonly byte[] CorruptContent =
    [
        0x00, 0x01, 0x02, 0x03, 0x49, 0x6D, 0x67, 0x4C,
        0x69, 0x62, 0x2D, 0x64, 0x65, 0x74, 0x65, 0x72,
        0x6D, 0x69, 0x6E, 0x69, 0x73, 0x74, 0x69, 0x63,
        0x2D, 0x63, 0x6F, 0x72, 0x72, 0x75, 0x70, 0x74
    ];

    public static string CreateJpeg(string path) => Encode(path, SKEncodedImageFormat.Jpeg, 85, transparent: false);

    public static string CreatePng(string path) => Encode(path, SKEncodedImageFormat.Png, 100, transparent: false);

    /// <summary>生成指定尺寸的纯色 PNG，用于验证按用途缩放得到不同尺寸的缩略图。</summary>
    public static string CreatePng(string path, int width, int height)
        => Encode(path, SKEncodedImageFormat.Png, 100, transparent: false, width, height);

    public static string CreateTransparentPng(string path) => Encode(path, SKEncodedImageFormat.Png, 100, transparent: true);

    public static string CreateCorruptImage(string path)
    {
        WriteNewFile(path, CorruptContent);
        return path;
    }

    public static string CreateTruncatedPng(string path)
    {
        string completePath = path + ".complete";
        CreatePng(completePath);
        byte[] complete = File.ReadAllBytes(completePath);
        File.Delete(completePath);

        // 保留 PNG 文件头和部分数据块，确保样本不是仅凭扩展名被判坏。
        int truncatedLength = Math.Max(16, complete.Length / 3);
        WriteNewFile(path, complete[..truncatedLength]);
        return path;
    }

    private static string Encode(
        string path,
        SKEncodedImageFormat format,
        int quality,
        bool transparent,
        int width = 12,
        int height = 10)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        bitmap.Erase(transparent ? SKColors.Transparent : new SKColor(32, 96, 160));

        // 固定色块同时提供可辨识的像素、JPEG 压缩内容和 PNG 透明区（仅在尺寸足够时写入）。
        if (width > 3 && height > 3)
        {
            bitmap.SetPixel(2, 2, new SKColor(240, 40, 32, 255));
            bitmap.SetPixel(3, 2, new SKColor(240, 40, 32, 255));
            bitmap.SetPixel(2, 3, new SKColor(240, 40, 32, 255));
            bitmap.SetPixel(3, 3, new SKColor(240, 40, 32, 255));
        }

        if (width > 8 && height > 6)
            bitmap.SetPixel(8, 6, new SKColor(24, 220, 80, 255));

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, quality);
        if (data is null || data.Size == 0)
            throw new InvalidOperationException("确定性测试图片编码失败。");

        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            data.SaveTo(stream);
            stream.Flush(flushToDisk: true);
        }

        return path;
    }

    private static void WriteNewFile(string path, byte[] content)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(content);
        stream.Flush(flushToDisk: true);
    }
}
