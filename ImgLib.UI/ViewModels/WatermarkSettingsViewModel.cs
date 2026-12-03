using Avalonia.Platform.Storage;
using System.Windows.Input;
namespace ImgLib.UI.ViewModels;

public partial class WatermarkSettingsViewModel : ViewModelBase
{
    [ObservableProperty]
    public partial WatermarkSettings Settings { get; set; }

    [ObservableProperty]
    public partial ObservableCollection<ExifInfoNode> ExifInfoTree { get; private set; } = new();

    [ObservableProperty]
    public partial ExifInfo? ExifInfo { set; get; }

    // 图片基础信息
    [ObservableProperty]
    public partial ImgFileDescViewModel ImageInfo { get; set; } = new();

    // ═══ 圆角预设 ═══
    private static readonly float[] CornerRadiusPresets = [0, 15, 45, 80, 120];

    [ObservableProperty]
    public partial int CornerRadiusPresetIndex { get; set; } = 2;

    [ObservableProperty]
    public partial bool IsCornerRadiusCustom { get; set; }

    partial void OnCornerRadiusPresetIndexChanged(int value)
    {
        if (value >= 0 && value < CornerRadiusPresets.Length)
        {
            IsCornerRadiusCustom = false;
            Settings.CornerRadius = CornerRadiusPresets[value];
        }
        else
        {
            IsCornerRadiusCustom = true;
        }
    }

    // ═══ 虚化预设 ═══
    private static readonly float[] BlurSigmaPresets = { 0, 10, 25, 50, 80 };

    [ObservableProperty]
    public partial int BlurSigmaPresetIndex { get; set; } = 2;

    [ObservableProperty]
    public partial bool IsBlurSigmaCustom { get; set; }

    partial void OnBlurSigmaPresetIndexChanged(int value)
    {
        if (value >= 0 && value < BlurSigmaPresets.Length)
        {
            IsBlurSigmaCustom = false;
            Settings.BlurSigma = BlurSigmaPresets[value];
        }
        else
        {
            IsBlurSigmaCustom = true;
        }
    }

    // ═══ 阴影偏移预设 ═══
    private static readonly (float X, float Y)[] ShadowOffsetPresets =
        [(0, 0), (20, 20), (50, 50), (80, 80)];

    [ObservableProperty]
    public partial int ShadowOffsetPresetIndex { get; set; } = 2;

    [ObservableProperty]
    public partial bool IsShadowOffsetCustom { get; set; }

    partial void OnShadowOffsetPresetIndexChanged(int value)
    {
        if (value >= 0 && value < ShadowOffsetPresets.Length)
        {
            IsShadowOffsetCustom = false;
            (Settings.ShadowOffsetX, Settings.ShadowOffsetY) = ShadowOffsetPresets[value];
        }
        else
        {
            IsShadowOffsetCustom = true;
        }
    }

    // ═══ 文字阴影偏移预设 ═══
    private static readonly (float X, float Y)[] TextShadowOffsetPresets =
        [(0, 0), (1, 1), (2, 2), (4, 4), (8, 8)];

    [ObservableProperty]
    public partial int TextShadowOffsetPresetIndex { get; set; } = 2;

    [ObservableProperty]
    public partial bool IsTextShadowOffsetCustom { get; set; }

    partial void OnTextShadowOffsetPresetIndexChanged(int value)
    {
        if (value >= 0 && value < TextShadowOffsetPresets.Length)
        {
            IsTextShadowOffsetCustom = false;
            var (x, y) = TextShadowOffsetPresets[value];
            // 同步到选中的水印项
            if (SelectedWatermarkText != null)
            {
                SelectedWatermarkText.ShadowOffsetX = x;
                SelectedWatermarkText.ShadowOffsetY = y;
            }
        }
        else
        {
            IsTextShadowOffsetCustom = true;
        }
    }

    // ═══ 文字阴影模糊预设 ═══
    private static readonly float[] TextShadowSigmaPresets = [0, 2, 5, 10, 15];

    [ObservableProperty]
    public partial int TextShadowSigmaPresetIndex { get; set; } = 2;

    [ObservableProperty]
    public partial bool IsTextShadowSigmaCustom { get; set; }

    partial void OnTextShadowSigmaPresetIndexChanged(int value)
    {
        if (value >= 0 && value < TextShadowSigmaPresets.Length)
        {
            IsTextShadowSigmaCustom = false;
            // 同步到选中的水印项
            if (SelectedWatermarkText != null)
                SelectedWatermarkText.ShadowSigma = TextShadowSigmaPresets[value];
        }
        else
        {
            IsTextShadowSigmaCustom = true;
        }
    }

