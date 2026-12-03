namespace ImgLib;

/// <summary>
/// JSON 序列化源生成上下文，用于 AOT 编译支持。
/// 包含 ImgLib 项目中所有需要通过 JSON 序列化/反序列化的类型。
/// </summary>
[JsonSourceGenerationOptions(
    WriteIndented = false,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ExifInfo))]
[JsonSerializable(typeof(NikonExifInfo))]
// EXIF 自定义字段映射使用 Dictionary<string,string>；登记于此以便核心层在 AOT 下
// 通过源生成的 JsonTypeInfo 反序列化，避免回退到反射式泛型反序列化。
[JsonSerializable(typeof(Dictionary<string, string>))]
public partial class ImgLibJsonContext : JsonSerializerContext
{
}
