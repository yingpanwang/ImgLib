namespace ImgLib.UI.Services.Export;

/// <summary>
/// 一次导出使用的冻结设置。内部保存私有水印深拷贝，并通过 <see cref="CreateOptionsCopy"/> 提供给 worker。
/// </summary>
internal sealed record ExportSettingsSnapshot
{
    private readonly ImageGenerateOption _options;

    internal ExportSettingsSnapshot(
        ExportFormat format,
        int jpegQuality,
        ImageGenerateOption options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // 未知枚举值与未知设置索引都安全回退 JPEG，避免把无法识别的值传入编码器。
        Format = ExportFormatRules.Normalize(format);
        JpegQuality = Math.Clamp(jpegQuality, 1, 100);
        _options = CloneOptions(options);
    }

    internal ExportFormat Format { get; }
    internal int JpegQuality { get; }
    internal string Extension => ExportFormatRules.GetExtension(Format);

    internal static ExportSettingsSnapshot FromSystemSettings(
        int defaultOutputFormatIndex,
        int jpegQuality,
        ImageGenerateOption options)
        => new(ExportFormatRules.FromSettingsIndex(defaultOutputFormatIndex), jpegQuality, options);

    internal ImageGenerateOption CreateOptionsCopy() => CloneOptions(_options);

    internal ExportSettingsSnapshot WithFormat(ExportFormat format)
        => new(format, JpegQuality, _options);

    private static ImageGenerateOption CloneOptions(ImageGenerateOption source)
    {
        var clone = new ImageGenerateOption(source.Scale)
        {
            CornerRadius = source.CornerRadius,
            BlurSigma = source.BlurSigma,
            ShadowOffsetX = source.ShadowOffsetX,
            ShadowOffsetY = source.ShadowOffsetY,
            ShadowSigma = source.ShadowSigma,
            EnablePreviewDownsampling = source.EnablePreviewDownsampling,
            UsePreviewPercentMode = source.UsePreviewPercentMode,
            PreviewMaxDimension = source.PreviewMaxDimension,
            PreviewMaxPercent = source.PreviewMaxPercent,
        };

        // WatermarkTextItem.Clone 已覆盖全部文本、阴影、定位与平铺字段；这里再复制列表容器本身。
        foreach (WatermarkTextItem item in source.WatermarkTexts ?? [])
        {
            if (item is null)
                throw new ArgumentException("水印文本列表不得包含空项。", nameof(source));
            clone.WatermarkTexts.Add(item.Clone());
        }

        return clone;
    }
}

internal static class ExportFormatRules
{
    internal static ExportFormat Normalize(ExportFormat format)
        => format == ExportFormat.Png ? ExportFormat.Png : ExportFormat.Jpeg;

    internal static ExportFormat FromSettingsIndex(int index)
        => index == 1 ? ExportFormat.Png : ExportFormat.Jpeg;

    internal static string GetExtension(ExportFormat format)
        => Normalize(format) == ExportFormat.Png ? ".png" : ".jpg";

    /// <summary>
    /// 仅识别用户在保存路径中显式给出的 JPEG/PNG 扩展名；其他扩展名交由调用方采用默认格式并修正后缀。
    /// </summary>
    internal static bool TryGetExplicitFormat(string path, out ExportFormat format)
    {
        string extension = Path.GetExtension(path);
        if (extension.Equals(".png", StringComparison.OrdinalIgnoreCase))
        {
            format = ExportFormat.Png;
            return true;
        }

        if (extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase))
        {
            format = ExportFormat.Jpeg;
            return true;
        }

        format = ExportFormat.Jpeg;
        return false;
    }
}
