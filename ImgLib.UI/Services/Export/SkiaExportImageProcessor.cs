namespace ImgLib.UI.Services.Export;

/// <summary>
/// 使用 Skia 完成单项导出。每个调用独占解码位图、表面、快照、编码数据和临时流，绝不跨项共享原生资源。
/// </summary>
internal class SkiaExportImageProcessor : IExportImageProcessor
{
    public Task<ExportItemResult> ProcessAsync(
        ExportItemRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // 原生 Skia 调用是同步 API；整个完整生命周期留在一个受调度器并发上限约束的后台 worker 内。
        // 不把令牌传给 Task.Run，确保“已取消”也进入 ProcessCoreAsync 的统一逐项终态和清理路径。
        return Task.Run(
            () => ProcessCoreAsync(request, cancellationToken),
            CancellationToken.None);
    }

    private async Task<ExportItemResult> ProcessCoreAsync(
        ExportItemRequest request,
        CancellationToken cancellationToken)
    {
        string? temporaryPath = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ExportPathSemantics.AreSamePath(request.SourcePath, request.OutputPath))
                throw new InvalidOperationException("输出路径不得与源图片路径相同。");

            string outputDirectory = Path.GetDirectoryName(request.OutputPath)
                ?? throw new IOException("输出路径缺少有效父目录。");
            Directory.CreateDirectory(outputDirectory);
            cancellationToken.ThrowIfCancellationRequested();

            temporaryPath = Path.Combine(outputDirectory, $".imglib-{Guid.NewGuid():N}.tmp");
            await EncodeToTemporaryFileAsync(request, temporaryPath, cancellationToken).ConfigureAwait(false);

            // 临时文件必须关闭并完整解码；只有格式、尺寸和实际内容均有效才允许发布。
            cancellationToken.ThrowIfCancellationRequested();
            ValidateTemporaryFile(temporaryPath, request.Format);
            cancellationToken.ThrowIfCancellationRequested();

            PublishTemporaryFile(temporaryPath, request);

