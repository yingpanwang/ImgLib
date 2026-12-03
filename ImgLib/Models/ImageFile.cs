namespace ImgLib.Models;

using SysIOPath = System.IO.Path;

public interface IImageFile
{
    Stream GetSourceStream();
}

public record ImageFile : IImageFile
{
    public ImageFile(string filePath)
    {
        Path = filePath;
        Name = SysIOPath.GetFileNameWithoutExtension(filePath);
        Exif = ExifInfoFactory.Create(filePath);

        // TODO:临时写的，改成非打开对象获取(读取元数据）
        var f = new FileInfo(filePath);
        Created = f.CreationTime;
        Modified = f.LastWriteTime;
    }

    public string Name { get; private set; }

    public string Path { get; init; }

    public DateTime Created { get; init; }

    public DateTime? Modified { get; private set; }

    public ExifInfo? Exif { get; init; }

    public Stream GetSourceStream()
    {
        return File.OpenRead(Path);
    }

    public static implicit operator string(ImageFile file)
    {
        return file.Path;
    }

    public static ImageFile GetImageFile(string filePath)
    {
        return filePath.EndsWith(".NEF", StringComparison.InvariantCultureIgnoreCase)
                        ? new RAWFile(filePath)
                        : new JpegFile(filePath);
    }
}

public enum RAWType
{
    Unknown,
    Sony,
    Nikon,
    Canon,
    Panasonic,
    Fujifilm,
    Olympus,
    Pentax,
    Leica,
    Hasselblad,
}

public record RAWFile : ImageFile
{
    public RAWFile(string filePath, bool throwExIfNotSupportRAWType = true) : base(filePath)
    {
        string ext = SysIOPath.GetExtension(filePath);

        RAWType = ParseRAWType(ext);

        if (throwExIfNotSupportRAWType && RAWType == RAWType.Unknown)
            throw new NotSupportedException($"Unsupported RAW file type: {ext}");
    }

    public RAWType RAWType { get; private set; }

    private static RAWType ParseRAWType(string extension)
    {
        return extension.ToLowerInvariant() switch
        {
            ".arw" => RAWType.Sony,
            ".nef" => RAWType.Nikon,
            ".cr2" or ".cr3" => RAWType.Canon,
            ".rw2" => RAWType.Panasonic,
            ".raf" => RAWType.Fujifilm,
            ".orf" => RAWType.Olympus,
            ".pef" => RAWType.Pentax,
            ".dng" => RAWType.Leica, // DNG can be used by multiple manufacturers
            _ => RAWType.Unknown,
        };
    }

    public static implicit operator RAWFile(string filePath)
    {
        return new RAWFile(filePath);
    }
}
public record JpegFile : ImageFile
{
    public JpegFile(string filePath) : base(filePath)
    {
    }
}
public record PngFile : ImageFile
{
    public PngFile(string filePath) : base(filePath)
    {
    }
}

/// <summary>
/// 受限的虚拟文件模型：仅保留公共记录、构造与读取入口以维持兼容，不实现虚拟文件系统。
/// 语法可接受的虚拟路径允许构造，但当前没有已定义的内容来源，读取时明确抛出
/// <see cref="NotSupportedException"/>；绝不伪造空流，也不声称已成功读取。
/// 真实 scheme/内容来源需求应在后续规格中单独定义。
/// </summary>
public record VirtualFile : IImageFile
{
    // 记录相等性依赖稳定的身份来源：以虚拟路径作为唯一实例字段参与自动生成的 Equals。
    private readonly string _virtualPath;

    public VirtualFile(string virtualPath)
    {
        // 空或空白路径无法表达任何来源，属于调用方参数错误。
        if (string.IsNullOrWhiteSpace(virtualPath))
            throw new ArgumentException("虚拟文件路径不能为空白。", nameof(virtualPath));

        _virtualPath = virtualPath;
    }

    public Stream GetSourceStream()
    {
        // 本次仅提供明确受限契约：不实现虚拟文件系统，也不返回伪造的空流；
        // 明确抛出 NotSupportedException 而非表示开发未完成的占位异常。
        throw new NotSupportedException(
            $"当前版本不支持读取虚拟文件内容：{_virtualPath}。");
    }
}

public class FileGroup
{
    // 单次物化的只读快照：Count、DisplayName、DisplayPath 全部来自同一次赋值，
    // 避免对只能枚举一次的来源重复枚举，或展示赋值后已被修改的旧首项数据。
    private ImageFile[] _files = Array.Empty<ImageFile>();

    public string DisplayName { get; private set; } = string.Empty;

    public string DisplayPath { get; private set; } = string.Empty;

    public int Count => _files.Length;

    public IEnumerable<ImageFile>? Files
    {
        get => _files;
        set
        {
            // 只枚举一次来源并保存为只读数组；null 视为空分组。
            ImageFile[] snapshot = value is null ? Array.Empty<ImageFile>() : value.ToArray();
            _files = snapshot;

            if (snapshot.Length > 0)
            {
                ImageFile firstFile = snapshot[0];
                DisplayName = firstFile.Name;
                DisplayPath = System.IO.Path.GetDirectoryName(firstFile.Path) ?? string.Empty;
            }
            else
            {
                // 空集合清空展示，避免残留上一次分组的首项信息。
                DisplayName = string.Empty;
                DisplayPath = string.Empty;
            }
        }
    }

    public static FileGroup CreateFromFiles(IEnumerable<ImageFile> files)
    {
        return new FileGroup { Files = files };
    }
}