    // 水印预览文本
    [ObservableProperty]
    public partial string PreviewWatermarkText { get; private set; } = string.Empty;

    // 水印颜色画笔
    [ObservableProperty]
    public partial IBrush? WatermarkColorBrush { get; private set; }

    // 水印阴影颜色画笔
    [ObservableProperty]
    public partial IBrush? WatermarkShadowColorBrush { get; private set; }

    // 水印边框颜色画笔
    [ObservableProperty]
    public partial IBrush? WatermarkBorderColorBrush { get; private set; }

    // 水平对齐索引
    [ObservableProperty]
    public partial int HorizontalAlignIndex { get; set; } = 1;

    // 高级水平锚点索引
    [ObservableProperty]
    public partial int AdvancedHAlignIndex { get; set; } = 1;

    // 高级垂直锚点索引
    [ObservableProperty]
    public partial int AdvancedVAlignIndex { get; set; } = 2;

    // 高级定位 X 百分比 (0-100)
    [ObservableProperty]
    private int _positionXPercent = 50;

    partial void OnPositionXPercentChanged(int value)
    {
        if (SelectedWatermarkText is { } t)
            t.PositionX = value / 100f;
    }

    // 高级定位 Y 百分比 (0-100)
    [ObservableProperty]
    private int _positionYPercent = 50;

    partial void OnPositionYPercentChanged(int value)
    {
        if (SelectedWatermarkText is { } t)
            t.PositionY = value / 100f;
    }

    // ═══ EXIF 字段选择 ═══
    /// <summary>
    /// 可选的 EXIF 字段列表（从配置文件加载显示名称映射）
    /// </summary>
    public ObservableCollection<ExifFieldItem> ExifFieldItems { get; } = new();

    // ═══ 多水印文本 ═══
    /// <summary>
    /// 水印文本项列表（绑定到 Settings.WatermarkTextItems）
    /// </summary>
    public ObservableCollection<WatermarkTextItemSettings> WatermarkTextItems => Settings.WatermarkTextItems;

    /// <summary>
    /// 当前选中的水印文本项索引
    /// </summary>
    [ObservableProperty]
    public partial int SelectedWatermarkTextIndex { get; set; }

    /// <summary>
    /// 当前选中的水印文本项（用于编辑面板绑定）
    /// </summary>
    public WatermarkTextItemSettings? SelectedWatermarkText
    {
        get
        {
            if (SelectedWatermarkTextIndex >= 0 && SelectedWatermarkTextIndex < WatermarkTextItems.Count)
                return WatermarkTextItems[SelectedWatermarkTextIndex];
            return null;
        }
    }

    /// <summary>
    /// 是否可以删除当前水印（至少保留一项时才能删除当前项，但总数 > 1 时允许）
    /// </summary>
    public bool CanRemoveWatermarkText => WatermarkTextItems.Count > 1;

    /// <summary>
    /// 当前选中项是否可以上移
    /// </summary>
    public bool CanMoveUp => SelectedWatermarkTextIndex > 0;

    /// <summary>
    /// 当前选中项是否可以下移
    /// </summary>
    public bool CanMoveDown => SelectedWatermarkTextIndex >= 0 && SelectedWatermarkTextIndex < WatermarkTextItems.Count - 1;

    /// <summary>
    /// 存储提供程序（由 View 注入，用于弹出保存文件对话框）
    /// </summary>
    public IStorageProvider? StorageProvider { get; set; }

    private WatermarkSettings? _currentSettings;

    /// <summary>应用预设期间抑制中间回调，避免把旧派生值写回新设置或触发多次预览。</summary>
    private bool _isApplyingSettings;

    /// <summary>释放幂等标记：Dispose 之后不再接受消息或属性回调。</summary>
    private bool _disposed;

    /// <summary>
    /// 当前 EXIF 上下文的只读替换快照缓存。preview 文本与菜单在同一上下文内共用一次
    /// <see cref="ExifInfo.GetTemplateReplacements"/> 结果，避免逐项或逐次重复构造。
    /// </summary>
    private readonly object _replacementsLock = new();
    private ExifInfo? _replacementsOwner;
    private IReadOnlyDictionary<string, string?>? _replacementsSnapshot;

    /// <summary>预览请求计数，供测试断言"加载预设后只请求一次"。</summary>
    internal int PreviewRequestCount { get; private set; }

    public WatermarkSettingsViewModel() : this(null, null)
    {
    }

