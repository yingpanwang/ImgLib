using ImgLib.Internal;

namespace ImgLib;

public sealed partial class ImageService
{
    /// <summary>
    /// 按最大边长降采样。输入位图始终由原所有者释放；无需缩放时返回并借用 <paramref name="original"/>，
    /// 接收方不得重复释放；实际缩放时返回新实例，由接收方负责释放。
    /// </summary>
    /// <param name="original">尺寸有效且仍由原调用方拥有的图片。</param>
    /// <param name="value">有限正数；百分比模式范围为 0（不含）至 100（含），否则表示目标最大边长。</param>
    /// <param name="isPercent">true 表示百分比，false 表示具体边长。</param>
    /// <returns>原实例或尺寸至少为 1×1 的新实例，所有权规则见方法注释。</returns>
    public static SKBitmap DownsampleImage(SKBitmap original, float value, bool isPercent = false)
    {
        ArgumentNullException.ThrowIfNull(original);
        if (original.Width <= 0 || original.Height <= 0)
            throw new ArgumentException("输入位图必须具有正数宽高。", nameof(original));
        if (!float.IsFinite(value) || value <= 0)
            throw new ArgumentOutOfRangeException(nameof(value), value, "降采样值必须为有限正数。");
        if (isPercent && value > 100f)
            throw new ArgumentOutOfRangeException(nameof(value), value, "降采样百分比不得超过 100。");

        int maxDimension = Math.Max(original.Width, original.Height);
        double requestedDimension = isPercent
            ? (double)value * maxDimension / 100d
            : value;

        if (!double.IsFinite(requestedDimension) || requestedDimension <= 0)
            throw new ArgumentOutOfRangeException(nameof(value), value, "目标尺寸无效。");

        // 固定尺寸大于原图时沿用旧行为：不放大，直接借用原实例。
        if (requestedDimension >= maxDimension)
            return original;
        if (requestedDimension < 1d)
            throw new ArgumentOutOfRangeException(nameof(value), value, "降采样后的目标边长至少为 1 像素。");

        int targetDimension = (int)requestedDimension;
        double scale = (double)targetDimension / maxDimension;
        int resizedWidth = Math.Max(1, (int)(original.Width * scale));
        int resizedHeight = Math.Max(1, (int)(original.Height * scale));

        return original.Resize(
            new SKImageInfo(resizedWidth, resizedHeight),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None))
            ?? throw new InvalidOperationException("无法创建降采样位图。");
    }

    /// <summary>
    /// 内部调用显式携带返回位图所有权，避免借用原图时被 using 重复释放。
    /// </summary>
    internal static BitmapOwnership<SKBitmap> DownsampleImageWithOwnership(
        SKBitmap original, float value, bool isPercent = false)
    {
        SKBitmap result = DownsampleImage(original, value, isPercent);
        return ReferenceEquals(result, original)
            ? BitmapOwnership<SKBitmap>.Borrowed(result)
            : BitmapOwnership<SKBitmap>.Owned(result);
    }
}

public static class ImgLibSKBitmapExtensions
{
    /// <summary>
    /// 降采样扩展入口。原图由原所有者释放；同实例结果仅可借用，新实例结果由接收方释放。
    /// </summary>
    public static SKBitmap DownsampleImage(this SKBitmap original, float value, bool isPercent = false) =>
        ImageService.DownsampleImage(original, value, isPercent);
}
