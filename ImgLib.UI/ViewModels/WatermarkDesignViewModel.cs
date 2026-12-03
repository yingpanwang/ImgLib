using ImgLib.UI.ViewModels.Preview;

namespace ImgLib.UI.ViewModels;

public sealed partial class WatermarkDesignViewModel : ViewModelBase, IDisposable
{
    [ObservableProperty]
    public partial Bitmap? PreviewImageSource { get; private set; }

    [ObservableProperty]
    private double _previewOpacity = 1;

    partial void OnPreviewImageSourceChanged(Bitmap? value)
    {
        // 新图淡入
        PreviewOpacity = 0;
        _ = FadeInAsync();
    }

    private async Task FadeInAsync()
    {
        await Task.Delay(50);
        PreviewOpacity = 1;
    }

    [ObservableProperty]
    public partial double PreviewAngle { get; private set; }

    [ObservableProperty]
    public partial string? PreviewFilePath { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial WatermarkSettingsViewModel WatermarkSettingsViewModel { get; private set; }


    [ObservableProperty]
    public partial HistogramViewModel HistogramViewModel { get; private set; }

    /// <summary>
    /// 预览设置视图模型
    /// </summary>
    [ObservableProperty]
    public partial PreviewSettingsViewModel PreviewSettingsViewModel { get; set; }

    /// <summary>
    /// 设置面板是否展开（收起/展开）
    /// </summary>
    [ObservableProperty]
    public partial bool IsSettingsPanelExpanded { get; set; }

    /// <summary>直方图 X 方向平移偏移量（用于拖拽定位）</summary>
    [ObservableProperty]
    public partial double HistogramTranslateX { get; set; }

    /// <summary>直方图 Y 方向平移偏移量（用于拖拽定位）</summary>
    [ObservableProperty]
    public partial double HistogramTranslateY { get; set; }

    /// <summary>直方图是否正在被拖拽</summary>
    [ObservableProperty]
    public partial bool IsDraggingHistogram { get; set; }

    private ImageFile? _previewImageFile;

    /// <summary>初始图片加载作用域；切换图片时取消。</summary>
    private CancellationTokenSource? _previewLoadCancellation;

    /// <summary>水印渲染作用域；只修改设置时仅取消该作用域，不影响基础图片加载。</summary>
    private CancellationTokenSource? _previewRenderCancellation;

    /// <summary>图片加载代次；只有最新代次可提交预览与元数据。</summary>
    private int _loadGeneration;

    /// <summary>渲染代次；切图或新渲染都会使旧结果过期。</summary>
    private int _renderGeneration;

    /// <summary>内部编排接口：初始图片解码（测试可注入可控门闩实现）。</summary>
    internal IPreviewImageLoader PreviewImageLoader { get; set; } = new DefaultPreviewImageLoader();

    /// <summary>内部编排接口：水印渲染（测试可注入阶段异常与乱序完成）。</summary>
    internal IPreviewRenderer PreviewRenderer { get; set; } = new PipelinePreviewRenderer();

    /// <summary>当前初始加载任务；测试可等待其完成而不依赖固定延时。</summary>
    internal Task PendingPreviewLoad { get; private set; } = Task.CompletedTask;

    /// <summary>当前渲染任务；测试可等待其完成。</summary>
    internal Task PendingPreviewRender { get; private set; } = Task.CompletedTask;

    /// <summary>当前 EXIF 菜单预加载任务；测试可等待其完成。</summary>
    internal Task PendingExifPreload { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// 水印设置文件列表 ViewModel
    /// </summary>
    public WatermarkSettingListViewModel WatermarkSettingListViewModel { get; }

    public WatermarkDesignViewModel(
        WatermarkSettingsViewModel watermarkSettingsViewModel,
        HistogramViewModel histogramViewModel,
        PreviewSettingsViewModel previewSettingsViewModel,
        WatermarkSettingListViewModel watermarkSettingListViewModel)
    {
        WatermarkSettingsViewModel = watermarkSettingsViewModel;
        HistogramViewModel = histogramViewModel;
        IsSettingsPanelExpanded = true;

        PreviewSettingsViewModel = previewSettingsViewModel;
        WatermarkSettingListViewModel = watermarkSettingListViewModel;

        WeakReferenceMessenger.Default.Register<PreviewRequestedMessage>(this, (r, m) => OnPreviewRequested());
    }

    [RelayCommand]
    private void ToggleSettingsPanel()
    {
        IsSettingsPanelExpanded = !IsSettingsPanelExpanded;
    }

    /// <summary>
    /// 收到预览请求：只取消旧渲染，不取消已成功的基础图片加载。
    /// 防抖与渲染全部在 <see cref="ExecutePreviewRenderAsync"/> 的受控作用域内完成。
    /// </summary>
    private void OnPreviewRequested()
    {
        Debug.WriteLine("[WatermarkDesignViewModel] 收到 PreviewRequested 消息");
        _ = ExecutePreviewRenderAsync(debounced: true);
    }

    partial void OnPreviewFilePathChanged(string? value)
    {
        // 切换图片时同时取消基础加载和旧渲染，避免旧结果覆盖新选择。
        CancelPreviewLoad();
        CancelPreviewRender();

        int generation = ++_loadGeneration;
        // 任何在途渲染立即过期，即使其取消令牌尚未被观察到。
        _renderGeneration++;
        PreviewAngle = 0;

        if (string.IsNullOrWhiteSpace(value))
        {
            // 空路径：取消旧任务并清空状态，不再提前返回留下旧图。
            ClearPreviewState();
            return;
        }

        var cancellation = new CancellationTokenSource();
        _previewLoadCancellation = cancellation;
        IsLoading = true;
        PendingPreviewLoad = LoadPreviewAsync(value, generation, cancellation);
    }

    /// <summary>
    /// 后台加载初始预览图片。源流在物化前由 using 持有；构造前后取消/失败分别释放流和位图，
    /// UI 提交前复核代次与来源，直接采用统一工厂产出的 EXIF 子类型。
    /// </summary>
    private async Task LoadPreviewAsync(string filePath, int generation, CancellationTokenSource cancellation)
    {
        CancellationToken token = cancellation.Token;
        PreviewLoadedImage? loaded = null;

        try
        {
            loaded = await PreviewImageLoader.LoadAsync(filePath, token).ConfigureAwait(false);

            // 在后台预热元数据，避免 UI 提交时 GetTemplateReplacements 在界面线程触发 Lazy 阻塞。
            await TryWarmMetadataAsync(loaded.ImageFile.Exif).ConfigureAwait(false);

            bool adopted = false;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                // UI 提交前复核：令牌、代次和来源路径都必须与本次请求一致。
                if (token.IsCancellationRequested ||
                    generation != _loadGeneration ||
                    !string.Equals(PreviewFilePath, filePath, StringComparison.Ordinal))
                {
                    return;
                }

                _previewImageFile = loaded!.ImageFile;

                WatermarkSettingsViewModel.ImageInfo.UpdateFromFile(filePath);

                // 图片基类已通过统一工厂创建真实子类型，不再把非 Nikon 图片强制包装为 Nikon。
                ExifInfo exifInfo = _previewImageFile.Exif!;
                WatermarkSettingsViewModel.ExifInfo = exifInfo;

                HistogramViewModel.ImageFilePath = filePath;

                // 最后再替换位图并置 adopted，避免提交中途异常时位图被重复释放。
                PreviewImageSource?.Dispose();
                PreviewImageSource = loaded.Bitmap;
                adopted = true;

                IsLoading = false;

                // 元数据预加载与菜单快照构造都在后台完成并观察异常，不作为未观察任务。
                ExifFieldItem[] definitions = WatermarkSettingsViewModel.ExifFieldItems.ToArray();
                PendingExifPreload = PreloadExifMenuAsync(exifInfo, definitions, generation);
            });

            if (adopted)
            {
                // 位图所有权已转移给 PreviewImageSource，禁止再由结果包装释放。
                loaded = null;
            }

            if (adopted && PreviewSettingsViewModel.AutoPreview)
                OnPreviewRequested();
        }
        catch (OperationCanceledException)
        {
            // 新选择或空路径导致的预期取消，静默处理。
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LoadPreviewAsync] 加载预览失败: {filePath}, {ex.Message}");
            await HandleLoadFailureAsync(filePath, generation, ex);
        }
        finally
        {
            // 未采用的位图恰好释放一次；采用的位图已在上面置空。
            loaded?.Dispose();

            // 仅当字段仍指向本次作用域时才清空，避免误清理下一代请求；随后只释放本实例。
            if (ReferenceEquals(_previewLoadCancellation, cancellation))
                _previewLoadCancellation = null;
            cancellation.Dispose();
        }
    }

    /// <summary>
    /// 当前代次的加载失败：结束加载、清理不可用结果并通知；旧代次只记录诊断。
    /// </summary>
    private Task HandleLoadFailureAsync(string filePath, int generation, Exception exception)
    {
        return Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (generation != _loadGeneration ||
                !string.Equals(PreviewFilePath, filePath, StringComparison.Ordinal))
            {
                Debug.WriteLine($"[LoadPreviewAsync] 旧请求失败仅诊断: {filePath}");
                return;
            }

            IsLoading = false;

            // 当前显示的不再是本次目标时清空，避免旧图冒充新选择的结果。
            bool showingOther = _previewImageFile is null ||
                !string.Equals(_previewImageFile.Path, filePath, StringComparison.Ordinal);
            if (showingOther)
            {
                PreviewImageSource?.Dispose();
                PreviewImageSource = null;
                _previewImageFile = null;
                WatermarkSettingsViewModel.ExifInfo = null;
                WatermarkSettingsViewModel.ImageInfo.Clear();
            }

            ToastService.ShowError($"加载预览失败: {exception.Message}");
        }).GetTask();
    }

    /// <summary>
    /// 在后台预热元数据；失败仅记录诊断，不阻断图片预览，也不作为未观察任务。
    /// </summary>
    private static async Task TryWarmMetadataAsync(ExifInfo? exif)
    {
        if (exif is null)
            return;

        try
        {
            await exif.EnsureMetadataLoadedAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[LoadPreviewAsync] 元数据预热失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 后台预加载当前 EXIF 并在当前代次下发布字段已解析快照；快速切图的旧结果按代次丢弃。
    /// 每个上下文只在这里调用一次 <see cref="ExifInfo.GetTemplateReplacements"/>。
    /// </summary>
    private async Task PreloadExifMenuAsync(
        ExifInfo exifInfo,
        IReadOnlyList<ExifFieldItem> definitions,
        int generation)
    {
        try
        {
            // 后台强制加载元数据，避免菜单展开时在 UI 线程触发 Lazy.Value；失败仅降级诊断。
            try
            {
                await exifInfo.EnsureMetadataLoadedAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[PreloadExifMenu] 元数据预热失败: {ex.Message}");
            }

            // 每上下文只构造一次字段已解析快照；构造失败则菜单保持未就绪，不阻塞界面。
            IReadOnlyList<ExifMenuEntry> values =
                WatermarkSettingsViewModel.BuildExifFieldValues(exifInfo, definitions);

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (generation != _loadGeneration ||
                    !ReferenceEquals(exifInfo, WatermarkSettingsViewModel.ExifInfo))
                {
                    return;
                }

                WatermarkSettingsViewModel.PublishExifFieldValues(values);
            });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[PreloadExifMenu] 预加载失败: {ex.Message}");
        }
    }

    /// <summary>取消当前基础图片加载，由新请求或空路径触发。</summary>
    private void CancelPreviewLoad()
    {
        CancellationTokenSource? cancellation = _previewLoadCancellation;
        _previewLoadCancellation = null;
        TryCancel(cancellation);
    }

    /// <summary>取消当前渲染，仅使渲染作用域失效。</summary>
    private void CancelPreviewRender()
    {
        CancellationTokenSource? cancellation = _previewRenderCancellation;
        _previewRenderCancellation = null;
        TryCancel(cancellation);
    }

    /// <summary>
    /// 取消可能已被其所属任务释放的令牌源；释放竞争在此被吸收，避免 ObjectDisposedException。
    /// </summary>
    private static void TryCancel(CancellationTokenSource? cancellation)
    {
        if (cancellation == null)
            return;

        try
        {
            cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 所属任务已结束并释放该作用域，无需再取消。
        }
    }

    /// <summary>清空空路径下的预览、元数据与关联面板状态。</summary>
    private void ClearPreviewState()
    {
        PreviewImageSource?.Dispose();
        PreviewImageSource = null;
        _previewImageFile = null;
        IsLoading = false;
        WatermarkSettingsViewModel.ExifInfo = null;
        WatermarkSettingsViewModel.ImageInfo.Clear();
        HistogramViewModel.ImageFilePath = null;
        PendingExifPreload = Task.CompletedTask;
    }

    /// <summary>
    /// 兼容入口：旧同步入口仍保留（OQ-06 保留期），委托到同一受控渲染流程。
    /// </summary>
    [Obsolete("使用管道方法")]
    [RelayCommand]
    public Task SetBackground() => ExecutePreviewRenderAsync(debounced: false);

    /// <summary>
    /// 使用 WatermarkPipeline（访客模式）生成水印预览；保留公共签名并委托受控流程。
    /// </summary>
    public Task SetBackgroundWithPipeline() => ExecutePreviewRenderAsync(debounced: false);

    /// <summary>
    /// 受控渲染入口：固定局部 CTS/token/代次/路径/EXIF 与选项快照，防抖后后台渲染。
    /// 后台返回与 UI 提交均复核代次；过期新位图直接释放，采用后才转移所有权。
    /// </summary>
    private async Task ExecutePreviewRenderAsync(bool debounced)
    {
        string? filePath = PreviewFilePath;
        ImageFile? imageFile = _previewImageFile;
        if (imageFile is null || string.IsNullOrWhiteSpace(filePath))
            return;

        ImageGenerateOption options;
        try
        {
            options = WatermarkSettingsViewModel.Settings.ToImageGenerateOption();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[ExecutePreviewRender] 选项快照失败: {ex.Message}");
            return;
        }

        // 先取消旧渲染（不影响基础图片加载），再建立本次局部作用域。
        CancelPreviewRender();

        int generation = ++_renderGeneration;
        var cancellation = new CancellationTokenSource();
        _previewRenderCancellation = cancellation;
        IsLoading = true;

        ExifInfo? exif = WatermarkSettingsViewModel.ExifInfo;
        Task renderTask = RunPreviewRenderAsync(
            debounced, filePath, imageFile, exif, options, generation, cancellation);
        PendingPreviewRender = renderTask;

        await renderTask.ConfigureAwait(true);
    }

    /// <summary>
    /// 单次渲染生命周期：防抖、后台渲染、代次复核与提交。所有异常在此观察，
    /// 当前代次失败结束加载并 Toast，旧代次失败仅诊断。
    /// </summary>
    private async Task RunPreviewRenderAsync(
        bool debounced,
        string filePath,
        ImageFile imageFile,
        ExifInfo? exif,
        ImageGenerateOption options,
        int generation,
        CancellationTokenSource cancellation)
    {
        CancellationToken token = cancellation.Token;

        try
        {
            if (debounced)
            {
                int intervalMs = Math.Max(50, PreviewSettingsViewModel.AutoPreviewIntervalMs);
                await Task.Delay(intervalMs, token).ConfigureAwait(false);
            }

            token.ThrowIfCancellationRequested();

            PreviewRenderResult result =
                await PreviewRenderer.RenderAsync(imageFile, exif, options, token).ConfigureAwait(false);

            // 后台返回后复核：过期结果立即释放，不触碰 UI 状态。
            if (token.IsCancellationRequested || generation != _renderGeneration)
            {
                result.Dispose();
                return;
            }

            bool adopted = false;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested ||
                    generation != _renderGeneration ||
                    !ReferenceEquals(imageFile, _previewImageFile) ||
                    !string.Equals(PreviewFilePath, filePath, StringComparison.Ordinal))
                {
                    return;
                }

                PreviewImageSource?.Dispose();
                PreviewImageSource = result.Bitmap;
                IsLoading = false;
                adopted = true;
            });

            if (adopted)
                result = null!;   // 所有权转移给 PreviewImageSource
            else
                result.Dispose();
        }
        catch (OperationCanceledException)
        {
            // 预期取消：由新请求触发，不产生未观察异常。
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[RunPreviewRender] 预览失败: {ex.Message}");
            await HandleRenderFailureAsync(generation, ex);
        }
        finally
        {
            // 仅当字段仍指向本次渲染作用域时才清空，随后释放本实例。
            if (ReferenceEquals(_previewRenderCancellation, cancellation))
                _previewRenderCancellation = null;
            cancellation.Dispose();
        }
    }

    /// <summary>当前代次的渲染失败：结束加载并通知；旧代次仅诊断。</summary>
    private Task HandleRenderFailureAsync(int generation, Exception exception)
    {
        return Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (generation != _renderGeneration)
                return;

            IsLoading = false;
            ToastService.ShowError($"预览生成失败: {exception.Message}");
        }).GetTask();
    }

    /// <summary>释放当前预览位图；旧兼容入口只清理显示结果。</summary>
    public void Reset()
    {
        PreviewImageSource?.Dispose();
        PreviewImageSource = null;
        _previewImageFile = null;
    }

    public void Dispose()
    {
        WeakReferenceMessenger.Default.Unregister<PreviewRequestedMessage>(this);
        CancelPreviewLoad();
        CancelPreviewRender();
        Reset();
        IsLoading = false;
    }
}
