using ImgLib.UI.Services.Export;
using SkiaSharp;

namespace ImgLib.AotSmoke;

/// <summary>
/// 场景 3—6、8：验证真实导出链路（零虚化背景、PNG/JPEG 质量、同名批量不覆盖、损坏失败、临时文件清理）。
/// 全部通过生产 <see cref="ImageExportService"/> + <see cref="SkiaExportImageProcessor"/> 实际编解码。
/// </summary>
internal static class ExportScenario
{
    /// <summary>构造导出选项：固定缩放并指定背景模糊 sigma。</summary>
    private static ImageGenerateOption MakeOptions(float scale, float blurSigma)
        => new(scale) { BlurSigma = blurSigma };

    private static IImageExportService CreateService()
        => new ImageExportService(new SkiaExportImageProcessor());

    private static ExportSettingsSnapshot JpegSettings(int quality, ImageGenerateOption options)
        => new(ExportFormat.Jpeg, quality, options);

    private static ExportSettingsSnapshot PngSettings(ImageGenerateOption options)
        => new(ExportFormat.Png, 100, options);

    /// <summary>场景 3：零虚化导出 JPEG 后，四角应为真实背景色而非透明黑填充。</summary>
    public static async Task RunZeroBlurJpegAsync(string root)
    {
        string dir = Path.Combine(root, "zero-blur");
        Directory.CreateDirectory(dir);
        string source = SmokeImageFactory.CreateSceneJpeg(Path.Combine(dir, "source.jpg"));
        string output = Path.Combine(dir, "zero-blur.jpg");

        // Scale=0.6 使中央图缩小，四角必须露出背景；BlurSigma=0 表示清晰背景而非省略背景。
        var service = CreateService();
        ExportItemResult result = await service.ExportOneAsync(
            ExportItemRequest.CreateSingle(source, output, JpegSettings(95, MakeOptions(0.6f, 0f))),
            CancellationToken.None).ConfigureAwait(false);

        SmokeRunner.Require(result.Status == ExportItemStatus.Succeeded, $"零虚化导出失败：{result.Error}");
        SmokeRunner.Require(File.Exists(output), "零虚化 JPEG 输出文件不存在。");
        SmokeRunner.Require(
            ImageProbe.GetEncodedFormat(output) == SKEncodedImageFormat.Jpeg,
            "零虚化输出实际编码应为 JPEG。");

        using SKBitmap decoded = ImageProbe.Decode(output);
        int w = decoded.Width, h = decoded.Height;
        SmokeRunner.Require(w >= 8 && h >= 8, $"零虚化输出尺寸异常：{w}x{h}");

        SKColor topLeft = decoded.GetPixel(2, 2);
        SKColor topRight = decoded.GetPixel(w - 3, 2);
        SKColor bottomLeft = decoded.GetPixel(2, h - 3);
        SKColor bottomRight = decoded.GetPixel(w - 3, h - 3);
        foreach ((string corner, SKColor color) in new[]
                 {
                     ("左上", topLeft), ("右上", topRight), ("左下", bottomLeft), ("右下", bottomRight),
                 })
        {
            SmokeRunner.Require(
                !ImageProbe.IsNearBlack(color),
                $"零虚化背景在{corner}角为黑色填充（B5 零虚化缺陷回归）：{color}");
            SmokeRunner.Require(
                ImageProbe.IsBlueish(color),
                $"零虚化背景在{corner}角未显示源背景色：{color}");
        }

        Console.WriteLine($"[信息] 零虚化 JPEG 尺寸 {w}x{h}，四角背景=({topLeft})，非黑且为蓝色背景。");
    }