    public WatermarkSettingsViewModel(ImageGenerateOption? option = null, ExifInfo? exifInfo = null)
    {
        // 构造阶段暂不触发属性变化链：初始 Settings 在下方显式订阅一次，
        // 否则生成的 setter 会再经 OnSettingsChanged 订阅一次，造成重复处理器。
        _isApplyingSettings = true;
        try
        {
            Settings = new WatermarkSettings();
        }
        finally
        {
            _isApplyingSettings = false;
        }

        if (option != null)
        {
            Settings.FromImageGenerateOption(option);
        }

        ExifInfo = exifInfo;

        LoadExifFieldItems();

        UpdatePreviewText();
        UpdateColorBrushes();

        // 监听 Settings 属性变化
        _currentSettings = Settings;
        _currentSettings.PropertyChanged += OnSettingsPropertyChanged;

        // 订阅水印文本集合及每一项变化，保证只有一份处理器。
        AttachTextItems(Settings.WatermarkTextItems);

        // 根据当前设置值初始化预设索引
        InitializePresetIndices();

        // 初始化水印文本选中索引
        if (Settings.WatermarkTextItems.Count > 0)
            SelectedWatermarkTextIndex = 0;

        // 注册消息：加载水印设置文件
        WeakReferenceMessenger.Default.Register<LoadWatermarkSettingsMessage>(this, (r, m) =>
        {
            Settings = m.Settings;
            ToastService.ShowSuccess("水印设置已加载");
        });
    }

    /// <summary>
    /// 测试可见：覆盖预设目录，便于在临时目录验证新旧保存命令的等价行为；
    /// 生产环境始终为 null，从而使用系统 AppData 预设目录。
    /// </summary>
    internal string? PresetsDirectoryOverride { get; set; }

    /// <summary>保存当前水印设置到系统 AppData 预设目录（正确拼写入口）。</summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    public Task SaveWatermarkSettings() => SaveWatermarkSettingsCoreAsync();

    /// <summary>
    /// 保存当前水印设置（旧拼写兼容入口，保留至下一个主版本）。
    /// 推荐使用 <see cref="SaveWatermarkSettings"/>；两者委托同一私有保存实现，
    /// 文件命名、异常通知与 <see cref="SettingsFileSavedMessage"/> 广播行为完全一致。
    /// </summary>
    [RelayCommand(AllowConcurrentExecutions = false)]
    public Task SaveWartermarkSettings() => SaveWatermarkSettingsCoreAsync();

    /// <summary>
    /// 旧/新保存命令共享的私有实现：确保两条公共入口在保存、异常与消息广播上不可分叉。
    /// </summary>
    private async Task SaveWatermarkSettingsCoreAsync()
    {
        try
        {
            var presetsDir = PresetsDirectoryOverride ?? WatermarkSettingListViewModel.PresetsDirectory;

            // 确保目录存在
            if (!Directory.Exists(presetsDir))
                Directory.CreateDirectory(presetsDir);

            // 自动生成文件名：水印设置_yyyyMMdd_HHmmss.json
            var fileName = $"水印设置_{DateTime.Now:yyyyMMdd_HHmmss}.json";
            var filePath = Path.Combine(presetsDir, fileName);

            var json = JsonSerializer.Serialize(Settings, ImgLibUIJsonContext.Default.WatermarkSettings);
            await File.WriteAllTextAsync(filePath, json, Encoding.UTF8);

            ToastService.ShowSuccess($"水印设置已保存: {fileName}");
            WeakReferenceMessenger.Default.Send(new SettingsFileSavedMessage(filePath));
        }
        catch (Exception ex)
        {
            ToastService.ShowError($"保存水印设置失败: {ex.Message}");
        }
    }

    /// <summary>添加新的水印文本项</summary>
    [RelayCommand]
    private void AddWatermarkText()
    {
        var newItem = new WatermarkTextItemSettings();
        // 集合变化处理器负责订阅新项，这里不再手工订阅，避免重复回调。
        WatermarkTextItems.Add(newItem);
        SelectedWatermarkTextIndex = WatermarkTextItems.Count - 1;
        RefreshCanExecuteState();
        RequestPreview();
    }

    /// <summary>删除当前选中的水印文本项</summary>
    [RelayCommand(CanExecute = nameof(CanRemoveWatermarkText))]
    private void RemoveWatermarkText()
    {
        if (!CanRemoveWatermarkText || SelectedWatermarkTextIndex < 0)
            return;

        var idx = SelectedWatermarkTextIndex;
        var item = WatermarkTextItems[idx];
        // 集合变化处理器负责退订被移除项。
        WatermarkTextItems.RemoveAt(idx);

        // 调整选中索引
        if (idx >= WatermarkTextItems.Count)
            SelectedWatermarkTextIndex = WatermarkTextItems.Count - 1;
        else
            SelectedWatermarkTextIndex = idx;

        RefreshCanExecuteState();
        RequestPreview();
    }

