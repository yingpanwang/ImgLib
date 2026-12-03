namespace ImgLib.UI.Services.Thumbnails;

/// <summary>
/// 缩略图用途标识。用途进入缓存身份，保证主列表与导出对话框可以保留不同尺寸且互不覆盖；
/// 用途一致时共享解码/回退/错误语义。
/// </summary>
internal static class ThumbnailPurposes
{
    /// <summary>主图片列表缩略图。</summary>
    internal const string List = "list";

    /// <summary>导出对话框选择列表缩略图。</summary>
    internal const string Export = "export";
}

/// <summary>
/// 缩略图请求快照。捕获完整路径、文件版本（最后写入 UTC + 长度）、用途与最大宽高，
/// 使来源与显示分离：后台解码不读取随 UI 变化的当前选择，只使用本快照。
/// </summary>
internal sealed record ThumbnailRequest(
    string FilePath,
    DateTime LastWriteTimeUtc,
    long FileLength,
    string Purpose,
    int MaxWidth,
    int MaxHeight)
{
    /// <summary>
    /// 依据文件当前状态构造请求。文件不存在时长度为 0、版本为最小时间，交由加载器判定后返回 null。
    /// </summary>
    internal static ThumbnailRequest Create(string filePath, string purpose, int maxWidth, int maxHeight)
    {
        var info = new FileInfo(filePath);
        long length = 0;
        DateTime lastWrite = DateTime.MinValue;
        if (info.Exists)
        {
            length = info.Length;
            lastWrite = info.LastWriteTimeUtc;
        }

        return new ThumbnailRequest(filePath, lastWrite, length, purpose, maxWidth, maxHeight);
    }
}
