using ImgLib.UI.Services.Export;

namespace ImgLib.UI.ViewModels;

public sealed partial class ExportProgressViewModel : ViewModelBase
{
    private CancellationTokenSource? _cts;

    [ObservableProperty]
    public partial bool IsVisible { get; set; }

    [ObservableProperty]
    public partial bool IsExporting { get; set; }

    [ObservableProperty]
    public partial int TotalCount { get; set; }

    // 既有绑定语义保持不变：CompletedCount 只表示真实成功数，不包含失败或取消。
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CompletedLabel))]
    public partial int CompletedCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFailures))]
    [NotifyPropertyChangedFor(nameof(FailedLabel))]
    public partial int FailedCount { get; set; }

    public bool HasFailures => FailedCount > 0;

    // 结果文案（非仅颜色的文字承载）：与图标 + signal 语义色共同表达成功/失败计数。
    // 保持既有 Count 绑定语义不变，仅为视图提供可直接显示的标签文本。
    public string CompletedLabel => $"成功 {CompletedCount}";

    public string FailedLabel => $"失败 {FailedCount}";

    /// <summary>当前正在并行处理的文件数</summary>
    [ObservableProperty]
    public partial int ActiveCount { get; set; }

    /// <summary>并行度（最大并发数）</summary>
    [ObservableProperty]
    public partial int MaxConcurrency { get; set; }

    [ObservableProperty]
    public partial string CurrentFileName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial double Progress { get; set; }

    // 新增状态仅供内部编排和测试读取；既有公共 API 与 XAML 入口不扩张，取消数由 StatusText 展示。
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCancellations))]
    internal partial int CancelledCount { get; set; }

    [ObservableProperty]
    internal partial int PendingCount { get; set; }

    [ObservableProperty]
    internal partial string ErrorMessage { get; set; } = string.Empty;

    internal bool HasCancellations => CancelledCount > 0;

    /// <summary>重置进度状态，准备新一轮导出。</summary>
    public void BeginExport(int totalCount, CancellationTokenSource cts, int maxConcurrency)
    {
        _cts = cts;
        TotalCount = totalCount;
        CompletedCount = 0;
        FailedCount = 0;
        CancelledCount = 0;
        PendingCount = totalCount;
        ActiveCount = 0;
        MaxConcurrency = maxConcurrency;
        CurrentFileName = string.Empty;
        ErrorMessage = string.Empty;
        Progress = 0;
        IsExporting = true;
        IsVisible = true;
        StatusText = $"准备导出 {totalCount} 张图片（并行 {maxConcurrency}）...";
    }

    /// <summary>保留旧进度入口；completed 继续只接收成功数。</summary>
    public void ReportProgress(int completed, int failed, int active)
    {
        CompletedCount = completed;
        FailedCount = failed;
        ActiveCount = active;
        int done = completed + failed + CancelledCount;
        PendingCount = Math.Max(0, TotalCount - done);
        Progress = TotalCount > 0 ? (double)done / TotalCount : 0;

        StatusText = active > 0
            ? $"导出中... {done}/{TotalCount}（并行 {active}）"
            : $"导出中... {done}/{TotalCount}";
    }

    internal void ReportProgress(ExportProgressSnapshot snapshot)
    {
        CompletedCount = snapshot.Succeeded;
        FailedCount = snapshot.Failed;
        CancelledCount = snapshot.Cancelled;
        PendingCount = snapshot.Pending;
        ActiveCount = snapshot.Active;
        int done = snapshot.Succeeded + snapshot.Failed + snapshot.Cancelled;
        Progress = TotalCount > 0 ? (double)done / TotalCount : 0;

        StatusText = snapshot.Active > 0
            ? $"导出中... {done}/{TotalCount}（并行 {snapshot.Active}，待完成 {snapshot.Pending}）"
            : $"导出中... {done}/{TotalCount}（待完成 {snapshot.Pending}）";
    }

    /// <summary>导出全部完成（保留既有公共调用入口）。</summary>
    public void Complete()
    {
        _cts = null;
        IsExporting = false;
        ActiveCount = 0;
        PendingCount = 0;
        if (FailedCount > 0)
            StatusText = $"导出完成：{CompletedCount} 成功，{FailedCount} 失败";
        else
            StatusText = $"导出完成：共 {CompletedCount} 张图片";
    }

    /// <summary>从同一逐项汇总同时更新进度、取消和错误状态，供 UI 与通知共同使用。</summary>
    internal void Complete(ExportBatchSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        ReportProgress(summary.ToProgress());

        _cts = null;
        IsExporting = false;
        ActiveCount = 0;
        PendingCount = 0;
        Progress = TotalCount > 0 ? 1 : 0;
        ErrorMessage = summary.Results
            .FirstOrDefault(result => result.Status == ExportItemStatus.Failed)?.Error
            ?? string.Empty;

        if (summary.Cancelled > 0)
        {
            StatusText = $"已取消：{summary.Succeeded} 成功，{summary.Failed} 失败，{summary.Cancelled} 取消";
        }
        else if (summary.Failed > 0)
        {
            StatusText = $"导出完成：{summary.Succeeded} 成功，{summary.Failed} 失败";
        }
        else
        {
            StatusText = $"导出完成：共 {summary.Succeeded} 张图片";
        }
    }

    /// <summary>导出被取消（保留既有公共调用入口）。</summary>
    public void Cancel()
    {
        _cts = null;
        IsExporting = false;
        ActiveCount = 0;
        CancelledCount = Math.Max(CancelledCount, TotalCount - CompletedCount - FailedCount);
        PendingCount = 0;
        StatusText = $"已取消：{CompletedCount} 成功，{FailedCount} 失败，{CancelledCount} 取消";
    }

    [RelayCommand]
    public void CancelExport()
    {
        _cts?.Cancel();
    }

    [RelayCommand]
    public void Dismiss()
    {
        if (IsExporting)
            return; // 导出中不允许关闭
        IsVisible = false;
    }
}
