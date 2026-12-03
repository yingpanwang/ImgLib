namespace ImgLib.UI.ViewModels;

/// <summary>
/// 导出选择对话框的视图模型。
/// <para>
/// 订阅所有权：<see cref="ExportDialogItemViewModel.SelectionChanged"/> 只由 <see cref="OnItemsCollectionChanged"/>
/// 一处订阅/退订；<see cref="Initialize"/> 与 <see cref="Dispose"/> 通过逐项移除（携带 OldItems）复用同一释放路径，
/// 不再手工 <c>+=</c>，从而杜绝重复处理器。
/// </para>
/// <para>
/// 批量边界：初始化与全选/取消全选在 <see cref="_bulkUpdate"/> 作用域内只改各项状态，结束后一次性刷新计数、三态与文本；
/// 单项切换以 +1/-1 做 O(1) 通知处理，避免逐项触发全集合扫描（O(N²)）。
/// </para>
/// </summary>
public partial class ExportDialogViewModel : ViewModelBase
{
    /// <summary>释放幂等标记：Closed 与调用方 finally 可能先后触发同一个 Dispose。</summary>
    private bool _disposed;

    /// <summary>批量更新作用域标记：为 true 时抑制单项回调的逐项刷新。</summary>
    private bool _bulkUpdate;

    /// <summary>当前选中数缓存；批量作用域内由发起方直接赋值，单项变化时按增量维护。</summary>
    private int _selectedCount;

    /// <summary>确认时冻结的有序选择快照，供视图一次性读取；取消或未确认时为空。</summary>
    private IReadOnlyList<string> _confirmedPaths = Array.Empty<string>();

    /// <summary>
    /// 用户确认导出（true）还是取消（false）
    /// </summary>
    public bool Confirmed { get; private set; }

    /// <summary>
    /// 用户最终选中的文件路径列表。
    /// 仅在 <see cref="Confirm"/> 时做一次线性枚举并冻结，浏览与切换选择期间不重复枚举。
    /// </summary>
    public IReadOnlyList<string> SelectedPaths => _confirmedPaths;

    /// <summary>
    /// 导出选择列表
    /// </summary>
    public ObservableCollection<ExportDialogItemViewModel> Items { get; }

