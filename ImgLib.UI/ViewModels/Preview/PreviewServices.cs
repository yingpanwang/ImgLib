using Avalonia.Media.Imaging;
using ImgLib;
using ImgLib.Models;
using ImgLib.WatermarkPipeline;

namespace ImgLib.UI.ViewModels.Preview;

/// <summary>
/// 一次初始预览加载的结果。内部类型，用于把位图所有权连同来源图片一起提交；
/// <see cref="Dispose"/> 只在结果未被采用时由请求作用域调用，重复调用不得重复释放位图。
/// </summary>
internal class PreviewLoadedImage : IDisposable
{
    private int _disposed;

    internal PreviewLoadedImage(ImageFile imageFile, Bitmap bitmap)
    {
        ImageFile = imageFile ?? throw new ArgumentNullException(nameof(imageFile));
        Bitmap = bitmap ?? throw new ArgumentNullException(nameof(bitmap));
    }

    internal ImageFile ImageFile { get; }

    internal Bitmap Bitmap { get; }

    public virtual void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        Bitmap.Dispose();
    }
}

/// <summary>
/// 一次水印渲染的结果。所有权随结果流动：过期或失败时由渲染作用域释放，采用后才转交 ViewModel。
/// </summary>
internal class PreviewRenderResult : IDisposable
{
    private int _disposed;

    internal PreviewRenderResult(Bitmap bitmap)
    {
        Bitmap = bitmap ?? throw new ArgumentNullException(nameof(bitmap));
    }

    internal Bitmap Bitmap { get; }

    public virtual void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        Bitmap.Dispose();
    }
}

/// <summary>
/// 初始预览解码的窄接口；测试可注入可控门闩实现，生产默认实现执行真实文件解码。
/// </summary>
internal interface IPreviewImageLoader
{
    Task<PreviewLoadedImage> LoadAsync(string filePath, CancellationToken cancellationToken);
}

/// <summary>
/// 水印预览渲染的窄接口；测试可注入阶段异常与乱序完成，生产默认实现执行真实管线渲染。
/// </summary>
internal interface IPreviewRenderer
{
    Task<PreviewRenderResult> RenderAsync(
        ImageFile imageFile,
        ExifInfo? exif,
        ImageGenerateOption options,
        CancellationToken cancellationToken);
}

/// <summary>
/// 默认初始预览加载：源流在返回的 using 作用域内完成位图物化，构造前后均检查取消。
/// </summary>
internal sealed class DefaultPreviewImageLoader : IPreviewImageLoader
{
    public Task<PreviewLoadedImage> LoadAsync(string filePath, CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            ImageFile imageFile = ImageFile.GetImageFile(filePath);

            // 源流仅服务于本次物化，作用域结束即释放；位图已复制像素，不再依赖流。
            using Stream stream = imageFile.GetSourceStream();
            cancellationToken.ThrowIfCancellationRequested();

            Bitmap? bitmap = null;
            try
            {
                bitmap = new Bitmap(stream);
                cancellationToken.ThrowIfCancellationRequested();
                return new PreviewLoadedImage(imageFile, bitmap);
            }
            catch
            {
                // 构造后取消时位图尚未交给结果包装，必须在此释放一次。
                bitmap?.Dispose();
                throw;
            }
        }, cancellationToken);
    }
}

/// <summary>
/// 默认水印渲染：在后台解码、降采样、执行管线并编码为预览位图。
/// 所有原生资源（流、解码位图、工作位图、表面、快照、编码数据）均在本次作用域内释放。
/// </summary>
internal sealed class PipelinePreviewRenderer : IPreviewRenderer
{
    public Task<PreviewRenderResult> RenderAsync(
        ImageFile imageFile,
        ExifInfo? exif,
        ImageGenerateOption options,
        CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            using Stream inputStream = imageFile.GetSourceStream();
            using SKBitmap original = SKBitmap.Decode(inputStream)
                ?? throw new InvalidOperationException("无法解码图像");

            // 借用原图时由本作用域释放一次原图；只有真正新建的降采样位图才由所有权包装释放。
            using var workingOwnership = options.EnablePreviewDownsampling
                ? ImageService.DownsampleImageWithOwnership(
                    original,
                    options.UsePreviewPercentMode ? options.PreviewMaxPercent : options.PreviewMaxDimension,
                    options.UsePreviewPercentMode)
                : ImgLib.Internal.BitmapOwnership<SKBitmap>.Borrowed(original);

            SKBitmap workingBitmap = workingOwnership.Bitmap;
            int width = workingBitmap.Width;
            int height = workingBitmap.Height;

            cancellationToken.ThrowIfCancellationRequested();
            WatermarkRenderValidation.ValidateTilingBudget(options, width, height);

            using SKSurface surface = SKSurface.Create(new SKImageInfo(width, height))
                ?? throw new InvalidOperationException("无法创建预览表面");

            var context = new WatermarkRenderContext(
                surface.Canvas, original, workingBitmap, width, height,
                options.Scale, exif)
            {
                CancellationToken = cancellationToken,
            };

            WatermarkPipelineRunner.FromOptions(options).Execute(context);

            cancellationToken.ThrowIfCancellationRequested();

            using SKImage image = surface.Snapshot();
            using SKData data = image.Encode(SKEncodedImageFormat.Jpeg, 100)
                ?? throw new InvalidOperationException("预览编码失败");

            using var encoded = new MemoryStream(data.ToArray());
            return new PreviewRenderResult(new Bitmap(encoded));
        }, cancellationToken);
    }
}
