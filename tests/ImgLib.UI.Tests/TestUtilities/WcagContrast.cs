using Avalonia.Media;

namespace ImgLib.UI.Tests.TestUtilities;

/// <summary>
/// WCAG 2.x 对比度计算（相对亮度 + 对比度比值）。纯数学实现，便于在测试中对语义令牌做可达性断言。
/// 公式参考 W3C WCAG 2.2 §Relative luminance / §Contrast ratio。
/// </summary>
public static class WcagContrast
{
    /// <summary>单个 sRGB 通道（0–255）转为线性光强。</summary>
    public static double ChannelToLinear(byte channel)
    {
        double c = channel / 255.0;
        return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    /// <summary>颜色相对亮度（忽略 alpha，按不透明处理）。</summary>
    public static double RelativeLuminance(Color color)
    {
        return 0.2126 * ChannelToLinear(color.R)
             + 0.7152 * ChannelToLinear(color.G)
             + 0.0722 * ChannelToLinear(color.B);
    }

    /// <summary>两色的 WCAG 对比度比值，范围 [1, 21]。</summary>
    public static double Ratio(Color foreground, Color background)
    {
        double l1 = RelativeLuminance(foreground);
        double l2 = RelativeLuminance(background);
        double lighter = Math.Max(l1, l2);
        double darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    /// <summary>把颜色格式化为 #RRGGBB（供测试名/日志中显示实测值）。</summary>
    public static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";
}
