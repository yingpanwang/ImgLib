using SkiaSharp;

namespace ImgLib.AotSmoke;

/// <summary>图片探测工具：读取真实编码格式、解码像素，供断言使用。</summary>
internal static class ImageProbe
{
    /// <summary>读取文件的实际编码格式（不依赖文件扩展名）。</summary>
    public static SKEncodedImageFormat GetEncodedFormat(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using SKCodec codec = SKCodec.Create(stream)
            ?? throw new SmokeAssertionException($"无法将输出识别为有效图片：{path}");
        return codec.EncodedFormat;
    }

    /// <summary>完整解码文件为位图；失败即断言失败。</summary>
    public static SKBitmap Decode(string path)
    {
        return SKBitmap.Decode(path)
            ?? throw new SmokeAssertionException($"输出图片无法完整解码：{path}");
    }

    /// <summary>判断颜色是否接近蓝色背景（允许 JPEG 压缩误差）。</summary>
    public static bool IsBlueish(SKColor color)
        => color.Blue > 110 && color.Red < 120 && color.Green < 170;

    /// <summary>判断颜色是否接近纯黑（用于识别"透明黑填充"缺陷）。</summary>
    public static bool IsNearBlack(SKColor color)
        => color.Red < 18 && color.Green < 18 && color.Blue < 18;

    /// <summary>统计输出目录中是否残留任何导出临时文件（.tmp 或 .imglib- 前缀）。</summary>
    public static IReadOnlyList<string> FindTemporaryResidue(string directory)
    {
        if (!Directory.Exists(directory))
            return Array.Empty<string>();

        return Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly)
            .Where(path =>
            {
                string name = Path.GetFileName(path);
                return name.StartsWith(".imglib-", StringComparison.Ordinal)
                    || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);
            })
            .ToArray();
    }
}