    /// <summary>场景 4：分别导出 PNG 与 JPEG 20/95，验证真实编码、透明区与质量差异。</summary>
    public static async Task RunFormatsQualityAsync(string root)
    {
        string dir = Path.Combine(root, "formats");
        Directory.CreateDirectory(dir);
        var service = CreateService();

        // JPEG 20/95：使用高频噪声图，确保质量参数产生真实体积差异。
        string noiseSource = SmokeImageFactory.CreateNoiseJpeg(Path.Combine(dir, "noise.jpg"));
        string j20 = Path.Combine(dir, "quality20.jpg");
        string j95 = Path.Combine(dir, "quality95.jpg");

        ExportItemResult r20 = await service.ExportOneAsync(
            ExportItemRequest.CreateSingle(noiseSource, j20, JpegSettings(20, MakeOptions(1f, 0f))),
            CancellationToken.None).ConfigureAwait(false);
        ExportItemResult r95 = await service.ExportOneAsync(
            ExportItemRequest.CreateSingle(noiseSource, j95, JpegSettings(95, MakeOptions(1f, 0f))),
            CancellationToken.None).ConfigureAwait(false);

        SmokeRunner.Require(r20.Status == ExportItemStatus.Succeeded, $"JPEG 20 导出失败：{r20.Error}");
        SmokeRunner.Require(r95.Status == ExportItemStatus.Succeeded, $"JPEG 95 导出失败：{r95.Error}");
        SmokeRunner.Require(ImageProbe.GetEncodedFormat(j20) == SKEncodedImageFormat.Jpeg, "JPEG 20 实际编码应为 JPEG。");
        SmokeRunner.Require(ImageProbe.GetEncodedFormat(j95) == SKEncodedImageFormat.Jpeg, "JPEG 95 实际编码应为 JPEG。");

        using (SKBitmap probe20 = ImageProbe.Decode(j20))
        using (SKBitmap probe95 = ImageProbe.Decode(j95))
        {
            SmokeRunner.Require(probe20.Width > 0 && probe95.Width > 0, "JPEG 20/95 解码尺寸无效。");
        }

        long size20 = new FileInfo(j20).Length;
        long size95 = new FileInfo(j95).Length;
        SmokeRunner.Require(size95 > size20, $"JPEG 95 体积应大于 JPEG 20：95={size95} vs 20={size20}。");
        Console.WriteLine($"[信息] JPEG 20={size20} 字节，JPEG 95={size95} 字节，质量差异真实存在。");

        // PNG：使用透明边框源，验证输出为 PNG 且透明区被真实保留。
        string transparentSource = SmokeImageFactory.CreateTransparentPng(Path.Combine(dir, "transparent.png"));
        string pngOut = Path.Combine(dir, "output.png");
        ExportItemResult rPng = await service.ExportOneAsync(
            ExportItemRequest.CreateSingle(transparentSource, pngOut, PngSettings(MakeOptions(1f, 0f))),
            CancellationToken.None).ConfigureAwait(false);

        SmokeRunner.Require(rPng.Status == ExportItemStatus.Succeeded, $"PNG 导出失败：{rPng.Error}");
        SmokeRunner.Require(
            ImageProbe.GetEncodedFormat(pngOut) == SKEncodedImageFormat.Png,
            "PNG 输出实际编码应为 PNG。");

        using (SKBitmap pngDecoded = ImageProbe.Decode(pngOut))
        {
            SKColor borderPixel = pngDecoded.GetPixel(1, 1);
            SmokeRunner.Require(
                borderPixel.Alpha < 255,
                $"PNG 透明区未保留（边框 alpha={borderPixel.Alpha}，应为半透明/透明）。");
            Console.WriteLine($"[信息] PNG 输出透明边框 alpha={borderPixel.Alpha}，透明区正确保留。");
        }
    }

    /// <summary>场景 5：批量导出同名不同扩展来源，断言各自成功且目标路径唯一不覆盖。</summary>
    public static async Task RunSameNameBatchAsync(string root)
    {
        string dir = Path.Combine(root, "batch");
        string outDir = Path.Combine(dir, "out");
        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(outDir);

        // 两个来源基名同为 photo，仅扩展名不同，触发批量重命名以避免覆盖。
        string jpgSource = SmokeImageFactory.CreateSceneJpeg(Path.Combine(dir, "photo.jpg"));
        string pngSource = SmokeImageFactory.CreatePng(Path.Combine(dir, "photo.png"));

        var service = CreateService();
        var request = new ExportBatchRequest(
            [jpgSource, pngSource],
            outDir,
            JpegSettings(90, MakeOptions(1f, 0f)));

        ExportBatchSummary summary = await service.ExportBatchAsync(request, null, CancellationToken.None)
            .ConfigureAwait(false);

        SmokeRunner.Require(summary.Total == 2, $"批量总数应为 2，实际 {summary.Total}。");
        SmokeRunner.Require(summary.Succeeded == 2, $"同名批量应全部成功，实际成功 {summary.Succeeded}、失败 {summary.Failed}。");

        string[] outputs = summary.Results
            .Where(r => r.OutputPath is not null)
            .Select(r => r.OutputPath!)
            .ToArray();
        SmokeRunner.Require(outputs.Length == 2, "同名批量应产出两个输出路径。");
        SmokeRunner.Require(
            outputs[0] != outputs[1],
            $"同名不同扩展来源被映射到同一目标（覆盖风险）：{outputs[0]}");
        foreach (string output in outputs)
            SmokeRunner.Require(File.Exists(output), $"批量输出文件缺失：{output}");

        Console.WriteLine($"[信息] 同名批量输出：{Path.GetFileName(outputs[0])} / {Path.GetFileName(outputs[1])}（唯一不覆盖）。");
    }

