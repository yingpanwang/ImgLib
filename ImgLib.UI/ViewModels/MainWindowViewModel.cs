using Avalonia.Platform.Storage;
using ImgLib.UI.Services.Export;

namespace ImgLib.UI.ViewModels;

public partial class MainWindowViewModel(
    IStorageProvider storageProvider,
    IServiceProvider serviceProvider,
    ImgListBoxViewModel imgListBoxViewModel,
    ToastViewModel toastViewModel,
    ExportProgressViewModel exportProgressViewModel,
    WatermarkDesignViewModel watermarkDesignViewModel,
    GalleryViewModel galleryViewModel,
    DebugViewModel debugViewModel) : ViewModelBase
{
    [ObservableProperty]
    public partial ImgListBoxViewModel ImgListBoxViewModel { get; set; } = imgListBoxViewModel;

    public ToastViewModel ToastViewModel => toastViewModel;

    public ExportProgressViewModel ExportProgressViewModel => exportProgressViewModel;

    public WatermarkDesignViewModel WatermarkDesignViewModel => watermarkDesignViewModel;

    /// <summary>
    /// 主窗口引用，用于弹出对话框
    /// </summary>
    public Window? ParentWindow { get; set; }

    [ObservableProperty]
    public partial string CurrentRootFolder { get; set; }

    /// <summary>导航条目列表</summary>
    public ObservableCollection<NavigationItem> NavigationItems { get; } = [];

    /// <summary>当前选中的导航条目</summary>
    [ObservableProperty]
    private NavigationItem? _selectedNavigationItem;

    /// <summary>当前激活的工作区 ViewModel（右侧区域根据此属性切换视图）</summary>
    [ObservableProperty]
    public partial ViewModelBase? ActiveWorkspace { get; set; }

    /// <summary>是否显示图片列表面板（某些工作区不需要）</summary>
    [ObservableProperty]
    private bool _isImageListVisible = true;

    /// <summary>工作区切换淡入淡出透明度</summary>
    [ObservableProperty]
    private double _workspaceOpacity = 1;

    /// <summary>
    /// 初始化导航栏条目
    /// </summary>
    public void InitializeNavigation()
    {
        NavigationItems.Add(new NavigationItem("watermark", "水印设计", "🎨"));
        NavigationItems.Add(new NavigationItem("gallery", "图片浏览", "🖼"));
        NavigationItems.Add(new NavigationItem("export", "批量导出", "📤"));
        NavigationItems.Add(new NavigationItem("debug", "调试", "🔧"));

        // 默认选中水印设计
        SelectedNavigationItem = NavigationItems[0];
    }

    partial void OnSelectedNavigationItemChanged(NavigationItem? value)
    {
        if (value is null)
            return;

        // 更新选中状态
        foreach (var item in NavigationItems)
            item.IsSelected = item == value;

        // 工作区切换淡入淡出
        WorkspaceOpacity = 0;
        _ = FadeWorkspaceAsync();

        ActiveWorkspace = value.Key switch
        {
            "watermark" => WatermarkDesignViewModel,
            "gallery" => galleryViewModel,
            "export" => WatermarkDesignViewModel,
            "debug" => debugViewModel,
            _ => WatermarkDesignViewModel
        };

        // 控制图片列表可见性
        IsImageListVisible = value.Key switch
        {
            "watermark" => true,
            "gallery" => false,
            "export" => true,
            "debug" => false,
            _ => true
        };
    }

    private async Task FadeWorkspaceAsync()
    {
        await Task.Delay(80);
        WorkspaceOpacity = 1;
    }

    [RelayCommand]
    public async Task OpenRootFolder()
    {
        if (ParentWindow == null)
        {
            ToastService.ShowError("无法打开文件夹对话框：主窗口未初始化");
            return;
        }

        var dialogVm = serviceProvider.GetRequiredService<OpenFolderDialogViewModel>();
        var dialog = new FolderPickerDialog { DataContext = dialogVm };
        var folderPath = await dialog.ShowDialog<string?>(ParentWindow);

        if (string.IsNullOrWhiteSpace(folderPath))
            return;

        CurrentRootFolder = folderPath;
    }

    partial void OnCurrentRootFolderChanged(string value)
    {
        ImgListBoxViewModel.Path = value;
    }

    /// <summary>
    /// 批量导出：选择输出目录 → 弹出缩略图选择对话框 → 用户勾选 → 并行导出
    /// </summary>
    [RelayCommand]
    public async Task ExportBatchAsync()
    {
        var allPaths = ImgListBoxViewModel.AllFilePaths;
        if (allPaths == null || allPaths.Count == 0)
        {
            ToastService.ShowWarning("没有可导出的图片，请先打开图片目录");
            return;
        }

        if (ParentWindow == null)
        {
            ToastService.ShowError("无法弹出导出对话框：主窗口未初始化");
            return;
        }

        var folderDialogVm = serviceProvider.GetRequiredService<OpenFolderDialogViewModel>();
        var folderDialog = new FolderPickerDialog { DataContext = folderDialogVm };
        var outputDir = await folderDialog.ShowDialog<string?>(ParentWindow);
        if (string.IsNullOrWhiteSpace(outputDir))
            return;

        var dialogVm = serviceProvider.GetRequiredService<ExportDialogViewModel>();
        dialogVm.Initialize(allPaths);
        var dialog = new ExportDialog { DataContext = dialogVm };

        IReadOnlyList<string>? selectedPaths;
        try
        {
            selectedPaths = await dialog.ShowDialog<IReadOnlyList<string>?>(ParentWindow);
        }
        finally
        {
            // 与对话框 Closed 共用同一个幂等 Dispose：无论正常关闭还是异常退出都释放旧项与缩略图。
            dialogVm.Dispose();
        }

        if (selectedPaths == null || selectedPaths.Count == 0)
            return;

        try
        {
            // 在后台工作开始前一次性冻结有序选择、完整输出目录、水印对象图和系统输出设置。
            var systemSettings = SystemSettingsService.Current;
            var settings = ExportSettingsSnapshot.FromSystemSettings(
                systemSettings.DefaultOutputFormatIndex,
                systemSettings.JpegQuality,
                WatermarkDesignViewModel.WatermarkSettingsViewModel.Settings.ToImageGenerateOption());
            var request = new ExportBatchRequest(selectedPaths.ToArray(), outputDir, settings);
            await ExportBatchRequestAsync(request);
        }
        catch (Exception ex)
        {
            ToastService.ShowError($"导出失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 批量命令与测试共用的编排入口。返回值是进度和 Toast 的唯一汇总来源，服务本身不保存跨批状态。
    /// </summary>
    internal async Task<ExportBatchSummary> ExportBatchRequestAsync(
        ExportBatchRequest request,
        bool showNotification = true)
    {
        ArgumentNullException.ThrowIfNull(request);
        using var cancellation = new CancellationTokenSource();
        ExportProgressViewModel.BeginExport(
            request.Sources.Count,
            cancellation,
            ExportDefaults.MaxDegreeOfParallelism);

        ExportBatchSummary summary;
        try
        {
            summary = await serviceProvider
                .GetRequiredService<IImageExportService>()
                .ExportBatchAsync(
                    request,
                    new DispatcherExportProgress(ExportProgressViewModel),
                    cancellation.Token);
        }
        catch (Exception ex)
        {
            // 防御未预期的编排边界异常；正常单项失败已由服务转成逐项结果。
            Trace.WriteLine($"[Export] 批量命令异常：{ex}");
            summary = new ExportBatchSummary(request.Sources.Select(source =>
                ExportItemResult.Failure(source.SourcePath, null, ex.Message)));
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            ExportProgressViewModel.Complete(summary);
            if (showNotification)
                ShowBatchSummaryNotification(summary);
        });
        return summary;
    }

    private static void ShowBatchSummaryNotification(ExportBatchSummary summary)
    {
        if (summary.Cancelled > 0)
        {
            ToastService.ShowWarning(
                $"导出已取消：{summary.Succeeded} 成功，{summary.Failed} 失败，{summary.Cancelled} 取消");
        }
        else if (summary.Failed > 0)
        {
            ToastService.ShowWarning($"导出完成：{summary.Succeeded} 成功，{summary.Failed} 失败");
        }
        else if (summary.Succeeded > 0)
        {
            // 只有所有选定项都经过完整解码校验并发布成功时才显示成功 Toast。
            ToastService.ShowSuccess($"导出完成：共 {summary.Succeeded} 张图片");
        }
        else
        {
            ToastService.ShowWarning("没有可导出的图片");
        }
    }

    private sealed class DispatcherExportProgress(ExportProgressViewModel target)
        : IProgress<ExportProgressSnapshot>
    {
        public void Report(ExportProgressSnapshot snapshot)
        {
            if (Dispatcher.UIThread.CheckAccess())
            {
                target.ReportProgress(snapshot);
                return;
            }

            // 同步等待 UI 应用当前快照，防止晚到的进度覆盖最终汇总；此处只运行于导出 worker。
            Dispatcher.UIThread.InvokeAsync(() => target.ReportProgress(snapshot))
                .GetAwaiter()
                .GetResult();
        }
    }

    /// <summary>
    /// 导出当前预览的单张图片
    /// </summary>
    [RelayCommand]
    public async Task ExportCurrentAsync()
    {
        var previewPath = WatermarkDesignViewModel.PreviewFilePath;
        if (string.IsNullOrWhiteSpace(previewPath))
        {
            ToastService.ShowWarning("请先在左侧列表中选择一张图片");
            return;
        }

        ExportSettingsSnapshot defaultSettings;
        string sourcePath;
        try
        {
            // 来源与默认设置以打开保存对话框时为准，后台执行期间不再读取可变的当前选择。
            sourcePath = Path.GetFullPath(previewPath);
            var systemSettings = SystemSettingsService.Current;
            defaultSettings = ExportSettingsSnapshot.FromSystemSettings(
                systemSettings.DefaultOutputFormatIndex,
                systemSettings.JpegQuality,
                WatermarkDesignViewModel.WatermarkSettingsViewModel.Settings.ToImageGenerateOption());
        }
        catch (Exception ex)
        {
            ToastService.ShowError($"导出失败: {ex.Message}");
            return;
        }

        var file = await storageProvider.SaveFilePickerAsync(
            CreateSingleSaveOptions(sourcePath, defaultSettings));
        if (file == null)
            return;

        try
        {
            var request = CreateSingleExportRequest(sourcePath, file.Path.LocalPath, defaultSettings);
            ExportItemResult result = await ExportSingleRequestAsync(request);
            switch (result.Status)
            {
                case ExportItemStatus.Succeeded:
                    ToastService.ShowSuccess("导出完成");
                    break;
                case ExportItemStatus.Cancelled:
                    ToastService.ShowWarning("导出已取消");
                    break;
                default:
                    ToastService.ShowError($"导出失败: {result.Error ?? "未知错误"}");
                    break;
            }
        }
        catch (Exception ex)
        {
            ToastService.ShowError($"导出失败: {ex.Message}");
        }
    }

    internal Task<ExportItemResult> ExportSingleRequestAsync(
        ExportItemRequest request,
        CancellationToken cancellationToken = default)
        => serviceProvider.GetRequiredService<IImageExportService>()
            .ExportOneAsync(request, cancellationToken);

    internal static FilePickerSaveOptions CreateSingleSaveOptions(
        string sourcePath,
        ExportSettingsSnapshot defaultSettings)
    {
        ArgumentNullException.ThrowIfNull(defaultSettings);
        var jpegType = new FilePickerFileType("JPEG 图片") { Patterns = ["*.jpg", "*.jpeg"] };
        var pngType = new FilePickerFileType("PNG 图片") { Patterns = ["*.png"] };
        FilePickerFileType[] fileTypeChoices = defaultSettings.Format == ExportFormat.Png
            ? [pngType, jpegType]
            : [jpegType, pngType];

        return new FilePickerSaveOptions
        {
            Title = "导出水印图片",
            DefaultExtension = defaultSettings.Extension,
            FileTypeChoices = fileTypeChoices,
            SuggestedFileName = Path.GetFileNameWithoutExtension(sourcePath) + "_水印",
        };
    }

    /// <summary>
    /// OQ-08 默认决策：用户显式 JPEG/PNG 扩展名优先；无有效扩展名时才采用系统默认并修正后缀。
    /// </summary>
    internal static ExportItemRequest CreateSingleExportRequest(
        string sourcePath,
        string selectedOutputPath,
        ExportSettingsSnapshot defaultSettings)
    {
        ArgumentNullException.ThrowIfNull(defaultSettings);
        string outputPath = Path.GetFullPath(selectedOutputPath);

        ExportSettingsSnapshot effectiveSettings;
        if (ExportFormatRules.TryGetExplicitFormat(outputPath, out ExportFormat explicitFormat))
        {
            effectiveSettings = defaultSettings.WithFormat(explicitFormat);
        }
        else
        {
            effectiveSettings = defaultSettings;
            outputPath = Path.ChangeExtension(outputPath, defaultSettings.Extension);
        }

        return ExportItemRequest.CreateSingle(sourcePath, outputPath, effectiveSettings);
    }

    [RelayCommand]
    public async Task OpenSettingsAsync()
    {
        if (ParentWindow == null)
        {
            ToastService.ShowError("无法打开设置窗口：主窗口未初始化");
            return;
        }

        var settingsVm = serviceProvider.GetRequiredService<SettingsWindowViewModel>();

        var window = new SettingsWindow { DataContext = settingsVm };
        await window.ShowDialog(ParentWindow);

        SaveSettings(settingsVm);
    }

    /// <summary>
    /// 保存设置并在失败时明确通知用户。实现要点：
    /// 捕获保存异常、记录诊断、Toast 失败提示，且绝不把持久化失败宣称为成功；
    /// 失败时保持对话框使用的 <see cref="SettingsWindowViewModel"/> 不变，用户刚输入的值得以保留以便重试。
    /// </summary>
    internal void SaveSettings(SettingsWindowViewModel settingsVm)
    {
        ArgumentNullException.ThrowIfNull(settingsVm);

        try
        {
            SystemSettingsService.Save(settingsVm.Capture());
            ToastService.ShowSuccess("设置已保存");
        }
        catch (System.Exception ex)
        {
            // 不重新加载设置窗口，保留用户输入；仅向用户和日志呈现可诊断失败。
            Debug.WriteLine($"[MainWindowViewModel] 保存系统设置失败：{ex.Message}");
            ToastService.ShowError($"保存设置失败：{ex.Message}");
        }
    }

    [RelayCommand]
    public void OpenWatermarkPresets()
    {
        if (ParentWindow == null)
        {
            ToastService.ShowError("无法打开水印预设窗口：主窗口未初始化");
            return;
        }

        var presetsVm = serviceProvider.GetRequiredService<WatermarkSettingListViewModel>();

        var window = new WatermarkPresetsWindow { DataContext = presetsVm };
        window.Show(ParentWindow);
    }

    [RelayCommand]
    public void TestToast()
    {
        toastViewModel.ShowMessage("测试通知", ToastType.Info);
    }

    /// <summary>
    /// 导航到指定功能区域
    /// </summary>
    [RelayCommand]
    private void Navigate(NavigationItem item)
    {
        SelectedNavigationItem = item;
    }
}
