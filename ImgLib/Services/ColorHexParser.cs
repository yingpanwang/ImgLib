using ImgLib.Models;

namespace ImgLib.Services;

/// <summary>
/// 统一解析用户可编辑的十六进制颜色，非法输入只产生解析失败，不泄漏格式化异常。
/// </summary>
internal static class ColorHexParser
{
    /// <summary>
    /// 仅接受带单个井号的 #RGB、#RRGGBB 和 #AARRGGBB；不隐式接受空白或其他框架颜色语法。
    /// </summary>
    public static bool TryParse(string? text, out ArgbColor color)
    {
        color = default;
        if (text is null || text.Length is not (4 or 7 or 9) || text[0] != '#')
            return false;

        if (text.Length == 4)
        {
            if (!TryParseNibble(text[1], out byte r) ||
                !TryParseNibble(text[2], out byte g) ||
                !TryParseNibble(text[3], out byte b))
                return false;

            // 简写的每个半字节扩展为完整通道，例如 #1aF 等价于 #11aaFF。
            color = new ArgbColor(byte.MaxValue, (byte)(r * 17), (byte)(g * 17), (byte)(b * 17));
            return true;
        }

        byte alpha = byte.MaxValue;
        if (text.Length == 9 && !TryParseByte(text, 1, out alpha))
            return false;

        int rgbOffset = text.Length == 9 ? 3 : 1;
        if (!TryParseByte(text, rgbOffset, out byte red) ||
            !TryParseByte(text, rgbOffset + 2, out byte green) ||
            !TryParseByte(text, rgbOffset + 4, out byte blue))
            return false;

        color = new ArgbColor(alpha, red, green, blue);
        return true;
    }

    /// <summary>
    /// 解析失败时返回调用方按文本、阴影或边框用途指定的逻辑回退色。
    /// </summary>
    public static ArgbColor ParseOrFallback(string? text, ArgbColor fallback)
        => TryParse(text, out ArgbColor color) ? color : fallback;

    private static bool TryParseByte(string text, int start, out byte value)
    {
        value = 0;
        if (!TryParseNibble(text[start], out byte high) || !TryParseNibble(text[start + 1], out byte low))
            return false;

        value = (byte)((high << 4) | low);
        return true;
    }

    private static bool TryParseNibble(char character, out byte value)
    {
        value = character switch
        {
            >= '0' and <= '9' => (byte)(character - '0'),
            >= 'a' and <= 'f' => (byte)(character - 'a' + 10),
            >= 'A' and <= 'F' => (byte)(character - 'A' + 10),
            _ => byte.MaxValue,
        };
        return value != byte.MaxValue;
    }
}
