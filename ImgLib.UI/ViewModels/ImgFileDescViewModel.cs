namespace ImgLib.UI.ViewModels;

public sealed partial class ImgFileDescViewModel : ViewModelBase
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FileName))]
    [NotifyPropertyChangedFor(nameof(FileExtension))]
    [NotifyPropertyChangedFor(nameof(DirectoryPath))]
    public partial string? FilePath { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DimensionDisplay))]
    [NotifyPropertyChangedFor(nameof(MegapixelDisplay))]
    public partial int PixelWidth { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DimensionDisplay))]
    [NotifyPropertyChangedFor(nameof(MegapixelDisplay))]
    public partial int PixelHeight { get; set; }

    [ObservableProperty]
    public partial string? FileCreationTime { get; set; }

    [ObservableProperty]
    public partial string? FileModifiedTime { get; set; }

    [ObservableProperty]
    public partial string? FileSize { get; set; }

    public string? FileName => FilePath is not null ? System.IO.Path.GetFileName(FilePath) : null;
    public string? FileExtension => FilePath is not null ? System.IO.Path.GetExtension(FilePath) : null;
    public string? DirectoryPath => FilePath is not null ? System.IO.Path.GetDirectoryName(FilePath) : null;
    public string? DimensionDisplay => PixelWidth > 0 && PixelHeight > 0
        ? $"{PixelWidth} × {PixelHeight} px"
        : null;
    public string? MegapixelDisplay
    {
        get
        {
            if (PixelWidth <= 0 || PixelHeight <= 0)
                return null;

            // 先提升为 64 位再相乘，避免合法高分辨率图片在格式化前发生 Int32 回绕。
            long pixelCount = (long)PixelWidth * PixelHeight;
            return $"{(double)pixelCount / 1_000_000d:F1} MP";
        }
    }

    /// <summary>
    /// 旧绑定兼容属性；信息面板不再为其完整解码图片，更新时只释放旧值并置空。
    /// </summary>
    public Bitmap? ImageFileSource { get; set; }

    public ImgFileDescViewModel(string? filePath = null)
    {
        if (filePath is not null)
            UpdateFromFile(filePath);
    }

    /// <summary>
    /// 仅读取文件系统信息和编码器头部；任何失败都不得把上一张图片的状态留作当前结果。
    /// </summary>
    public void UpdateFromFile(string filePath)
    {
        Clear();
        try
        {
            if (!System.IO.File.Exists(filePath))
                return;

            var fileInfo = new System.IO.FileInfo(filePath);
            using var stream = System.IO.File.OpenRead(filePath);
            using var codec = SKCodec.Create(stream);
            if (codec is null)
                return;

            FilePath = filePath;
            FileSize = FormatFileSize(fileInfo.Length);
            FileCreationTime = fileInfo.CreationTime.ToString("yyyy-MM-dd HH:mm:ss");
            FileModifiedTime = fileInfo.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss");
            PixelWidth = codec.Info.Width;
            PixelHeight = codec.Info.Height;
        }
        catch
        {
            Clear();
        }
    }

    /// <summary>
    /// 清除所有信息，并释放旧版本可能遗留在兼容属性中的位图。
    /// </summary>
    public void Clear()
    {
        FilePath = null;
        PixelWidth = 0;
        PixelHeight = 0;
        FileCreationTime = null;
        FileModifiedTime = null;
        FileSize = null;
        ImageFileSource?.Dispose();
        ImageFileSource = null;
    }

    private static string FormatFileSize(long bytes)
    {
        return bytes switch
        {
            >= 1_073_741_824 => $"{bytes / 1_073_741_824.0:F2} GB",
            >= 1_048_576 => $"{bytes / 1_048_576.0:F2} MB",
            >= 1024 => $"{bytes / 1024.0:F2} KB",
            _ => $"{bytes} B"
        };
    }
}