    /// <summary>将当前选中的水印文本项上移</summary>
    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveWatermarkTextUp()
    {
        if (!CanMoveUp) return;

        var idx = SelectedWatermarkTextIndex;
        WatermarkTextItems.Move(idx, idx - 1);
        SelectedWatermarkTextIndex = idx - 1;
        RequestPreview();
    }

    /// <summary>将当前选中的水印文本项下移</summary>
    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveWatermarkTextDown()
    {
        if (!CanMoveDown) return;

        var idx = SelectedWatermarkTextIndex;
        WatermarkTextItems.Move(idx, idx + 1);
        SelectedWatermarkTextIndex = idx + 1;
        RequestPreview();
    }

    /// <summary>刷新 CanExecute 状态（CanRemove/CanMoveUp/CanMoveDown）</summary>
    private void RefreshCanExecuteState()
    {
        OnPropertyChanged(nameof(CanRemoveWatermarkText));
        OnPropertyChanged(nameof(CanMoveUp));
        OnPropertyChanged(nameof(CanMoveDown));
        OnPropertyChanged(nameof(SelectedWatermarkText));
        RemoveWatermarkTextCommand.NotifyCanExecuteChanged();
        MoveWatermarkTextUpCommand.NotifyCanExecuteChanged();
        MoveWatermarkTextDownCommand.NotifyCanExecuteChanged();
    }

    /// <summary>水印文本项属性变化时的处理（触发预览）</summary>
    private void OnWatermarkTextItemPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // 应用预设期间抑制中间回调，等待作用域结束后统一刷新。
        if (_isApplyingSettings)
            return;

        // 模板变化时刷新预览文本
        if (e.PropertyName == nameof(WatermarkTextItemSettings.Template))
        {
            UpdatePreviewText();
        }

        // PositionX/Y 变化时同步百分比属性
        if (e.PropertyName == nameof(WatermarkTextItemSettings.PositionX))
        {
            if (sender is WatermarkTextItemSettings s)
                PositionXPercent = (int)Math.Round(s.PositionX * 100);
        }
        else if (e.PropertyName == nameof(WatermarkTextItemSettings.PositionY))
        {
            if (sender is WatermarkTextItemSettings s)
                PositionYPercent = (int)Math.Round(s.PositionY * 100);
        }

        // 属性变化时更新选中项绑定
        OnPropertyChanged(nameof(SelectedWatermarkText));

