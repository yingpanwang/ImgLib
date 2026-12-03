namespace ImgLib.UI.Services.Export;

/// <summary>
/// 导出编排的集中默认值。该并发数覆盖单项从解码到结果校验的完整生命周期，而非仅限制排队任务数。
/// </summary>
internal static class ExportDefaults
{
    internal const int MaxDegreeOfParallelism = 2;
}

internal enum ExportFormat
{
    Jpeg = 0,
    Png = 1,
}

internal enum ExportItemStatus
{
    Succeeded,
    Failed,
    Cancelled,
}

/// <summary>
/// 区分用户明确选择的单张替换目标与批量自动分配目标；后者在任何情况下都禁止覆盖。
/// </summary>
internal enum ExportTargetKind
{
    ExplicitReplace,
    BatchNoOverwrite,
}

/// <summary>导出启动时冻结的一个有序来源。</summary>
internal sealed record ExportSource
{
    internal ExportSource(string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        SourcePath = Path.GetFullPath(sourcePath);
    }

    internal string SourcePath { get; }
}

/// <summary>
/// 一项导出的不可变编排请求。水印对象由设置快照防御性复制，调用方不能通过原 UI 设置改变本请求。
/// </summary>
internal sealed record ExportItemRequest
{
    private ExportItemRequest(
        string sourcePath,
        string outputPath,
        ExportSettingsSnapshot settings,
        ExportTargetKind targetKind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentNullException.ThrowIfNull(settings);

        SourcePath = new ExportSource(sourcePath).SourcePath;
        OutputPath = Path.GetFullPath(outputPath);
        Settings = settings;
        TargetKind = targetKind;
    }

    internal string SourcePath { get; }
    internal string OutputPath { get; }
    internal ExportSettingsSnapshot Settings { get; }
    internal ExportTargetKind TargetKind { get; }

    internal ExportFormat Format => Settings.Format;
    internal int JpegQuality => Settings.JpegQuality;

    // 每次取得独立深拷贝，避免并发项或后续 UI 编辑共享可变水印列表。
    internal ImageGenerateOption Options => Settings.CreateOptionsCopy();

    internal static ExportItemRequest CreateSingle(
        string sourcePath,
        string outputPath,
        ExportSettingsSnapshot settings)
        => new(sourcePath, outputPath, settings, ExportTargetKind.ExplicitReplace);

    internal static ExportItemRequest CreateBatchItem(
        string sourcePath,
        string outputPath,
        ExportSettingsSnapshot settings)
        => new(sourcePath, outputPath, settings, ExportTargetKind.BatchNoOverwrite);
}

/// <summary>批量请求在构造时物化来源顺序，并冻结输出目录与导出设置。</summary>
internal sealed record ExportBatchRequest
{
    internal ExportBatchRequest(
        IEnumerable<string> sourcePaths,
        string outputDirectory,
        ExportSettingsSnapshot settings)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        ArgumentNullException.ThrowIfNull(settings);

        Sources = Array.AsReadOnly(sourcePaths.Select(path => new ExportSource(path)).ToArray());
        OutputDirectory = Path.GetFullPath(outputDirectory);
        Settings = settings;
    }

    internal IReadOnlyList<ExportSource> Sources { get; }
    internal string OutputDirectory { get; }
    internal ExportSettingsSnapshot Settings { get; }
}

/// <summary>单项只允许由处理器/调度器提交一个互斥终态。</summary>
internal sealed record ExportItemResult(
    string SourcePath,
    string? OutputPath,
    ExportItemStatus Status,
    string? Error)
{
    internal static ExportItemResult Success(ExportItemRequest request)
        => new(request.SourcePath, request.OutputPath, ExportItemStatus.Succeeded, null);

    internal static ExportItemResult Failure(ExportItemRequest request, string error)
        => new(request.SourcePath, request.OutputPath, ExportItemStatus.Failed, error);

    internal static ExportItemResult Failure(string sourcePath, string? outputPath, string error)
        => new(sourcePath, outputPath, ExportItemStatus.Failed, error);

    internal static ExportItemResult Cancel(ExportItemRequest request)
        => new(request.SourcePath, request.OutputPath, ExportItemStatus.Cancelled, null);

    internal static ExportItemResult Cancel(string sourcePath, string? outputPath = null)
        => new(sourcePath, outputPath, ExportItemStatus.Cancelled, null);
}

/// <summary>
/// 进度中的 Pending 按“尚未进入任何终态”计算，包含正在处理的项；所有计数均来自同一批次快照。
/// </summary>
internal readonly record struct ExportProgressSnapshot
{
    internal ExportProgressSnapshot(
        int total,
        int succeeded,
        int failed,
        int cancelled,
        int active)
    {
        if (total < 0 || succeeded < 0 || failed < 0 || cancelled < 0 || active < 0)
            throw new ArgumentOutOfRangeException(nameof(total), "导出计数不得为负数。");
        if (succeeded + failed + cancelled > total)
            throw new ArgumentException("成功、失败和取消计数之和不得超过总数。");
        if (active > total)
            throw new ArgumentException("活动项数不得超过总数。", nameof(active));

        Total = total;
        Succeeded = succeeded;
        Failed = failed;
        Cancelled = cancelled;
        Active = active;
    }

    internal int Total { get; }
    internal int Succeeded { get; }
    internal int Failed { get; }
    internal int Cancelled { get; }
    internal int Active { get; }
    internal int Pending => Total - Succeeded - Failed - Cancelled;
}

/// <summary>
/// 批次汇总只由逐项终态物化，是 UI、Toast 与后续通知共同读取的单一事实来源。
/// </summary>
internal sealed record ExportBatchSummary
{
    internal ExportBatchSummary(IEnumerable<ExportItemResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        Results = Array.AsReadOnly(results.ToArray());
    }

    internal IReadOnlyList<ExportItemResult> Results { get; }
    internal int Total => Results.Count;
    internal int Succeeded => Results.Count(result => result.Status == ExportItemStatus.Succeeded);
    internal int Failed => Results.Count(result => result.Status == ExportItemStatus.Failed);
    internal int Cancelled => Results.Count(result => result.Status == ExportItemStatus.Cancelled);

    internal ExportProgressSnapshot ToProgress(int active = 0)
        => new(Total, Succeeded, Failed, Cancelled, active);
}
