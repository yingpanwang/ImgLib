using Avalonia.Media.Imaging;
using ImgLib.Services;
using ImgLib.UI.Services;
using SkiaSharp;
using System.IO;

namespace ImgLib.UI.ViewModels;

public partial class ExportDialogItemViewModel : ViewModelBase, IDisposable
{
    /// <summary>
    /// 源文件完整路径
    /// </summary>
    public string FilePath { get; init; }

    /// <summary>
    /// 文件名（含扩展名）
    /// </summary>
    public string FileName { get; init; }

    /// <summary>
    /// 是否被选中导出
    /// </summary>
    [ObservableProperty]
    public partial bool IsSelected { get; set; } = true;

    /// <summary>
    /// 选中状态变化通知，携带旧值与新值。仅供 <see cref="ExportDialogViewModel"/> 在集合变更时统一订阅，
    /// 使单项切换能以 +1/-1 做 O(1) 计数更新；不由界面绑定直接使用。
    /// <para>
    /// 订阅所有权：订阅/退订全部由 <see cref="ExportDialogViewModel"/> 的 CollectionChanged 单一入口负责，
    /// 避免手工 <c>+=</c> 与集合回调重复添加处理器。
    /// </para>
    /// </summary>
    internal event Action<ExportDialogItemViewModel, bool, bool>? SelectionChanged;

    // CommunityToolkit 源生成的属性变更钩子：仅在值真实变化时触发，用于向持有方提供方向信息。
    partial void OnIsSelectedChanged(bool oldValue, bool newValue)
    {
        SelectionChanged?.Invoke(this, oldValue, newValue);
    }

    /// <summary>
    /// 每实例唯一缩略图任务。Lazy 保证绑定重复读取与容器回收后的重新布局复用同一 Task，
    /// 避免重复解码；公共属性类型仍保持 <see cref="Task{Bitmap}"/>。
    /// </summary>
    private readonly Lazy<Task<Bitmap?>> _thumbnailTask;

    /// <summary>实际执行解码的委托；默认走磁盘/缓存，测试可注入可控完成时机。</summary>
    private Func<CancellationToken, Task<Bitmap?>>? _thumbnailLoader;

    /// <summary>取消尚未完成的加载；同时作为 Dispose 的取消来源。</summary>
    private readonly CancellationTokenSource _loadCancellation = new();

    /// <summary>0=存活，1=已释放；跨线程读写使用 Interlocked/Volatile。</summary>
    private int _disposed;

    public ExportDialogItemViewModel(string filePath)
    {
        FilePath = filePath;
        FileName = Path.GetFileName(filePath);
        // 延迟创建任务：只有真正被绑定读取时才启动加载
        _thumbnailTask = new Lazy<Task<Bitmap?>>(
            () => LoadThumbnailWithLifetimeAsync(ResolveLoader(), _loadCancellation.Token),
            LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>
    /// 测试专用：注入可控的缩略图加载委托，用于验证释放与晚完成竞争。
    /// </summary>
    internal ExportDialogItemViewModel(string filePath, Func<CancellationToken, Task<Bitmap?>> thumbnailLoader)
        : this(filePath)
    {
        _thumbnailLoader = thumbnailLoader ?? throw new ArgumentNullException(nameof(thumbnailLoader));
    }

    /// <summary>
    /// 缩略图绑定入口。重复读取返回同一个 Lazy 任务实例，不触发重复解码。
    /// </summary>
    public Task<Bitmap?> Thumbnail => _thumbnailTask.Value;

    private Func<CancellationToken, Task<Bitmap?>> ResolveLoader()
        => _thumbnailLoader ?? LoadThumbnailFromDiskAsync;

    /// <summary>
    /// 生产缩略图加载入口：构造导出对话框用途请求并交由共享加载器统一解码/回退/缓存。
    /// 尺寸与主列表不同，但用途进入缓存身份，互不覆盖。
    /// </summary>
    private Task<Bitmap?> LoadThumbnailFromDiskAsync(CancellationToken cancellationToken)
    {
        var request = ThumbnailRequest.Create(FilePath, ThumbnailPurposes.Export, 150, 100);
        return ThumbnailLoader.LoadAsync(request, cancellationToken);
    }

    /// <summary>
    /// 统一处理加载的生命周期：在任务结束边界检查释放标志，晚完成任务自行释放其位图。
    /// </summary>
    private async Task<Bitmap?> LoadThumbnailWithLifetimeAsync(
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
            // 观察异常并降级为空缩略图，避免未观察任务异常
            return null;
        }
    }

    /// <summary>
    /// 释放本项拥有的缩略图资源并取消尚未完成的加载。
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _loadCancellation.Cancel();

        if (_thumbnailTask.IsValueCreated)
        {
            var task = _thumbnailTask.Value;
            if (task.IsCompletedSuccessfully)
            {
                task.Result?.Dispose();
            }
            // 未完成任务：结束边界检查 _disposed 后自行释放结果
        }

        _loadCancellation.Dispose();
    }
}
