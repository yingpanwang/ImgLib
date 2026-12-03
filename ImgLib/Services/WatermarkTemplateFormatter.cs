using ImgLib.Models;

namespace ImgLib.Services;

/// <summary>
/// 为旧渲染、新管线和界面预览提供一致的 EXIF 占位符替换语义。
/// </summary>
internal static class WatermarkTemplateFormatter
{
    internal static string Format(string? template, ExifInfo exif)
    {
        ArgumentNullException.ThrowIfNull(exif);
        return Format(template, exif.GetTemplateReplacements());
    }

    internal static string Format(
        string? template,
        IReadOnlyDictionary<string, string?> replacements)
    {
        ArgumentNullException.ThrowIfNull(replacements);
        if (string.IsNullOrEmpty(template))
            return string.Empty;

        // 每个文本只取得一次替换快照；后续字典变化不会改变本次正在格式化的内容。
        KeyValuePair<string, string?>[] snapshot = replacements.ToArray();
        string result = template;
        foreach (var pair in snapshot)
        {
            result = result.Replace($"{{{pair.Key}}}", pair.Value ?? "N/A", StringComparison.Ordinal);
        }
        return result;
    }
}
