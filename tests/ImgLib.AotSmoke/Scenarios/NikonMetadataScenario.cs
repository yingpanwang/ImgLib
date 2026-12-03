using ImgLib.Models;
using ImgLib.Services;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.Exif.Makernotes;

namespace ImgLib.AotSmoke;

/// <summary>
/// 场景 2：验证 Nikon 专用字段解析与模板格式化语义。
/// 说明：仓库当前未附带真实 NEF 二进制样本（见 tests/Assets/ATTRIBUTION.txt），
/// 因此通过 MetadataExtractor 的真实目录对象注入方式来驱动生产 NikonExifInfo 的字段访问器，
/// 覆盖"字段可读 + 模板无残留 + 与预览替换一致"；真实 NEF 二进制解码仍属待补样本项。
/// </summary>
internal static class NikonMetadataScenario
{
    public static Task RunAsync(string root)
    {
        // ── 2a. 工厂路径：.nef 必须判定为 Nikon 类型，非 NEF 不得伪造 Nikon。 ──
        string nefPath = Path.Combine(root, "sample.nef");
        string jpgPath = Path.Combine(root, "sample.jpg");

        ImageFile nefFile = ImageFile.GetImageFile(nefPath);
        SmokeRunner.Require(
            nefFile.Exif is NikonExifInfo,
            $"ImageFile.GetImageFile(.nef) 的 Exif 应为 NikonExifInfo，实际 {nefFile.Exif?.GetType().Name}。");
        SmokeRunner.Require(
            ImageFile.GetImageFile(jpgPath).Exif is not NikonExifInfo,
            "非 NEF 来源不得被伪造为 Nikon 元数据。");
        Console.WriteLine("[信息] 工厂对 .nef 产出 Nikon 类型，对 .jpg 保持通用类型。");

        // ── 2b. 注入真实元数据目录，验证 Nikon 专用字段可读取。 ──
        var ifd0 = new ExifIfd0Directory();
        ifd0.Set(ExifDirectoryBase.TagMake, "NIKON CORPORATION");
        ifd0.Set(ExifDirectoryBase.TagModel, "NIKON Z 6_2");

        var nikon = new NikonType2MakernoteDirectory();
        nikon.Set(NikonType2MakernoteDirectory.TagImageCount, "12345");
        // LensType 为 Nikon 位标志字段，写入数值才能走真实描述器解析。
        nikon.Set(NikonType2MakernoteDirectory.TagLensType, 0x02);

        // 通过 record 拷贝构造把注入的 Metadata 带入生产 NikonExifInfo，无需反射、AOT 友好。
        var injected = new InjectedExifInfo([ifd0, nikon]);
        var nikonExif = new NikonExifInfo(injected);

        SmokeRunner.Require(
            nikonExif.ShutterCount == "12345",
            $"Nikon ShutterCount 应读取为 12345，实际 {nikonExif.ShutterCount ?? "<null>"}。");
        SmokeRunner.RequireNotEmpty(nikonExif.LensType, "Nikon LensType 应可读取，实际为空。");
        SmokeRunner.Require(nikonExif.Make == "NIKON CORPORATION", "通用字段 Make 应一致可读。");
        Console.WriteLine($"[信息] Nikon 字段：ShutterCount={nikonExif.ShutterCount}, LensType={nikonExif.LensType}");

        // ── 2c. 模板格式化：占位符无残留，且与预览替换字典结果一致。 ──
        IReadOnlyDictionary<string, string?> replacements = nikonExif.GetTemplateReplacements();
        SmokeRunner.Require(
            replacements.TryGetValue("ShutterCount", out string? sc) && sc == "12345",
            "GetTemplateReplacements 应包含 ShutterCount=12345。");
        SmokeRunner.Require(
            replacements.ContainsKey("LensType"),
            "GetTemplateReplacements 应包含 Nikon 专用 LensType。");

        string template = "快门={ShutterCount};镜头={LensType}";
        string formatted = WatermarkTemplateFormatter.Format(template, nikonExif);
        SmokeRunner.Require(
            !formatted.Contains('{') && !formatted.Contains("ShutterCount", StringComparison.Ordinal),
            $"模板格式化后不得残留占位符：{formatted}");
        SmokeRunner.Require(
            formatted.Contains("12345", StringComparison.Ordinal),
            $"模板格式化后应包含快门次数：{formatted}");

        // 与"预览格式化"使用同一替换字典手动替换的结果必须一致。
        string manual = template
            .Replace("{ShutterCount}", replacements["ShutterCount"] ?? "N/A", StringComparison.Ordinal)
            .Replace("{LensType}", replacements["LensType"] ?? "N/A", StringComparison.Ordinal);
        SmokeRunner.Require(
            formatted == manual,
            $"导出模板结果应与预览替换一致：导出“{formatted}” vs 预览“{manual}”。");

        Console.WriteLine($"[信息] 模板格式化：{formatted}");

        return Task.CompletedTask;
    }

    /// <summary>
    /// 允许向 ExifInfo 受保护的 Metadata 入口注入内存目录的 Smoke 专用子类。
    /// 仅用于验证，不进入产品代码；record 拷贝构造会把 Metadata 带入 NikonExifInfo。
    /// </summary>
    private sealed record InjectedExifInfo : ExifInfo
    {
        public InjectedExifInfo(IReadOnlyList<MetadataExtractor.Directory> directories)
            : base("injected-smoke-only.bin")
        {
            Metadata = new Lazy<IReadOnlyList<MetadataExtractor.Directory>>(
                () => directories,
                LazyThreadSafetyMode.ExecutionAndPublication);
        }
    }
}
