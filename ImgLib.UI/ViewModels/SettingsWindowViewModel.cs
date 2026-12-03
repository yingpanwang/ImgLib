namespace ImgLib.UI.ViewModels;

public partial class SettingsWindowViewModel : ViewModelBase
{
    /// <summary>缩略图缓存目录路径</summary>
    public string ThumbnailCachePath => ThumbnailCacheService.CacheDirectory;

    /// <summary>系统设置视图模型（含预览设置）</summary>
    [ObservableProperty]
    public partial SystemSettingsViewModel SystemSettings { get; set; } = new();

    [ObservableProperty]
    public partial string ClearThumbnailCacheButtonText { get; private set; }

    private static string FormatSize(long bytes)
    {
        return bytes switch
        {
            < 1024 => $"{bytes} B",
            < 1024 * 1024 => $"{bytes / 1024.0:F1} KB",
            < 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024):F1} MB",
            _ => $"{bytes / (1024.0 * 1024 * 1024):F2} GB",
        };
    }
    private SystemSettings _settings;

    public SettingsWindowViewModel()
    {
        _settings = SystemSettingsService.Load();

        ClearThumbnailCacheButtonText = $"清理 ({FormatSize(ThumbnailCacheService.GetCacheSize())})";

        SystemSettings.FromModel(_settings);
    }

    /// <summary>
    /// 将对话框中用户当前输入写回内部数据模型并返回该实例，供保存使用。
    /// 保存失败时对话框不会被重建，因此这里返回的对象仍承载用户刚输入的值，可直接重试。
    /// </summary>
    public SystemSettings Capture()
    {
        SystemSettings.ApplyTo(_settings);
        return _settings;
    }

    [RelayCommand]
    public async Task ClearThumbnailCache()
    {
        try
        {
            // 清理期间用纯文字反馈（不使用 emoji 功能性符号，符合回退红线）。
            ClearThumbnailCacheButtonText = "清理中…";

            await Task.Delay(Random.Shared.Next(500, 5000)).ContinueWith((delayTask) =>
            {
                DirectoryInfo dir = new(ThumbnailCachePath);

                if (!dir.Exists)
                    return;
                dir.Delete(true);
            });

            // 清理后执行容量维护，保持与常规发布路径一致的容量语义（目录已不存在时为无操作）
            ThumbnailCacheService.MaintainCapacity();

            ToastService.ShowSuccess("清理缩略图完成");

            ClearThumbnailCacheButtonText = $"清理 ({FormatSize(ThumbnailCacheService.GetCacheSize())})";
        }
        catch (System.Exception)
        {
            ToastService.ShowWarning("清理缩略图失败,请检查对应目录权限!");
        }
    }
}