            // 发布是本项的提交点；提交后不再把并发到达的取消信号改写为“取消且无输出”。
            temporaryPath = null;
            return ExportItemResult.Success(request);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return ExportItemResult.Cancel(request);
        }
        catch (Exception ex)
        {
            // 普通异常即使与取消同时发生也保持失败语义，避免把真实编码/写盘故障误报为取消。
            Trace.WriteLine($"[Export] 导出失败：{request.SourcePath}，{ex}");
            return ExportItemResult.Failure(request, ex.Message);
        }
        finally
        {
            if (temporaryPath is not null)
                TryDeleteTemporaryFile(temporaryPath);
        }
    }

    private async Task EncodeToTemporaryFileAsync(
        ExportItemRequest request,
        string temporaryPath,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // 先构建并校验管线，再分配全分辨率表面；选项来自本项私有深拷贝。
        ImageGenerateOption options = request.Options;
        var pipeline = WatermarkPipelineRunner.FromOptions(options);

        ImageFile imageFile = CreateImageFile(request.SourcePath);
        ExifInfo exif = imageFile.Exif
            ?? throw new InvalidOperationException("图片缺少必要的 EXIF 上下文。");

        cancellationToken.ThrowIfCancellationRequested();
        await exif.EnsureMetadataLoadedAsync().ConfigureAwait(false);
        // 元数据读取本身不可取消，因此返回后立刻建立下一个安全取消边界。
        cancellationToken.ThrowIfCancellationRequested();

        using Stream inputStream = imageFile.GetSourceStream();
        using SKBitmap? original = SKBitmap.Decode(inputStream);
        if (original is null || original.Width <= 0 || original.Height <= 0)
            throw new InvalidOperationException("无法解码源图片。");

        cancellationToken.ThrowIfCancellationRequested();
        int width = original.Width;
        int height = original.Height;
        WatermarkRenderValidation.ValidateTilingBudget(options, width, height);

        using SKSurface surface = SKSurface.Create(
            new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul))
            ?? throw new InvalidOperationException("无法创建全分辨率导出表面。");

        var context = new WatermarkRenderContext(
            surface.Canvas,
            original,
            original,
            width,
            height,
            options.Scale,
            exif)
        {
            CancellationToken = cancellationToken,
        };

        ExecutePipeline(pipeline, context);
        cancellationToken.ThrowIfCancellationRequested();

        using SKImage image = surface.Snapshot()
            ?? throw new InvalidOperationException("无法取得渲染快照。");
        cancellationToken.ThrowIfCancellationRequested();

        using SKData? encoded = EncodeImage(image, request);
        cancellationToken.ThrowIfCancellationRequested();
        if (encoded is null || encoded.Size == 0)
            throw new InvalidOperationException("图像编码未产生有效内容。");

        // 同目录随机 CreateNew 临时文件既保证发布位于同一卷，也避免并发行共享临时名。
        var streamOptions = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            BufferSize = 64 * 1024,
            Options = FileOptions.Asynchronous | FileOptions.SequentialScan,
        };

        await using (var output = CreateTemporaryWriteStream(temporaryPath, streamOptions))
        {
            using Stream encodedStream = encoded.AsStream();
            await encodedStream.CopyToAsync(output, 64 * 1024, cancellationToken).ConfigureAwait(false);
            await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            output.Flush(flushToDisk: true);
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    /// <summary>测试可替换图片模型入口，用元数据目录替身验证 Nikon 模板而不依赖私人 NEF 样本。</summary>
    internal virtual ImageFile CreateImageFile(string sourcePath)
        => ImageFile.GetImageFile(sourcePath);

    /// <summary>保留管线执行边界供测试捕获最终文本；生产路径始终使用同一核心访问者。</summary>
    internal virtual void ExecutePipeline(
        WatermarkPipelineRunner pipeline,
        WatermarkRenderContext context)
        => pipeline.Execute(context);

    internal virtual SKData? EncodeImage(SKImage image, ExportItemRequest request)
    {
        return request.Format switch
        {
            ExportFormat.Jpeg => image.Encode(SKEncodedImageFormat.Jpeg, request.JpegQuality),
            // PNG 不读取请求中的 JPEG 质量；固定参数仅选择 Skia 的 PNG 编码入口。
            ExportFormat.Png => image.Encode(SKEncodedImageFormat.Png, 100),
            _ => image.Encode(SKEncodedImageFormat.Jpeg, request.JpegQuality),
        };
    }

    internal virtual FileStream CreateTemporaryWriteStream(
        string temporaryPath,
        FileStreamOptions options)
        => new(temporaryPath, options);

    internal virtual void ValidateTemporaryFile(string temporaryPath, ExportFormat expectedFormat)
    {
        var expectedEncodedFormat = expectedFormat == ExportFormat.Png
            ? SKEncodedImageFormat.Png
            : SKEncodedImageFormat.Jpeg;

        using var stream = new FileStream(
            temporaryPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read);
        using SKCodec codec = SKCodec.Create(stream)
            ?? throw new InvalidOperationException("临时输出无法识别为有效图片。");
        if (codec.EncodedFormat != expectedEncodedFormat)
            throw new InvalidOperationException("临时输出的实际编码与所选格式不一致。");

        using SKBitmap decoded = SKBitmap.Decode(codec)
            ?? throw new InvalidOperationException("临时输出无法完整解码。");
        if (decoded.Width <= 0 || decoded.Height <= 0)
            throw new InvalidOperationException("临时输出的图像尺寸无效。");
    }

    internal virtual void PublishTemporaryFile(string temporaryPath, ExportItemRequest request)
    {
        if (request.TargetKind == ExportTargetKind.BatchNoOverwrite)
        {
            // 规划后被外部进程抢占也必须失败，绝不能退化为覆盖。
            File.Move(temporaryPath, request.OutputPath, overwrite: false);
            return;
        }

        // 仅单张保存对话框明确返回的路径允许替换；替换失败时仍由外层清理本项临时文件。
        if (File.Exists(request.OutputPath))
            File.Replace(temporaryPath, request.OutputPath, destinationBackupFileName: null);
        else
            File.Move(temporaryPath, request.OutputPath, overwrite: false);
    }

    private static void TryDeleteTemporaryFile(string temporaryPath)
    {
        try
        {
            File.Delete(temporaryPath);
        }
        catch (Exception ex)
        {
            // 只诊断本项自己的临时文件清理失败，不删除或修改任何其他输出。
            Trace.WriteLine($"[Export] 临时文件清理失败：{temporaryPath}，{ex.Message}");
        }
    }
}