        RequestPreview();
    }

    /// <summary>触发预览请求（带防抖由 WatermarkDesignViewModel 处理）。</summary>
    /// <param name="force">true 表示忽略自动预览开关，用于"加载预设后强制刷新一次图像"。</param>
    private void RequestPreview(bool force = false)
    {
        if (!force && !SystemSettingsService.Current.PreviewSettings.AutoPreview)
            return;

        PreviewRequestCount++;
        WeakReferenceMessenger.Default.Send(new PreviewRequestedMessage());
    }

    /// <summary>手动触发预览（按钮点击，忽略自动预览开关）</summary>
    [RelayCommand]
    private void TriggerPreview()
    {
        RequestPreview(force: true);
    }

    /// <summary>EXIF 映射回退警告是否已提示过（进程级，保证 UI 只提示一次）。</summary>
    private static int _exifMappingWarningShown;

    /// <summary>测试可见：实际发出的回退警告次数。</summary>
    internal static int ExifMappingWarningCount { get; private set; }

    /// <summary>测试用：重置一次性警告状态，避免跨用例污染。</summary>
    internal static void ResetExifMappingWarningForTests()
    {
        Interlocked.Exchange(ref _exifMappingWarningShown, 0);
        ExifMappingWarningCount = 0;
    }

    /// <summary>
    /// 从配置文件加载 EXIF 字段项。直接消费服务返回的只读快照，避免为每个字段复制字典；
    /// 若配置存在但损坏则按进程只提示一次非阻断警告。
    /// </summary>
    private void LoadExifFieldItems()
    {
        ExifFieldMappingResult result = ExifFieldConfigService.LoadMappingsWithDiagnostics();

        ExifFieldItems.Clear();
        foreach (KeyValuePair<string, string> kvp in result.Mappings)
        {
            ExifFieldItems.Add(new ExifFieldItem(kvp.Key, kvp.Value));
        }

        NotifyExifMappingFallbackOnce(result);
    }

    /// <summary>
    /// 配置损坏/空/结构错误等情况下发出一次性非阻断警告。
    /// 使用进程级标记确保多个视图模型实例不会重复提示；仅"配置文件缺失"不提示（属正常默认）。
    /// </summary>
    internal static void NotifyExifMappingFallbackOnce(ExifFieldMappingResult result)
    {
        if (!result.HasConfigProblem)
            return;

        // 原子抢占：仅第一个调用方负责提示，后续实例直接返回。
        if (Interlocked.Exchange(ref _exifMappingWarningShown, 1) != 0)
            return;

        ExifMappingWarningCount++;
        ToastService.ShowWarning("EXIF 字段映射配置不可用，已回退内置默认映射。");
    }

    partial void OnSettingsChanged(WatermarkSettings oldValue, WatermarkSettings newValue)
    {
        // 应用预设期间由 ApplySettingsCore 统一控制，避免重入。
        if (_isApplyingSettings)
            return;

        ApplySettingsCore(oldValue, newValue);
    }

    /// <summary>
    /// 在单一应用作用域内完成预设的全状态同步：先退订旧对象、抑制中间回调，
    /// 同步所有派生状态后再唯一订阅新对象，作用域结束后只请求一次图像刷新。
    /// </summary>
    private void ApplySettingsCore(WatermarkSettings? oldValue, WatermarkSettings? newValue)
    {
        _isApplyingSettings = true;
        try
        {
            if (oldValue != null)
            {
                oldValue.PropertyChanged -= OnSettingsPropertyChanged;
                DetachTextItems(oldValue.WatermarkTextItems);
            }

            _currentSettings = newValue;

            if (newValue != null)
            {
                newValue.PropertyChanged += OnSettingsPropertyChanged;
                AttachTextItems(newValue.WatermarkTextItems);
            }

            SyncAllDerivedState();
        }
        finally
        {
            _isApplyingSettings = false;
        }

        // 无论自动预览开关如何，加载预设后只强制刷新一次图像。
        RequestPreview(force: true);
    }

    /// <summary>同步全部派生展示状态，确保与新设置一致且不残留旧值。</summary>
    private void SyncAllDerivedState()
    {
        int count = WatermarkTextItems.Count;
        int index = count == 0
            ? -1
            : (SelectedWatermarkTextIndex < 0 || SelectedWatermarkTextIndex >= count
                ? 0
                : SelectedWatermarkTextIndex);

        if (SelectedWatermarkTextIndex != index)
            SelectedWatermarkTextIndex = index;

        UpdatePreviewText();
        UpdateColorBrushes();
        OnPropertyChanged(nameof(SelectedWatermarkText));

        SyncSelectedTextIndices();
        InitializePresetIndices();
        RefreshCanExecuteState();
    }

    /// <summary>把选中文本项的定位值同步到扁平索引属性。</summary>
    private void SyncSelectedTextIndices()
    {
        if (SelectedWatermarkText is not { } text)
            return;

        HorizontalAlignIndex = text.HorizontalAlignment switch
        {
            "Left" => 0,
            "Right" => 2,
            _ => 1,
        };
        AdvancedHAlignIndex = text.AdvancedHAlign switch
        {
            "Left" => 0,
            "Right" => 2,
            _ => 1,
        };
        AdvancedVAlignIndex = text.AdvancedVAlign switch
        {
            "Top" => 0,
            "Center" => 1,
            _ => 2,
        };
        PositionXPercent = (int)Math.Round(text.PositionX * 100);
        PositionYPercent = (int)Math.Round(text.PositionY * 100);
    }

    public ICommand GetExifInfoCommand => new RelayCommand(
            () => BuildExifInfoTree()
        );

    public void BuildExifInfoTree()
    {
        if (ExifInfo == null)
            return;

        ExifInfoTree.Clear();

        // 按实际运行时类型选择源生成类型信息，Nikon 上下文不能以基类型序列化而丢专属字段。
        using JsonDocument exifDoc = ExifInfo switch
        {
            NikonExifInfo nikon => JsonSerializer.SerializeToDocument(
                nikon, ImgLibUIJsonContext.Default.NikonExifInfo),
            _ => JsonSerializer.SerializeToDocument(
                ExifInfo, ImgLibUIJsonContext.Default.ExifInfo),
        };

        var es = exifDoc.RootElement.EnumerateObject();
        foreach (var item in es)
        {
            ExifInfoTree.Add(new ExifInfoNode(item.Name, item.Value.GetString()));
        }
    }

    partial void OnExifInfoChanged(ExifInfo? value)
    {
        ExifInfoTree.Clear();
        // 切换元数据上下文时菜单快照失效，后续由预加载按代次重新发布。
        ResetExifMenuSnapshot();
        UpdatePreviewText();
    }

    partial void OnHorizontalAlignIndexChanged(int value)
    {
        var alignment = value switch
        {
            0 => "Left",
            1 => "Center",
            2 => "Right",
            _ => "Center"
        };

        if (SelectedWatermarkText != null)
            SelectedWatermarkText.HorizontalAlignment = alignment;
    }

    partial void OnAdvancedHAlignIndexChanged(int value)
    {
        var align = value switch
        {
            0 => "Left",
            1 => "Center",
            2 => "Right",
            _ => "Center"
        };

        if (SelectedWatermarkText != null)
            SelectedWatermarkText.AdvancedHAlign = align;
    }

    partial void OnAdvancedVAlignIndexChanged(int value)
    {
        var align = value switch
        {
            0 => "Top",
            1 => "Center",
            2 => "Bottom",
            _ => "Bottom"
        };

        if (SelectedWatermarkText != null)
            SelectedWatermarkText.AdvancedVAlign = align;
    }

    partial void OnSelectedWatermarkTextIndexChanged(int value)
    {
        UpdatePreviewText();
        UpdateColorBrushes();
        RefreshCanExecuteState();
        OnPropertyChanged(nameof(SelectedWatermarkText));

        // 将选中项的值同步到扁平索引属性（使预设系统正常工作）
        SyncSelectedTextIndices();
        InitializePresetIndices();
    }

    private void OnSettingsPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // 应用预设期间抑制中间回调，避免重复预览与旧派生值回写。
        if (_isApplyingSettings)
            return;

        // 更新预览文本和颜色画笔
        UpdatePreviewText();
        UpdateColorBrushes();

        Debug.WriteLine($"[WatermarkSettingsViewModel] 属性变化: {e.PropertyName}");
        RequestPreview();
    }

    private void UpdatePreviewText()
    {
        // 多水印模式：预览选中的水印项
        if (SelectedWatermarkText != null && ExifInfo != null)
        {
            try
            {
                // 复用当前上下文唯一一次替换快照，避免每次属性变化都重读元数据。
                PreviewWatermarkText = WatermarkTemplateFormatter.Format(
                    SelectedWatermarkText.Template, GetReplacementsSnapshot(ExifInfo));
            }
            catch (Exception ex)
            {
                // 元数据不可读时降级为原始模板，避免界面线程因 EXIF 读取失败而中断。
                Debug.WriteLine($"[WatermarkSettingsViewModel] 预览文本格式化失败: {ex.Message}");
                PreviewWatermarkText = SelectedWatermarkText.Template;
            }
        }
        else if (SelectedWatermarkText != null)
        {
            PreviewWatermarkText = SelectedWatermarkText.Template;
        }
        else
        {
            PreviewWatermarkText = string.Empty;
        }
    }

    private void UpdateColorBrushes()
    {
        // 多水印模式：使用选中项的颜色
        if (SelectedWatermarkText != null)
        {
            WatermarkColorBrush = ParseColorBrush(SelectedWatermarkText.ColorHex, Colors.White);
            WatermarkShadowColorBrush = ParseColorBrush(
                SelectedWatermarkText.ShadowColorHex, Color.FromArgb(128, 0, 0, 0));
            WatermarkBorderColorBrush = ParseColorBrush(SelectedWatermarkText.BorderColorHex, Colors.Lime);
        }
        else
        {
            WatermarkColorBrush = ParseColorBrush("#FFFFFF", Colors.White);
            WatermarkShadowColorBrush = ParseColorBrush("#80000000", Color.FromArgb(128, 0, 0, 0));
            WatermarkBorderColorBrush = ParseColorBrush("#00FF00", Colors.Lime);
        }
    }

    internal static IBrush ParseColorBrush(string? colorHex, Color fallback)
    {
        var logicalFallback = new ArgbColor(fallback.A, fallback.R, fallback.G, fallback.B);
        ArgbColor color = ColorHexParser.ParseOrFallback(colorHex, logicalFallback);
        return new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));
    }

    /// <summary>
    /// 根据当前 Settings 值检测匹配的预设，初始化预设索引和自定义模式标志
    /// </summary>
    private void InitializePresetIndices()
    {
        // 圆角
        int crIdx = Array.IndexOf(CornerRadiusPresets, Settings.CornerRadius);
        CornerRadiusPresetIndex = crIdx >= 0 ? crIdx : CornerRadiusPresets.Length;
        IsCornerRadiusCustom = crIdx < 0;

        // 虚化
        int bsIdx = Array.IndexOf(BlurSigmaPresets, Settings.BlurSigma);
        BlurSigmaPresetIndex = bsIdx >= 0 ? bsIdx : BlurSigmaPresets.Length;
        IsBlurSigmaCustom = bsIdx < 0;

        // 阴影偏移 (需要同时匹配 X 和 Y)
        int soIdx = -1;
        for (int i = 0; i < ShadowOffsetPresets.Length; i++)
        {
            if (Math.Abs(ShadowOffsetPresets[i].X - Settings.ShadowOffsetX) < 0.01f &&
                Math.Abs(ShadowOffsetPresets[i].Y - Settings.ShadowOffsetY) < 0.01f)
            {
                soIdx = i;
                break;
            }
        }
        ShadowOffsetPresetIndex = soIdx >= 0 ? soIdx : ShadowOffsetPresets.Length;
        IsShadowOffsetCustom = soIdx < 0;

        // 文字阴影偏移
        var selText = SelectedWatermarkText;
        int tsoIdx = -1;
        for (int i = 0; i < TextShadowOffsetPresets.Length; i++)
        {
            if (Math.Abs(TextShadowOffsetPresets[i].X - (selText?.ShadowOffsetX ?? 0)) < 0.01f &&
                Math.Abs(TextShadowOffsetPresets[i].Y - (selText?.ShadowOffsetY ?? 0)) < 0.01f)
            {
                tsoIdx = i;
                break;
            }
        }
        TextShadowOffsetPresetIndex = tsoIdx >= 0 ? tsoIdx : TextShadowOffsetPresets.Length;
        IsTextShadowOffsetCustom = tsoIdx < 0;

        // 文字阴影模糊
        int tssIdx = Array.IndexOf(TextShadowSigmaPresets, selText?.ShadowSigma ?? 0);
        TextShadowSigmaPresetIndex = tssIdx >= 0 ? tssIdx : TextShadowSigmaPresets.Length;
        IsTextShadowSigmaCustom = tssIdx < 0;
    }

    /// <summary>
    /// 订阅文本集合与每一项变化。集合变化处理器统一负责后续增删项的订阅，
    /// 保证外部直接增删也只有一份处理器。
    /// </summary>
    private void AttachTextItems(ObservableCollection<WatermarkTextItemSettings> items)
    {
        items.CollectionChanged += OnTextItemsCollectionChanged;
        foreach (var item in items)
        {
            item.PropertyChanged += OnWatermarkTextItemPropertyChanged;
        }
    }

    /// <summary>退订文本集合与每一项变化。</summary>
    private void DetachTextItems(ObservableCollection<WatermarkTextItemSettings> items)
    {
        items.CollectionChanged -= OnTextItemsCollectionChanged;
        foreach (var item in items)
        {
            item.PropertyChanged -= OnWatermarkTextItemPropertyChanged;
        }
    }

    /// <summary>集合增删时同步单项订阅并刷新命令可用状态。</summary>
    private void OnTextItemsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null)
        {
            foreach (WatermarkTextItemSettings item in e.OldItems)
                item.PropertyChanged -= OnWatermarkTextItemPropertyChanged;
        }

        if (e.NewItems != null)
        {
            foreach (WatermarkTextItemSettings item in e.NewItems)
                item.PropertyChanged += OnWatermarkTextItemPropertyChanged;
        }

        RefreshCanExecuteState();
        OnPropertyChanged(nameof(SelectedWatermarkText));
    }

    // ═══ EXIF 菜单快照 ═══
    /// <summary>
    /// 当前图片上下文已解析的 EXIF 字段快照。未就绪时为空，菜单只显示禁用加载项。
    /// </summary>
    internal IReadOnlyList<ExifMenuEntry> ExifFieldValues { get; private set; } = Array.Empty<ExifMenuEntry>();

    /// <summary>当前上下文的 EXIF 菜单是否已完成预加载。</summary>
    internal bool IsExifMenuReady { get; private set; }

    /// <summary>
    /// 每上下文只调用一次 <see cref="ExifInfo.GetTemplateReplacements"/>，与字段映射合并为已解析值快照。
    /// </summary>
    internal IReadOnlyList<ExifMenuEntry> BuildExifFieldValues(
        ExifInfo exif,
        IReadOnlyList<ExifFieldItem>? definitions = null)
    {
        ArgumentNullException.ThrowIfNull(exif);

        IReadOnlyList<ExifFieldItem> fields = definitions ?? ExifFieldItems.ToArray();
        IReadOnlyDictionary<string, string?> replacements = GetReplacementsSnapshot(exif);

        var values = new List<ExifMenuEntry>(fields.Count);
        foreach (var field in fields)
        {
            replacements.TryGetValue(field.Key, out string? resolved);
            values.Add(new ExifMenuEntry(field.Key, field.DisplayName, field.Placeholder, resolved));
        }
        return values;
    }

    /// <summary>
    /// 取得指定 EXIF 上下文的只读替换快照。同一上下文只调用一次
    /// <see cref="ExifInfo.GetTemplateReplacements"/>，供预览文本与菜单共同复用。
    /// </summary>
    internal IReadOnlyDictionary<string, string?> GetReplacementsSnapshot(ExifInfo exif)
    {
        ArgumentNullException.ThrowIfNull(exif);

        lock (_replacementsLock)
        {
            if (ReferenceEquals(_replacementsOwner, exif) && _replacementsSnapshot != null)
                return _replacementsSnapshot;

            // 仅在成功取得快照后才更新缓存；失败时保留旧上下文，异常由调用方降级处理。
            IReadOnlyDictionary<string, string?> snapshot = exif.GetTemplateReplacements();
            _replacementsOwner = exif;
            _replacementsSnapshot = snapshot;
            return snapshot;
        }
    }

    /// <summary>在 UI 线程发布已就绪的菜单快照，并通知视图重建菜单。</summary>
    internal void PublishExifFieldValues(IReadOnlyList<ExifMenuEntry> values)
    {
        ExifFieldValues = values ?? Array.Empty<ExifMenuEntry>();
        IsExifMenuReady = true;
        OnPropertyChanged(nameof(IsExifMenuReady));
        OnPropertyChanged(nameof(ExifFieldValues));
    }

    /// <summary>重置菜单快照为未就绪，菜单仅显示禁用加载项。</summary>
    internal void ResetExifMenuSnapshot()
    {
        ExifFieldValues = Array.Empty<ExifMenuEntry>();
        IsExifMenuReady = false;
        OnPropertyChanged(nameof(IsExifMenuReady));
        OnPropertyChanged(nameof(ExifFieldValues));
    }

    /// <summary>
    /// 释放本 ViewModel 持有的消息与属性/集合订阅。保持 internal 以免扩大公共 API 基线；
    /// 由应用退出或宿主统一调用，重复调用安全。释放后不再接受 LoadWatermarkSettingsMessage。
    /// </summary>
    internal void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        // 注销全局消息，避免应用退出后仍被 Messenger 回调。
        WeakReferenceMessenger.Default.Unregister<LoadWatermarkSettingsMessage>(this);

        // 退订当前设置对象及其文本集合/每一项的属性变化。
        if (_currentSettings is { } settings)
        {
            settings.PropertyChanged -= OnSettingsPropertyChanged;
            DetachTextItems(settings.WatermarkTextItems);
        }

        _currentSettings = null;
        ResetExifMenuSnapshot();
    }
}

