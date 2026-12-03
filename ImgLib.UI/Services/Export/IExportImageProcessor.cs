namespace ImgLib.UI.Services.Export;

/// <summary>
/// 单项实际图像处理窄接口。测试替身可在任意阶段阻塞或失败，而无需模拟 Skia 原生对象。
/// </summary>
internal interface IExportImageProcessor
{
    internal Task<ExportItemResult> ProcessAsync(
        ExportItemRequest request,
        CancellationToken cancellationToken);
}