    /// <summary>
    /// 已选中数量
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExport))]
    public partial int SelectedCount { get; set; }

    /// <summary>
    /// 总数
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial int TotalCount { get; set; }

    /// <summary>列表是否为空：为空时视图显示空状态并禁用导出主操作（spec §5.13 异常①）。</summary>
    public bool IsEmpty => TotalCount == 0;

    /// <summary>是否允许导出：至少选中一项才启用主操作；空/全不选时禁用。</summary>
    public bool CanExport => SelectedCount > 0;

    /// <summary>
    /// 全选 / 取消全选 状态（null = 部分选中）
    /// </summary>
    [ObservableProperty]
    public partial bool? IsAllSelected { get; private set; }

    /// <summary>
    /// 状态文本（如 "已选 5 / 20 张"）
    /// </summary>
    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    public ExportDialogViewModel()
    {
        Items = [];
        Items.CollectionChanged += OnItemsCollectionChanged;
    }

    /// <summary>
    /// 派生状态（计数、三态、文本）刷新次数。仅供测试证明批量操作只做常数次刷新、无 O(N²) 重算。
    /// </summary>
    internal int DerivedStateRefreshCount { get; private set; }

    /// <summary>
    /// 从文件路径列表初始化选择项（默认全部选中）。可重复调用：先释放并逐项移除旧项再重建，
    /// 订阅由 CollectionChanged 统一维护，重复调用不会累积处理器。
    /// </summary>
    public void Initialize(IReadOnlyList<string> filePaths)
    {
        // 逐项释放并移除旧项：Dispose 负责取消/释放缩略图，移除事件（OldItems）负责退订。
        ClearItemsForReset();

        _bulkUpdate = true;
        try
        {
            TotalCount = filePaths.Count;
            _selectedCount = 0;

            foreach (var path in filePaths)
            {
                // 新项默认 IsSelected=true（默认全选）；加入集合时由 NewItems 分支唯一订阅。
                Items.Add(new ExportDialogItemViewModel(path));
            }

            // 默认全选语义：直接令选中数等于条目总数，而非逐项扫描。
            _selectedCount = Items.Count;

            // 防御性对齐：若某项默认状态被外部改动，批量作用域内纠正为全选且不触发逐项刷新。
            foreach (var item in Items)
            {
                if (!item.IsSelected)
                    item.IsSelected = true;
            }
        }
        finally
        {
            _bulkUpdate = false;
        }

        // 批量结束后仅刷新一次计数、三态与文本。
        UpdateDerivedState();
    }

    /// <summary>
    /// 切换全选 / 取消全选。批量作用域内逐项只改状态，结束统一刷新，工作量与条目数呈线性。
    /// </summary>
    [RelayCommand]
    public void ToggleSelectAll()
    {
        bool newValue = IsAllSelected != true; // 当前非全选 → 设为全选

        _bulkUpdate = true;
        try
        {
            foreach (var item in Items)
            {
                item.IsSelected = newValue;
            }

            // 全选/取消全选为统一结果，无需逐项累加。
            _selectedCount = newValue ? Items.Count : 0;
        }
        finally
        {
            _bulkUpdate = false;
        }

        UpdateDerivedState();
    }

    /// <summary>
    /// 确认导出：在此一次性线性枚举并冻结有序选择，供视图读取。
    /// </summary>
    [RelayCommand]
    public void Confirm()
    {
        Confirmed = true;
        _confirmedPaths = Items.Where(i => i.IsSelected).Select(i => i.FilePath).ToArray();
    }

    /// <summary>
    /// 取消导出：清空确认快照。
    /// </summary>
    [RelayCommand]
    public void Cancel()
    {
        Confirmed = false;
        _confirmedPaths = Array.Empty<string>();
    }

    /// <summary>
    /// 单项选中变化：以 +1/-1 增量维护计数，再以 O(1) 方式重算三态与文本。
    /// 批量作用域内直接返回，由发起方结束后统一刷新。
    /// </summary>
    private void OnItemSelectionChanged(ExportDialogItemViewModel item, bool oldValue, bool newValue)
    {
        if (_bulkUpdate)
            return;

        int delta = (newValue ? 1 : 0) - (oldValue ? 1 : 0);
        if (delta == 0)
            return;

        _selectedCount += delta;
        UpdateDerivedState();
    }

    /// <summary>
    /// 集合变更时唯一管理逐项订阅，防止内存泄漏；同时不承担任何计数职责。
    /// 注意：不使用 <see cref="ObservableCollection{T}.Clear"/>（触发 Reset 且丢失 OldItems），
    /// 统一以逐项移除触发 OldItems 来复用此处退订。
    /// </summary>
    private void OnItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null)
        {
            foreach (ExportDialogItemViewModel item in e.OldItems)
                item.SelectionChanged -= OnItemSelectionChanged;
        }
        if (e.NewItems != null)
        {
            foreach (ExportDialogItemViewModel item in e.NewItems)
                item.SelectionChanged += OnItemSelectionChanged;
        }
    }

    /// <summary>
    /// 一次性刷新派生状态：仅依据缓存的选中数与总数计算三态和文本，不再扫描集合。
    /// </summary>
    private void UpdateDerivedState()
    {
        SelectedCount = _selectedCount;
        IsAllSelected = _selectedCount == 0
            ? false
            : (_selectedCount >= TotalCount ? true : null);
        StatusText = $"已选 {_selectedCount} / {TotalCount} 张";
        DerivedStateRefreshCount++;
    }

    /// <summary>
    /// 逐项释放并移除所有旧项。先 Dispose（资源所有权），再移除（订阅所有权由 CollectionChanged 承接），
    /// 保证旧项既不残留位图也不再收到回调。
    /// </summary>
    private void ClearItemsForReset()
    {
        for (int i = Items.Count - 1; i >= 0; i--)
        {
            ExportDialogItemViewModel item = Items[i];
            item.Dispose();
            Items.RemoveAt(i);
        }
    }

    /// <summary>
    /// 关闭对话框时统一清理：逐项释放缩略图、退订集合与逐项属性、清空旧项与确认快照。
    /// 保持 internal 不扩大公共 API；与视图 Closed 共用同一幂等入口，重复调用安全。
    /// </summary>
    internal void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        // 先释放并逐项移除（移除事件负责退订），再断开集合订阅本身。
        ClearItemsForReset();
        Items.CollectionChanged -= OnItemsCollectionChanged;

        _selectedCount = 0;
        _confirmedPaths = Array.Empty<string>();
        SelectedCount = 0;
        TotalCount = 0;
        IsAllSelected = false;
        StatusText = string.Empty;
    }
}
