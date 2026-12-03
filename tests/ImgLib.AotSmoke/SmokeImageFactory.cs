using SkiaSharp;

namespace ImgLib.AotSmoke;

/// <summary>
/// 为 Smoke 宿主程序生成确定性测试图片，不引用测试工程、不依赖开发机私人照片。
/// 所有图片在临时目录内按固定像素生成。
/// </summary>
internal static class SmokeImageFactory
{
    /// <summary>固定损坏字节序列：不是任何可解码图片格式。</summary>
    private static readonly byte[] CorruptContent =
    [
        0x00, 0x01, 0x02, 0x03, 0x49, 0x6D, 0x67, 0x4C,
        0x69, 0x62, 0x2D, 0x41, 0x6F, 0x74, 0x43, 0x6F,
        0x72, 0x72, 0x75, 0x70, 0x74, 0x21,
    ];

    /// <summary>生成"蓝色背景 + 中央红色块"的 JPEG，用于验证零虚化时四角显示背景而非黑。</summary>
    public static string CreateSceneJpeg(string path, int width = 160, int height = 120)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        // 整图为蓝背景，中央叠加红块，便于同时判断背景与前景。
        bitmap.Erase(new SKColor(32, 96, 160));
        int left = width / 3, top = height / 3, right = width * 2 / 3, bottom = height * 2 / 3;
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint { Color = new SKColor(220, 40, 32) })
        {
            canvas.DrawRect(new SKRect(left, top, right, bottom), paint);
        }

        return Encode(bitmap, path, SKEncodedImageFormat.Jpeg, 95);
    }

    /// <summary>生成包含确定性噪声纹理的 JPEG，用于判断不同质量参数是否带来真实体积差异。</summary>
    public static string CreateNoiseJpeg(string path, int width = 200, int height = 160)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                // 确定性的伪随机纹理：无外部依赖，且高频内容对质量参数敏感。
                int seed = (x * 73856093) ^ (y * 19349663);
                byte r = (byte)(seed & 0xFF);
                byte g = (byte)((seed >> 8) & 0xFF);
                byte b = (byte)((seed >> 16) & 0xFF);
                bitmap.SetPixel(x, y, new SKColor(r, g, b));
            }
        }

        return Encode(bitmap, path, SKEncodedImageFormat.Jpeg, 95);
    }

    /// <summary>生成普通 PNG。</summary>
    public static string CreatePng(string path, int width = 80, int height = 60)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        bitmap.Erase(new SKColor(40, 140, 90));
        return Encode(bitmap, path, SKEncodedImageFormat.Png, 100);
    }

    /// <summary>生成"透明边框 + 中央不透明块"的 PNG，用于验证 PNG 真实保留透明区。</summary>
    public static string CreateTransparentPng(string path, int width = 64, int height = 48)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        bitmap.Erase(SKColors.Transparent);
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint { Color = new SKColor(200, 60, 40, 255) })
        {
            canvas.DrawRect(new SKRect(width / 4f, height / 4f, width * 3 / 4f, height * 3 / 4f), paint);
        }

        return Encode(bitmap, path, SKEncodedImageFormat.Png, 100);
    }

    /// <summary>写入固定损坏内容（扩展名可为 .jpg，以验证"扩展名合法但内容损坏"必须失败）。</summary>
    public static string CreateCorrupt(string path)
    {
        File.WriteAllBytes(path, CorruptContent);
        return path;
    }

    private static string Encode(SKBitmap bitmap, string path, SKEncodedImageFormat format, int quality)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, quality);
        if (data is null || data.Size == 0)
            throw new InvalidOperationException($"确定性 Smoke 图片编码失败：{path}");

        using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            data.SaveTo(stream);
            stream.Flush(flushToDisk: true);
        }

        return path;
    }
}
