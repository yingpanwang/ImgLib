using System.Reflection;
using ImgLib.Models;
using MetadataExtractor.Formats.Exif;
using MetadataExtractor.Formats.Exif.Makernotes;

namespace ImgLib.Tests.TestDoubles;

/// <summary>
/// 通过受保护的元数据入口注入内存目录；基路径仅满足既有构造函数，不会被读取。
/// </summary>
public sealed record ExifMetadataTestDouble : ExifInfo
{
    public ExifMetadataTestDouble(IReadOnlyList<MetadataExtractor.Directory> directories)
        : base("unused-exif-test-double.bin")
    {
        ArgumentNullException.ThrowIfNull(directories);
        Metadata = CreateLazy(directories);
    }

    private static Lazy<IReadOnlyList<MetadataExtractor.Directory>> CreateLazy(
        IReadOnlyList<MetadataExtractor.Directory> directories)
    {
        return new Lazy<IReadOnlyList<MetadataExtractor.Directory>>(
            () => directories,
            LazyThreadSafetyMode.ExecutionAndPublication);
    }
}

public static class MetadataDirectoryTestDoubles
{
    public static ExifIfd0Directory CreateCommonDirectory(
        string make = "TEST CAMERA",
        string model = "DETERMINISTIC MODEL")
    {
        var directory = new ExifIfd0Directory();
        directory.Set(ExifDirectoryBase.TagMake, make);
        directory.Set(ExifDirectoryBase.TagModel, model);
        return directory;
    }

    public static NikonType2MakernoteDirectory CreateNikonDirectory(
        string shutterCount = "12345",
        int lensType = 0x02)
    {
        var directory = new NikonType2MakernoteDirectory();
        directory.Set(NikonType2MakernoteDirectory.TagImageCount, shutterCount);
        // LensType 是 Nikon 位标志字段；写入数值才能走真实描述器的兼容解析路径。
        directory.Set(NikonType2MakernoteDirectory.TagLensType, lensType);
        return directory;
    }

    public static NikonExifInfo CreateNikonExif(params MetadataExtractor.Directory[] directories)
    {
        ArgumentNullException.ThrowIfNull(directories);
        var result = new NikonExifInfo("unused-nikon-test-double.nef");

        // 仅限测试替身：NikonExifInfo 是既有 sealed 公共记录，反射注入避免为测试改变产品继承契约。
        PropertyInfo metadataProperty = typeof(ExifInfo).GetProperty(
            "Metadata",
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("未找到 ExifInfo 元数据注入点。");
        metadataProperty.SetValue(
            result,
            new Lazy<IReadOnlyList<MetadataExtractor.Directory>>(
                () => directories,
                LazyThreadSafetyMode.ExecutionAndPublication));
        return result;
    }
}