/// <summary>
/// 一条已解析的 EXIF 菜单项：字段键、显示名、占位符与实际值。
/// </summary>
internal sealed record ExifMenuEntry(
    string Key,
    string DisplayName,
    string Placeholder,
    string? ResolvedValue);

public partial class ExifInfoNode : ObservableObject
{
    public string Name { get; set; }
    public string DisplayName { get; set; }

    public string? Value { get; set; }

    public ObservableCollection<ExifInfoNode>? Children { get; set; } = new();

    public ExifInfoNode(string name, string? value, string? displayName = null, ObservableCollection<ExifInfoNode>? children = null)
    {
        Name = name;
        DisplayName = displayName ?? name;
        Value = value;
        Children = children;
    }
}

/// <summary>
/// 可选的 EXIF 字段项，供右键菜单选择插入到模板。
/// Key = ExifInfo 属性名（如 "Model"），Placeholder = {"{Key}"}，DisplayName 来自配置文件。
/// </summary>
public class ExifFieldItem
{
    /// <summary>ExifInfo 属性名，如 "Model"、"FNumber"</summary>
    public string Key { get; }

    /// <summary>模板占位符，如 "{Model}"</summary>
    public string Placeholder { get; }

    /// <summary>显示名称，来自配置文件映射，如 "相机型号"</summary>
    public string DisplayName { get; }

    public ExifFieldItem(string key, string displayName)
    {
        Key = key;
        DisplayName = displayName;
        Placeholder = $"{{{key}}}";
    }

    public override string ToString() => $"{DisplayName}  →  {Placeholder}";
}