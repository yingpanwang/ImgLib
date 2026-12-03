using SkiaSharp;

namespace ImgLib.WatermarkPipeline;

/// <summary>
/// 为旋转和显式裁剪提供异常安全的 Skia 画布状态边界。
/// </summary>
internal static class SkiaCanvasState
{
    internal static void DrawWithSave(SKCanvas canvas, Action<SKCanvas> draw)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(draw);

        // Save 成功后才进入 try；旋转、裁剪或绘制失败都必须恢复同一个状态层级。
        canvas.Save();
        try
        {
            draw(canvas);
        }
        finally
        {
            canvas.Restore();
        }
    }
}
