namespace ImgLib.UI.Services.Export;

/// <summary>导出调度边界；实现不得把跨批可变结果保存在单例服务中。</summary>
internal interface IImageExportService
{
    internal Task<ExportItemResult> ExportOneAsync(
        ExportItemRequest request,
        CancellationToken cancellationToken);

    internal Task<ExportBatchSummary> ExportBatchAsync(
        ExportBatchRequest request,
        IProgress<ExportProgressSnapshot>? progress,
        CancellationToken cancellationToken);
}
