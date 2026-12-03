namespace ImgLib.Models;

/// <summary>
/// 按真实文件来源创建元数据类型，避免不同图片入口对 Nikon 专用字段作出不同判断。
/// </summary>
internal static class ExifInfoFactory
{
    internal static ExifInfo Create(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        // 只有 NEF 使用 Nikon 专用目录；其他 RAW 品牌不能被伪造为 Nikon。
        return string.Equals(System.IO.Path.GetExtension(filePath), ".nef", StringComparison.OrdinalIgnoreCase)
            ? new NikonExifInfo(filePath)
            : new ExifInfo(filePath);
    }
}
