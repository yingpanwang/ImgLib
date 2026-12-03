using Avalonia.Media.Imaging;
using ImgLib.Models;
using ImgLib.UI.ViewModels;
using ImgLib.UI.ViewModels.Preview;

namespace ImgLib.UI.Tests.TestDoubles;

/// <summary>
/// 可控初始加载替身：默认委托到真实解码，测试可替换 Handler 以精确控制完成顺序与异常。
/// </summary>
internal sealed class DelegatingPreviewImageLoader : IPreviewImageLoader
{
    public Func<string, CancellationToken, Task<PreviewLoadedImage>> Handler { get; set; }
        = (path, _) => new DefaultPreviewImageLoader().LoadAsync(path, CancellationToken.None);

    public Task<PreviewLoadedImage> LoadAsync(string filePath, CancellationToken cancellationToken)
        => Handler(filePath, cancellationToken);
}

/// <summary>
/// 可控渲染替身：默认委托到真实管线，测试可替换 Handler 以注入阶段异常或乱序完成。
/// </summary>
internal sealed class DelegatingPreviewRenderer : IPreviewRenderer
{
    public Func<ImageFile, ExifInfo?, ImageGenerateOption, CancellationToken, Task<PreviewRenderResult>> Handler { get; set; }
        = (file, exif, options, token) => new PipelinePreviewRenderer().RenderAsync(file, exif, options, token);

    public Task<PreviewRenderResult> RenderAsync(
        ImageFile imageFile,
        ExifInfo? exif,
        ImageGenerateOption options,
        CancellationToken cancellationToken)
        => Handler(imageFile, exif, options, cancellationToken);
}

/// <summary>记录初始加载结果是否被恰好释放一次。</summary>
internal sealed class TrackingLoadedImage : PreviewLoadedImage
{
    private int _disposeCount;

    public TrackingLoadedImage(ImageFile imageFile, Bitmap bitmap) : base(imageFile, bitmap)
    {
    }

    public int DisposeCount => Volatile.Read(ref _disposeCount);

    public override void Dispose()
    {
        Interlocked.Increment(ref _disposeCount);
        base.Dispose();
    }
}

/// <summary>记录渲染结果是否被恰好释放一次。</summary>
internal sealed class TrackingRenderResult : PreviewRenderResult
{
    private int _disposeCount;

    public TrackingRenderResult(Bitmap bitmap) : base(bitmap)
    {
    }

    public int DisposeCount => Volatile.Read(ref _disposeCount);

    public override void Dispose()
    {
        Interlocked.Increment(ref _disposeCount);
        base.Dispose();
    }
}

/// <summary>
/// 统计 GetTemplateReplacements 调用次数的测试用 EXIF，用于验证每上下文只构建一次菜单快照。
/// </summary>
internal sealed record CountingExifInfo : ExifInfo
{
    private readonly IReadOnlyDictionary<string, string?> _replacements;
    private int _replacementsCallCount;

    public CountingExifInfo(IReadOnlyDictionary<string, string?>? replacements = null)
        : base("unused-counting-exif.bin")
    {
        _replacements = replacements ?? new Dictionary<string, string?>
        {
            ["Model"] = "COUNTING MODEL",
            ["Make"] = "COUNTING MAKE",
        };
    }

    public int ReplacementsCallCount => Volatile.Read(ref _replacementsCallCount);

    public override IReadOnlyDictionary<string, string?> GetTemplateReplacements()
    {
        Interlocked.Increment(ref _replacementsCallCount);
        return _replacements;
    }
}

/// <summary>构造测试用预览视图模型，允许注入可控加载器与渲染器。</summary>
internal static class PreviewTestFactory
{
    public static WatermarkDesignViewModel CreateDesignViewModel(
        IPreviewImageLoader? loader = null,
        IPreviewRenderer? renderer = null,
        bool autoPreview = false)
    {
        var settings = new WatermarkSettingsViewModel();
        var histogram = new HistogramViewModel();
        var previewSettings = new PreviewSettingsViewModel
        {
            AutoPreview = autoPreview,
            AutoPreviewIntervalMs = 50,
        };
        var list = new WatermarkSettingListViewModel();

        var viewModel = new WatermarkDesignViewModel(settings, histogram, previewSettings, list);
        if (loader is not null)
            viewModel.PreviewImageLoader = loader;
        if (renderer is not null)
            viewModel.PreviewRenderer = renderer;
        return viewModel;
    }

    public static Bitmap LoadBitmap(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        return new Bitmap(stream);
    }
}