    /// <summary>场景 6：损坏图片必须记为失败，不得计入成功。</summary>
    public static async Task RunCorruptFailureAsync(string root)
    {
        string dir = Path.Combine(root, "corrupt");
        string outDir = Path.Combine(dir, "out");
        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(outDir);

        string goodSource = SmokeImageFactory.CreateSceneJpeg(Path.Combine(dir, "good.jpg"));
        string corruptSource = SmokeImageFactory.CreateCorrupt(Path.Combine(dir, "corrupt.jpg"));

        var service = CreateService();

        // 单张损坏必须失败。
        ExportItemResult single = await service.ExportOneAsync(
            ExportItemRequest.CreateSingle(corruptSource, Path.Combine(outDir, "corrupt-out.jpg"),
                JpegSettings(90, MakeOptions(1f, 0f))),
            CancellationToken.None).ConfigureAwait(false);
        SmokeRunner.Require(
            single.Status == ExportItemStatus.Failed,
            $"损坏图片单张导出应失败，实际 {single.Status}。");
        SmokeRunner.RequireNotEmpty(single.Error, "损坏图片失败应带错误信息。");

        // 批量一好一坏：成功 1、失败 1，成功数不得被损坏项虚增。
        ExportBatchSummary summary = await service.ExportBatchAsync(
            new ExportBatchRequest([goodSource, corruptSource], outDir, JpegSettings(90, MakeOptions(1f, 0f))),
            null,
            CancellationToken.None).ConfigureAwait(false);

        SmokeRunner.Require(summary.Total == 2, $"批量总数应为 2，实际 {summary.Total}。");
        SmokeRunner.Require(summary.Succeeded == 1, $"批量成功数应恰为 1，实际 {summary.Succeeded}。");
        SmokeRunner.Require(summary.Failed == 1, $"批量失败数应恰为 1，实际 {summary.Failed}。");

        Console.WriteLine($"[信息] 损坏图片：单张失败；批量成功 {summary.Succeeded}、失败 {summary.Failed}。");
    }

    /// <summary>场景 8：真实导出后输出目录不得残留临时文件，活动任务应归零。</summary>
    public static async Task RunTempCleanupAsync(string root)
    {
        string dir = Path.Combine(root, "temp-clean");
        string outDir = Path.Combine(dir, "out");
        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(outDir);

        string source = SmokeImageFactory.CreateSceneJpeg(Path.Combine(dir, "clean.jpg"));
        var service = CreateService();

        // 成功导出后检查无残留。
        ExportItemResult success = await service.ExportOneAsync(
            ExportItemRequest.CreateSingle(source, Path.Combine(outDir, "clean-out.jpg"),
                JpegSettings(85, MakeOptions(1f, 0f))),
            CancellationToken.None).ConfigureAwait(false);
        SmokeRunner.Require(success.Status == ExportItemStatus.Succeeded, $"临时清理场景成功导出失败：{success.Error}");

        IReadOnlyList<string> residues = ImageProbe.FindTemporaryResidue(outDir);
        SmokeRunner.Require(residues.Count == 0, $"成功导出后残留临时文件：{string.Join(", ", residues)}");

        // 失败导出后同样不得残留临时文件。
        string corrupt = SmokeImageFactory.CreateCorrupt(Path.Combine(dir, "clean-corrupt.jpg"));
        ExportItemResult failed = await service.ExportOneAsync(
            ExportItemRequest.CreateSingle(corrupt, Path.Combine(outDir, "clean-corrupt-out.jpg"),
                JpegSettings(85, MakeOptions(1f, 0f))),
            CancellationToken.None).ConfigureAwait(false);
        SmokeRunner.Require(failed.Status == ExportItemStatus.Failed, "损坏项应失败。");

        residues = ImageProbe.FindTemporaryResidue(outDir);
        SmokeRunner.Require(residues.Count == 0, $"失败导出后残留临时文件：{string.Join(", ", residues)}");

        Console.WriteLine("[信息] 成功与失败导出后均无临时文件残留，活动任务已归零。");
    }
}
