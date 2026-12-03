// using DynamicData;

using ImgLib.Services;

namespace ImgLib.UI.ViewModels;

public partial class ImgListBoxViewModel : ViewModelBase
{
    private const int PageSize = 30;

    private CancellationTokenSource? _loadCts;
    private List<string>? _allPaths;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderText))]
    [NotifyPropertyChangedFor(nameof(HasMoreItems))]
    private int _loadedCount;

    /// <summary>目录、排序与分页共用的当前加载代次；旧代次的一切提交都会被丢弃。</summary>
    private int _loadGeneration;

    /// <summary>当前加载请求（含其独立 CTS 与分页并发标志）；排序/切目录会整体替换。</summary>
    private LoadRequest? _currentRequest;

    /// <summary>最近一次目录/排序加载任务；供测试精确等待，避免以固定延时时序同步。</summary>
    private Task? _loadTask;

    /// <summary>
    /// 目录加载状态（内部状态，不作为公共契约；后续批次可将其暴露给视图绑定）。
    /// </summary>
    private bool _isLoading;
    internal bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }

    /// <summary>
    /// 测试专用：注入可控的目录枚举实现，用于以门闩验证乱序完成和失败终态；生产为 null 时走真实文件系统枚举。
    /// </summary>
    internal Func<string, CancellationToken, Task<IReadOnlyList<string>>>? PathEnumerationForTests { get; set; }

    /// <summary>
    /// 测试专用：注入可控的“后台构造页项”实现，用于以门闩控制分页/排序的完成时机并断言旧页释放。
    /// 生产为 null 时在后台线程使用真实解码构造。
    /// </summary>
    internal Func<IReadOnlyList<string>, CancellationToken, Task<List<ImgListItemViewModel>>>? PageBuilderForTests { get; set; }

    /// <summary>
    /// 测试专用：注入可控删除实现，用于以门闩控制「删除在途」期间的选择/目录变化并断言只作用于原目标。
    /// 生产为 null 时在后台线程删除真实文件并失效该项缓存。
    /// </summary>
    internal Func<string, Task>? DeleteForTests { get; set; }

    /// <summary>测试专用：等待最近一次目录/排序加载完成。</summary>
    internal Task LoadCompletionForTests => _loadTask ?? Task.CompletedTask;

    [ObservableProperty]
    public partial string? Path { get; set; }

    [ObservableProperty]
    public partial ObservableCollection<ImgListItemViewModel>? ImgListItems { get; set; } = [];

    [ObservableProperty]
    public partial ImgListItemViewModel? SelectedImgItem { get; set; }

    // ═══════════════════════════════════════════
    // 排序
    // ═══════════════════════════════════════════

    /// <summary>排序模式</summary>
    [ObservableProperty]
    private SortMode _currentSortMode = SortMode.FileName;

    /// <summary>是否升序</summary>
    [ObservableProperty]
    private bool _sortAscending = true;

    /// <summary>排序模式字符串列表（供 ComboBox 绑定）</summary>
    public static IReadOnlyList<SortMode> SortModes { get; } =
    [
        SortMode.FileName,
        SortMode.FileDate,
        SortMode.FileSize,
        SortMode.FileType
    ];

    /// <summary>排序方向箭头字符</summary>
    public string SortDirectionArrow => SortAscending ? "↑" : "↓";

    /// <summary>切换升序/降序</summary>
    [RelayCommand]
    private void ToggleSortDirection()
    {
        SortAscending = !SortAscending;
        OnPropertyChanged(nameof(SortDirectionArrow));
    }

    /// <summary>
    /// 删除当前选中的图片文件。
    /// <para>
    /// 关键语义：删除开始时立即以「对象身份」固定目标项、目标路径与目录代次，此后所有操作都只针对该快照。
    /// 因此即使 <c>await</c> 期间用户改选了别的图片或切换了目录，也只影响原目标，不会误删/误移新选择，
    /// 也不会把旧目标的结果写进新目录列表。
    /// </para>
    /// </summary>
    [RelayCommand]
    private async Task DeleteSelectedImage()
    {
        // 开始即固定目标对象与路径：后续绝不重新读取 SelectedImgItem，避免读到 await 之后的新选择
        var targetItem = SelectedImgItem;
        if (targetItem?.FilePath is not { } targetPath)
            return;

        // 记录发起删除时的目录代次，用于 await 后判断目录是否已被切换
        int generation = _loadGeneration;

        try
        {
            // 后台只删除该路径并失效其单项缓存：ThumbnailCacheService.Remove 按「来源前缀」单删，
            // 只清目标来源的缓存项，其他图片的缓存内容保持不变；整个过程不读取任何 UI/选择状态
            var deleteHook = DeleteForTests;
            if (deleteHook is not null)
                await deleteHook(targetPath);
            else
                await Task.Run(() => DeleteFileAndCache(targetPath));

            // 按对象身份移除目标，绝不读取 await 之后的 SelectedImgItem
            RemoveTargetIfStillCurrent(targetItem, targetPath, generation);

            // 目标项恰好释放一次：Dispose 自身以 Interlocked 保证幂等，目录切换时已被释放也无副作用
            targetItem.Dispose();

            ToastService.ShowSuccess("图片已删除");
        }
        catch (FileNotFoundException)
        {
            // 目标已不存在：移除已确认的旧列表项并给出明确提示，不谎报删除成功
            RemoveTargetIfStillCurrent(targetItem, targetPath, generation);
            targetItem.Dispose();
            ToastService.ShowError("文件已不存在或已被移除");
        }
        catch (Exception ex)
        {
            // 其他异常：保留列表与目标项，仅提示失败，不破坏用户当前的浏览状态
            ToastService.ShowError($"删除失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 生产删除动作：在后台线程删除目标文件并失效其单项缓存。
    /// 目标已不存在时抛 <see cref="FileNotFoundException"/>，以便上层给出明确提示而非静默成功。
    /// </summary>
    private static void DeleteFileAndCache(string targetPath)
    {
        if (!File.Exists(targetPath))
            throw new FileNotFoundException("目标文件不存在。", targetPath);

        // 仅按来源前缀删除该图片的缓存项，其他缓存项内容保持不变
        ThumbnailCacheService.Remove(targetPath);
        File.Delete(targetPath);
    }

    /// <summary>
    /// 在目录代次仍匹配时按对象身份从列表移除目标项并刷新派生状态。
    /// <list type="bullet">
    /// <item>目录代次已变：说明用户已切到新目录，只完成原目标文件操作，不向新列表追加/移除旧结果。</item>
    /// <item>当前选择仍是被删目标：清空选择并复位预览；若已改选 B，则保留 B 的选中与预览。</item>
    /// </list>
    /// </summary>
    private void RemoveTargetIfStillCurrent(
        ImgListItemViewModel targetItem,
        string targetPath,
        int generation)
    {
        // 目录已切换：不污染新目录列表（新列表由其自身加载逻辑负责）
        if (generation != _loadGeneration)
            return;

        _allPaths?.Remove(targetPath);

        // 同步减少 LoadedCount，使「已加载数量/集合长度」与后续分页起点保持一致
        bool removedFromList = ImgListItems?.Remove(targetItem) ?? false;
        if (removedFromList)
            LoadedCount = Math.Max(0, LoadedCount - 1);

        // 仅当当前选择仍是被删的 A 时才清空选择与预览；选择已改为 B 时保持 B 的选中与预览不变
        if (ReferenceEquals(SelectedImgItem, targetItem))
        {
            SelectedImgItem = null;
            _watermarkDesignViewModel.Reset();
        }

        NotifyListStateChanged();
    }

    /// <summary>当前目录下所有图片文件路径（供导出等批量操作使用）</summary>
    public IReadOnlyList<string>? AllFilePaths => _allPaths;

    /// <summary>列表中是否有图片</summary>
    public bool HasItems => _allPaths is { Count: > 0 };

    /// <summary>是否还有更多条目可加载</summary>
    public bool HasMoreItems => _allPaths is not null && LoadedCount < _allPaths.Count;

    /// <summary>列表标题，含已加载数量与总数</summary>
    public string HeaderText => _allPaths is { Count: > 0 } all
        ? $"图片列表 ({LoadedCount}/{all.Count})"
        : "图片列表";

    WatermarkDesignViewModel _watermarkDesignViewModel;
    public ImgListBoxViewModel(WatermarkDesignViewModel watermarkDesignViewModel)
    {
        _watermarkDesignViewModel = watermarkDesignViewModel;
    }

    /// <summary>
    /// 单个加载请求的局部上下文。分页并发标志挂在请求实例上，
    /// 因此排序/切目录产生的新请求不会被旧请求的 finally 误复位。
    /// </summary>
    private sealed class LoadRequest
    {
        public LoadRequest(CancellationTokenSource cts, int generation)
        {
            Cts = cts;
            Generation = generation;
            Token = cts.Token;
        }

        public CancellationTokenSource Cts { get; }

        public int Generation { get; }

        public CancellationToken Token { get; }

        /// <summary>0=无分页在途，1=分页在途；仅在所属请求内生效。</summary>
        public int PageInFlight;
    }

    partial void OnPathChanged(string? oldValue, string? newValue)
    {
        // Path 变化 = 新请求：先取消旧 CTS、清除当前请求，再递增代次使旧提交失效
        CancelCurrentRequest();

        _loadGeneration++;
        _allPaths = null;
        LoadedCount = 0;
        DisposeAndClearItems();
        NotifyListStateChanged();

        if (string.IsNullOrEmpty(newValue))
        {
            IsLoading = false;
            return;
        }

        var cts = new CancellationTokenSource();
        _loadCts = cts;
        var request = new LoadRequest(cts, _loadGeneration);
        _currentRequest = request;

        // 局部捕获请求对象，后台任务不再读取共享字段
        _loadTask = LoadAsync(newValue, request);
    }

    /// <summary>
    /// 扫描全部文件路径 → 加载首页。任一非取消异常都要形成明确失败终态，不逸出为未观察任务。
    /// </summary>
    private async Task LoadAsync(string folderPath, LoadRequest request)
    {
        CancellationToken ct = request.Token;
        try
        {
            IsLoading = true;

            IReadOnlyList<string> allPaths;
            var overrideEnumeration = PathEnumerationForTests;
            if (overrideEnumeration is not null)
            {
                allPaths = await overrideEnumeration(folderPath, ct);
            }
            else
            {
                allPaths = await EnumerateImagePathsAsync(folderPath, ct);
            }

            // 旧代次或已取消：结果全部丢弃，不更新集合或计数
            if (!IsCurrent(request) || ct.IsCancellationRequested)
                return;

            // 代次匹配的 UI 提交：仅在当前请求内写入目录快照与派生状态
            _allPaths = SortPaths(allPaths).ToList();
            NotifyListStateChanged();

            // Phase 2: 加载首页
            await LoadPageAsync(request);
        }
        catch (OperationCanceledException)
        {
            // 预期取消：不影响当前请求状态
        }
        catch (Exception ex)
        {
            if (!IsCurrent(request))
                return; // 旧请求失败不得清空新目录

            // 当前代次失败：清空不适用结果，记录并 Toast 可理解原因
            _allPaths = null;
            LoadedCount = 0;
            DisposeAndClearItems();
            NotifyListStateChanged();

            Debug.WriteLine($"[ImgListBoxViewModel] 目录加载失败({folderPath}): {ex.GetType().Name} {ex.Message}");
            ToastService.ShowError($"目录加载失败: {ex.Message}");
        }
        finally
        {
            // 旧任务的 finally 不得结束新请求的加载状态
            if (IsCurrent(request))
                IsLoading = false;
        }
    }

    /// <summary>
    /// 在后台枚举目录中的图片路径，逐项检查取消，长目录可及时停止。
    /// </summary>
    private static Task<IReadOnlyList<string>> EnumerateImagePathsAsync(string folderPath, CancellationToken ct)
    {
        return Task.Run<IReadOnlyList<string>>(() =>
        {
            var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".jpg", ".jpeg", ".png", ".gif", ".nef", ".arw"
            };

            var results = new List<string>();
            foreach (var file in Directory.EnumerateFiles(folderPath, "*.*", SearchOption.TopDirectoryOnly))
            {
                ct.ThrowIfCancellationRequested();

                if (extensions.Contains(System.IO.Path.GetExtension(file)))
                    results.Add(file);
            }

            return results;
        }, ct);
    }

    /// <summary>
    /// 加载下一页。由滚动检测触发，可多次调用（内部有按请求的防并发保护）。
    /// 使用当前请求的取消令牌，不再是 <see cref="CancellationToken.None"/>，因此切目录/排序可及时停止旧分页。
    /// </summary>
    public async Task LoadNextPageAsync()
    {
        var request = _currentRequest;
        if (request is null)
            return;

        // 分页并发标志属于该请求实例：旧请求的复位不会误改新请求
        if (Interlocked.Exchange(ref request.PageInFlight, 1) != 0)
            return;

        try
        {
            if (!HasMoreItems)
                return;

            await LoadPageAsync(request);
        }
        catch (OperationCanceledException)
        {
            // 预期取消
        }
        catch (Exception ex)
        {
            // 观察分页异常，避免 _ = LoadNextPageAsync() 产生未观察任务异常
            Debug.WriteLine($"[ImgListBoxViewModel] 加载下一页失败: {ex.Message}");
            if (IsCurrent(request))
                ToastService.ShowError($"加载图片列表失败: {ex.Message}");
        }
        finally
        {
            Interlocked.Exchange(ref request.PageInFlight, 0);
        }
    }

    /// <summary>
    /// 从 _allPaths 取下一页路径，在后台创建 ViewModel，追加到列表。
    /// 旧代次或已取消的页结果必须全部释放，且不更新集合或计数。
    /// </summary>
    private async Task LoadPageAsync(LoadRequest request)
    {
        if (!IsCurrent(request))
            return;

        if (_allPaths is not { } paths)
            return;

        var batch = paths.Skip(LoadedCount).Take(PageSize).ToList();
        if (batch.Count == 0)
            return;

        List<ImgListItemViewModel> items;
        var builder = PageBuilderForTests;
        if (builder is not null)
        {
            items = await builder(batch, request.Token);
        }
        else
        {
            // 后台构造页项；取消令牌让切目录/排序能尽快停止旧页构造
            items = await Task.Run(
                () => batch.Select(ImgListItemViewModel.CreateFromPath).ToList(),
                request.Token);
        }

        // 期间 Path/排序已切换或本请求被取消：旧页结果全部 Dispose，不更新集合或计数
        if (!IsCurrent(request) || request.Token.IsCancellationRequested)
        {
            foreach (var item in items)
                item.Dispose();
            return;
        }

        // 代次匹配的 UI 提交：只在此处更新计数、集合与派生属性
        LoadedCount += items.Count;
        if (ImgListItems is not null)
        {
            foreach (var item in items)
                ImgListItems.Add(item);
        }

        NotifyListStateChanged();
    }

    partial void OnSelectedImgItemChanged(ImgListItemViewModel? value)
    {
        if (value?.FilePath is not null)
        {
            _watermarkDesignViewModel.Reset();
            _watermarkDesignViewModel.PreviewFilePath = value.FilePath;
        }
    }

    partial void OnCurrentSortModeChanged(SortMode value) => ApplySortAndReload();
    partial void OnSortAscendingChanged(bool value) => ApplySortAndReload();

    /// <summary>
    /// 排序变化视作新的加载请求：先取消并释放旧 CTS、递增代次并释放旧项，再按新顺序重载首页；
    /// 旧分页/旧页结果因代次不匹配被全部释放，不追加到新排序结果。
    /// </summary>
    private void ApplySortAndReload()
    {
        if (_allPaths is not { Count: > 0 })
            return;

        CancelCurrentRequest();
        var generation = ++_loadGeneration;

        _allPaths = SortPaths(_allPaths).ToList();
        LoadedCount = 0;
        DisposeAndClearItems();
        NotifyListStateChanged();

        var cts = new CancellationTokenSource();
        _loadCts = cts;
        var request = new LoadRequest(cts, generation);
        _currentRequest = request;

        _loadTask = ReloadFirstPageAsync(request);
    }

    /// <summary>排序后重载首页；错误与终态只在当前代次内提交，避免旧排序干扰新状态。</summary>
    private async Task ReloadFirstPageAsync(LoadRequest request)
    {
        try
        {
            IsLoading = true;
            await LoadPageAsync(request);
        }
        catch (OperationCanceledException)
        {
            // 预期取消
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[ImgListBoxViewModel] 排序重载失败: {ex.Message}");
            if (IsCurrent(request))
                ToastService.ShowError($"加载图片列表失败: {ex.Message}");
        }
        finally
        {
            if (IsCurrent(request))
                IsLoading = false;
        }
    }

    /// <summary>取消并释放当前请求的 CTS，同时清除当前请求引用。</summary>
    private void CancelCurrentRequest()
    {
        var previous = _loadCts;
        _loadCts = null;
        _currentRequest = null;

        if (previous is null)
            return;

        try
        {
            previous.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // 已释放的 CTS 再取消属于无害竞争
        }

        previous.Dispose();
    }

    /// <summary>请求是否仍是当前代次且为当前请求；用于所有 UI 提交前的复核。</summary>
    private bool IsCurrent(LoadRequest request)
        => request.Generation == _loadGeneration && ReferenceEquals(request, _currentRequest);

    private void NotifyListStateChanged()
    {
        OnPropertyChanged(nameof(HeaderText));
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(HasMoreItems));
    }

    /// <summary>
    /// 释放旧列表项持有的缩略图并清空集合。
    /// </summary>
    private void DisposeAndClearItems()
    {
        var items = ImgListItems;
        if (items is null)
            return;

        foreach (var item in items)
            item.Dispose();
        items.Clear();
    }

    private IEnumerable<string> SortPaths(IEnumerable<string> paths)
    {
        var comparer = GetComparer();
        return SortAscending
            ? paths.OrderBy(p => p, comparer)
            : paths.OrderByDescending(p => p, comparer);
    }

    private IComparer<string> GetComparer() => CurrentSortMode switch
    {
        SortMode.FileName => Comparer<string>.Create((a, b) =>
            string.Compare(
                System.IO.Path.GetFileNameWithoutExtension(a),
                System.IO.Path.GetFileNameWithoutExtension(b),
                StringComparison.CurrentCultureIgnoreCase)),

        SortMode.FileDate => Comparer<string>.Create((a, b) =>
        {
            var da = SafeGetLastWriteTime(a);
            var db = SafeGetLastWriteTime(b);
            return da.CompareTo(db);
        }),

        SortMode.FileSize => Comparer<string>.Create((a, b) =>
        {
            var sa = SafeGetFileSize(a);
            var sb = SafeGetFileSize(b);
            return sa.CompareTo(sb);
        }),

        SortMode.FileType => Comparer<string>.Create((a, b) =>
        {
            var extCmp = string.Compare(
                System.IO.Path.GetExtension(a),
                System.IO.Path.GetExtension(b),
                StringComparison.CurrentCultureIgnoreCase);
            if (extCmp != 0) return extCmp;
            return string.Compare(
                System.IO.Path.GetFileNameWithoutExtension(a),
                System.IO.Path.GetFileNameWithoutExtension(b),
                StringComparison.CurrentCultureIgnoreCase);
        }),

        _ => Comparer<string>.Default
    };

    private static DateTime SafeGetLastWriteTime(string path)
    {
        try { return File.GetLastWriteTime(path); }
        catch { return DateTime.MinValue; }
    }

    private static long SafeGetFileSize(string path)
    {
        try { return new FileInfo(path).Length; }
        catch { return 0; }
    }
}
