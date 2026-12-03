namespace ImgLib.UI.ViewModels;

public partial class ImgListItemViewModel : ViewModelBase, IDisposable
{
    public ImageFile SourceFile { get; init; }

    [ObservableProperty]
    public partial string? FilePath { get; private set; }

    public string? FileName => FilePath is not null ? System.IO.Path.GetFileName(FilePath) : null;

    public string? FileExtension => FilePath is not null ? System.IO.Path.GetExtension(FilePath) : null;

    public string? FileCreationTime => SourceFile.Created.ToString("yyyy-MM-dd HH:mm:ss");

    /// <summary>缓存文件大小，只计算一次</summary>
    private string? _cachedFileSize;
    public string? FileSize
    {
        get
        {
            if (_cachedFileSize is not null)
                return _cachedFileSize;

            if (FilePath is null || !File.Exists(FilePath))
                return null;

            var fileInfo = new FileInfo(FilePath);
            _cachedFileSize = $"{fileInfo.Length / 1024.0:F2} KB";
            return _cachedFileSize;
        }
    }

    /// <summary>
    /// 每实例唯一缩略图任务。Lazy 保证绑定重复读取、容器回收后的重新布局都复用同一个 Task，
    /// 避免同一项被反复解码；公共属性类型仍保持 <see cref="Task{Bitmap}"/>。
    /// </summary>
    private readonly Lazy<Task<Bitmap?>> _imageSourceTask;

    /// <summary>实际执行解码的委托；默认走磁盘/缓存，测试可注入可控完成时机。</summary>
    private Func<CancellationToken, Task<Bitmap?>>? _thumbnailLoader;

    /// <summary>取消尚未完成的加载；同时作为 Dispose 的取消来源。</summary>
    private readonly CancellationTokenSource _loadCancellation = new();

    /// <summary>0=存活，1=已释放；跨线程读写使用 Interlocked/Volatile。</summary>
    private int _disposed;

    /// <summary>Dispose 实际执行次数（幂等保护下恒为 0 或 1）；仅供测试断言资源恰好释放一次。</summary>
    private int _disposeCount;

    /// <summary>测试可观察的释放次数；不改变公共释放契约。</summary>
    internal int DisposeCount => Volatile.Read(ref _disposeCount);

    public ImgListItemViewModel(ImageFile sourceFile)
    {
        SourceFile = sourceFile;
        FilePath = sourceFile.Path;
        // 延迟创建任务：只有真正被绑定读取时才启动加载
        _imageSourceTask = new Lazy<Task<Bitmap?>>(
            () => LoadImageWithLifetimeAsync(ResolveLoader(), _loadCancellation.Token),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>
    /// 测试专用：注入可控的缩略图加载委托，用于验证释放与晚完成竞争；生产调用方仍使用单参数构造函数。
    /// </summary>
    internal ImgListItemViewModel(ImageFile sourceFile, Func<CancellationToken, Task<Bitmap?>> thumbnailLoader)
        : this(sourceFile)
    {
        _thumbnailLoader = thumbnailLoader ?? throw new ArgumentNullException(nameof(thumbnailLoader));
    }

    /// <summary>
    /// 缩略图绑定入口。重复读取返回同一个 Lazy 任务实例，不触发重复解码。
    /// </summary>
    public Task<Bitmap?> ImageSource => _imageSourceTask.Value;

    private Func<CancellationToken, Task<Bitmap?>> ResolveLoader()
        => _thumbnailLoader ?? LoadImageFromDiskAsync;

    /// <summary>
    /// 生产缩略图加载入口：构造主列表用途请求并交由共享加载器统一解码/回退/缓存。
    /// 尺寸与导出对话框不同，但用途进入缓存身份，互不覆盖。
    /// </summary>
    private Task<Bitmap?> LoadImageFromDiskAsync(CancellationToken cancellationToken)
    {
        if (FilePath is null)
            return Task.FromResult<Bitmap?>(null);

        var request = ThumbnailRequest.Create(FilePath, ThumbnailPurposes.List, 200, 120);
        return ThumbnailLoader.LoadAsync(request, cancellationToken);
    }

    /// <summary>
    /// 统一处理加载的生命周期：在任务结束边界检查释放标志，晚完成任务自行释放其位图。
    /// </summary>
    private async Task<Bitmap?> LoadImageWithLifetimeAsync(
        Func<CancellationToken, Task<Bitmap?>> loader,
        CancellationToken cancellationToken)
    {
        try
        {
            var bitmap = await loader(cancellationToken).ConfigureAwait(false);

            // 结束边界：Dispose 之后才完成的加载不得把位图交给界面，需自行释放结果
            if (Volatile.Read(ref _disposed) != 0)
            {
                bitmap?.Dispose();
                return null;
            }

            return bitmap;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception)
        {
            // 观察异常并降级为空缩略图，避免未观察任务异常；不重新插入已删除项
            return null;
        }
    }

    /// <summary>
    /// 从单个文件路径创建列表项。
    /// </summary>
    public static ImgListItemViewModel CreateFromPath(string filePath)
    {
        var ext = System.IO.Path.GetExtension(filePath);
        var isRaw = ext.Equals(".nef", StringComparison.OrdinalIgnoreCase)
                 || ext.Equals(".arw", StringComparison.OrdinalIgnoreCase);

        return new ImgListItemViewModel(
            isRaw ? new RAWFile(filePath) : new JpegFile(filePath));
    }

    /// <summary>
    /// 从文件夹扫描所有支持的图片文件。
    /// 使用 EnumerateFiles 流式枚举，支持 CancellationToken 取消。
    /// </summary>
    public static IEnumerable<ImgListItemViewModel> Create(string folderPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
            yield break;

        if (!Directory.Exists(folderPath))
            yield break;

        var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".jpg", ".jpeg", ".png", ".gif", ".nef", ".arw"
        };

        foreach (var file in Directory.EnumerateFiles(folderPath, "*.*", SearchOption.TopDirectoryOnly))
        {
            ct.ThrowIfCancellationRequested();

            if (!extensions.Contains(System.IO.Path.GetExtension(file)))
                continue;

            yield return CreateFromPath(file);
        }
    }

    /// <summary>
    /// 释放本项拥有的缩略图资源并取消尚未完成的加载。
    /// 已完成的位图在此处释放；晚完成的任务会在结束边界看到释放标志并自行释放结果。
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        // 仅首次释放时计数，确保上层删除流程对同一目标多次 Dispose 也只释放一次资源
        Interlocked.Increment(ref _disposeCount);

        // 取消尚未开始的加载；已运行的同步解码无法中断，依赖结束边界释放
        _loadCancellation.Cancel();

        if (_imageSourceTask.IsValueCreated)
        {
            var task = _imageSourceTask.Value;
            if (task.IsCompletedSuccessfully)
            {
                // 已完成任务：此处是该位图的唯一所有者，直接释放
                task.Result?.Dispose();
            }
            // 未完成任务：结束边界检查 _disposed 后自行释放结果
        }

        _loadCancellation.Dispose();
        Debug.WriteLine($"{FileName} disposed !");
    }
}
