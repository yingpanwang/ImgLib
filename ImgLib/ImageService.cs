namespace ImgLib;

public sealed partial class ImageService
{
    /// <summary>
    /// 生成带有模糊背景和圆角阴影的图像，并将结果保存到输出流中。
    /// </summary>
    public static void GenerateWithOptions(
        Stream inputStream,
        Stream outputStream,
        float scale = 0.85f,
        float cornerRadius = 45f,
        float blurSigma = 25f,
        float shadowOffsetX = 50f,
        float shadowOffsetY = 50f,
        float shadowSigma = 25f,
        SKColor? shadowColor = null,
        ExifInfo? exifInfo = null,
        ImageGenerateOption? options = null,
        bool isPreview = false)
    {
        ArgumentNullException.ThrowIfNull(inputStream);
        ArgumentNullException.ThrowIfNull(outputStream);

        // 在解码及表面分配前完成参数校验；调用方仍拥有输入流和输出流。
        var geometryOptions = options ?? new ImageGenerateOption(
            scale, cornerRadius, blurSigma, shadowOffsetX, shadowOffsetY, shadowSigma);
        WatermarkPipeline.WatermarkRenderValidation.ValidateOptions(geometryOptions);
        if (options is not null)
        {
            // 旧长重载的几何参数与 options 可同时存在，两者都必须安全。
            WatermarkPipeline.WatermarkRenderValidation.ValidateOptions(new ImageGenerateOption(
                scale, cornerRadius, blurSigma, shadowOffsetX, shadowOffsetY, shadowSigma));
        }

        // Skia 的流解码入口可能接管并释放托管流；改用私有编码字节保留旧 API 的源流所有权。
        using var encodedInput = new MemoryStream();
        inputStream.CopyTo(encodedInput);
        SKBitmap? decodedBitmap;
        try
        {
            decodedBitmap = SKBitmap.Decode(encodedInput.ToArray());
        }
        catch (ArgumentNullException ex) when (ex.ParamName == "codec")
        {
            // 字节重载对不可识别内容的异常与原流入口的 null 返回不同，统一旧公共行为。
            throw new InvalidOperationException("无法解码图像", ex);
        }

        using var original = decodedBitmap;
        if (original == null)
            throw new InvalidOperationException("无法解码图像");

        // 借用原图时此作用域不释放；只有实际创建的新降采样位图才由作用域释放。
        using var workingOwnership = isPreview && options?.EnablePreviewDownsampling == true
            ? DownsampleImageWithOwnership(
                original,
                options.UsePreviewPercentMode ? options.PreviewMaxPercent : options.PreviewMaxDimension,
                options.UsePreviewPercentMode)
            : Internal.BitmapOwnership<SKBitmap>.Borrowed(original);
        SKBitmap workingBitmap = workingOwnership.Bitmap;

        int width = workingBitmap.Width;
        int height = workingBitmap.Height;

        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        var canvas = surface.Canvas;

        // 新生成中间图片参数
        float newWidth = width * scale;
        float newHeight = height * scale;
        float x = (width - newWidth) / 2;
        float y = (height - newHeight) / 2;

        var destRect = new SKRect(x, y, x + newWidth, y + newHeight);

        DrawMainContent();

        DrawWatermarkText();

        // ---------- 5. 导出结果 ----------
        using var image = surface.Snapshot();

        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 100)
            ?? throw new InvalidOperationException("JPEG 编码失败。");
        data.SaveTo(outputStream);

        void DrawMainContent()
        {
            // 零虚化直接绘制原图；只有正值才创建并释放原生模糊滤镜。
            using var blurPaint = new SKPaint { IsAntialias = true };
            if (blurSigma == 0)
            {
                canvas.DrawBitmap(workingBitmap, new SKRect(0, 0, width, height), blurPaint);
            }
            else
            {
                using var blurFilter = SKImageFilter.CreateBlur(blurSigma, blurSigma);
                blurPaint.ImageFilter = blurFilter;
                canvas.DrawBitmap(workingBitmap, new SKRect(0, 0, width, height), blurPaint);
            }

            using var shadowMaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, shadowSigma);
            using var shadowPaint = new SKPaint
            {
                Color = shadowColor ?? SKColors.Black.WithAlpha(128),
                IsAntialias = true,
                MaskFilter = shadowMaskFilter,
            };

            // 阴影平移和圆角裁剪都必须与 Save 成对恢复，异常不能污染后续水印。
            canvas.Save();
            try
            {
                canvas.Translate(shadowOffsetX, shadowOffsetY);
                canvas.DrawRoundRect(destRect, cornerRadius, cornerRadius, shadowPaint);
            }
            finally
            {
                canvas.Restore();
            }

            canvas.Save();
            try
            {
                canvas.ClipRoundRect(new SKRoundRect(destRect, cornerRadius, cornerRadius),
                                     SKClipOperation.Intersect, true);
                canvas.DrawBitmap(workingBitmap, destRect);
            }
            finally
            {
                canvas.Restore();
            }
        }

        void DrawWatermarkText()
        {
            var opts = options ?? new ImageGenerateOption(scale, cornerRadius, blurSigma, shadowOffsetX, shadowOffsetY, shadowSigma);

            // 获取有效的水印文本项列表（支持多水印）
            var effectiveTexts = opts.GetEffectiveWatermarkTexts();

            foreach (var textItem in effectiveTexts)
            {
                if (string.IsNullOrWhiteSpace(textItem.Template))
                    continue;

                DrawSingleWatermark(textItem);
            }

            void DrawSingleWatermark(WatermarkTextItem item)
            {
                // 解析水印模板
                string watermarkText = exifInfo != null
                    ? ParseTemplate(item.Template, exifInfo)
                    : item.Template;

                // 按换行符分割为多行
                string[] lines = watermarkText.Split('\n');
                int lineCount = lines.Length;

                // 解析颜色
                SKColor textColor = ParseColor(item.ColorHex);
                SKColor shadowColor = ParseColor(item.ShadowColorHex);

                // 计算初始字体大小
                float fontSize = Math.Max(12, height * item.FontSizeRatio);

                using var typeface = SKTypeface.Default;
                using var measurePaint = new SKPaint { IsAntialias = true };
                using var measureFont = new SKFont(typeface, fontSize) { Embolden = item.Bold };

                // 测量所有行，找到最长行宽度
                float maxLineWidth = 0;
                foreach (string line in lines)
                {
                    float lineWidth = string.IsNullOrEmpty(line) ? 0 : measureFont.MeasureText(line, measurePaint);
                    if (lineWidth > maxLineWidth) maxLineWidth = lineWidth;
                }

                // 行高：使用字体推荐行距 × 行间距系数
                float fontLineHeight = -measureFont.Metrics.Ascent + measureFont.Metrics.Descent + measureFont.Metrics.Leading;
                float lineHeight = fontLineHeight * item.LineSpacing;
                float ascentAbove = -measureFont.Metrics.Ascent;
                float descentBelow = measureFont.Metrics.Descent;

                // 计算水印可用区域
                float watermarkAreaTop = y + newHeight;
                float watermarkAreaHeight = height - watermarkAreaTop;
                float maxAvailableWidth = width - 40;
                float maxAvailableHeight = watermarkAreaHeight - 20;

                // 计算文本块高度
                float CalcBlockHeight()
                {
                    return lineCount > 1
                        ? ascentAbove + (lineCount - 1) * lineHeight + descentBelow
                        : ascentAbove + descentBelow;
                }

                // 自动缩小字体以适应图片宽度
                bool needRemeasure = false;
                if (maxLineWidth > maxAvailableWidth && maxAvailableWidth > 0)
                {
                    float scaleRatio = maxAvailableWidth / maxLineWidth;
                    fontSize *= scaleRatio;
                    needRemeasure = true;
                }

                // 自动缩放适应高度
                if (item.AutoFitFont)
                {
                    float currentBlockHeight = CalcBlockHeight();
                    if (currentBlockHeight > maxAvailableHeight && maxAvailableHeight > 0)
                    {
                        float heightScale = maxAvailableHeight / currentBlockHeight;
                        if (maxLineWidth > maxAvailableWidth && maxAvailableWidth > 0)
                            heightScale = Math.Min(heightScale, maxAvailableWidth / maxLineWidth);
                        fontSize *= heightScale;
                        needRemeasure = true;
                    }
                }

                if (needRemeasure)
                {
                    fontSize = Math.Max(12, fontSize);
                    using var remeasuredFont = new SKFont(typeface, fontSize) { Embolden = item.Bold };

                    maxLineWidth = 0;
                    foreach (string line in lines)
                    {
                        float lineWidth = string.IsNullOrEmpty(line) ? 0 : remeasuredFont.MeasureText(line, measurePaint);
                        if (lineWidth > maxLineWidth) maxLineWidth = lineWidth;
                    }
                    fontLineHeight = -remeasuredFont.Metrics.Ascent + remeasuredFont.Metrics.Descent + remeasuredFont.Metrics.Leading;
                    lineHeight = fontLineHeight * item.LineSpacing;
                    ascentAbove = -remeasuredFont.Metrics.Ascent;
                    descentBelow = remeasuredFont.Metrics.Descent;
                }

                // 测量字体、重测字体和最终绘制字体分别由各自词法作用域恰好释放一次。
                using var wFont = new SKFont(typeface, fontSize) { Embolden = item.Bold };
                float totalBlockHeight = CalcBlockHeight();

                using var textShadowFilter = SKImageFilter.CreateDropShadow(
                    item.ShadowOffsetX,
                    item.ShadowOffsetY,
                    item.ShadowSigma,
                    item.ShadowSigma,
                    shadowColor);
                using var wPaint = new SKPaint
                {
                    Color = textColor,
                    IsAntialias = true,
                    ImageFilter = textShadowFilter,
                };

                // 垂直位置
                float positioningAreaTop = watermarkAreaTop;
                float positioningAreaHeight = watermarkAreaHeight;
                if (positioningAreaHeight < totalBlockHeight + 20)
                {
                    positioningAreaTop = 0;
                    positioningAreaHeight = height;
                }

                float verticalInset = Math.Min(10f,
                    Math.Max(0f, (positioningAreaHeight - totalBlockHeight) / 2f));
                float availableTravel = Math.Max(0f,
                    positioningAreaHeight - totalBlockHeight - verticalInset * 2f);
                float normalizedPosition = Math.Clamp(item.VerticalPosition, 0f, 1f);
                float blockTop = positioningAreaTop + verticalInset + availableTravel * (1f - normalizedPosition);
                float firstLineBaselineY = blockTop + ascentAbove;

                // 水平对齐
                float textX;
                SKTextAlign textAlign;
                if (item.HorizontalAlignment.Equals("Left", StringComparison.OrdinalIgnoreCase))
                {
                    textX = destRect.Left + 20;
                    textAlign = SKTextAlign.Left;
                }
                else if (item.HorizontalAlignment.Equals("Right", StringComparison.OrdinalIgnoreCase))
                {
                    textX = destRect.Right - 20;
                    textAlign = SKTextAlign.Right;
                }
                else
                {
                    textX = destRect.MidX;
                    textAlign = SKTextAlign.Center;
                }

                // 逐行绘制
                for (int i = 0; i < lineCount; i++)
                {
                    float lineY = firstLineBaselineY + i * lineHeight;
                    canvas.DrawText(lines[i], textX, lineY, textAlign, wFont, wPaint);
                }

                // 调试边框
                if (item.ShowBorder)
                {
                    using var borderPaint = new SKPaint
                    {
                        Style = SKPaintStyle.Stroke,
                        Color = ParseColor(item.BorderColorHex),
                        StrokeWidth = item.BorderWidth,
                        IsAntialias = true
                    };

                    float borderPadding = 10;
                    float borderLeft, borderRight;
                    float borderTop = blockTop - borderPadding;
                    float borderBottom = blockTop + totalBlockHeight + borderPadding;

                    if (item.HorizontalAlignment.Equals("Left", StringComparison.OrdinalIgnoreCase))
                    {
                        borderLeft = textX - borderPadding;
                        borderRight = textX + maxLineWidth + borderPadding;
                    }
                    else if (item.HorizontalAlignment.Equals("Right", StringComparison.OrdinalIgnoreCase))
                    {
                        borderLeft = textX - maxLineWidth - borderPadding;
                        borderRight = textX + borderPadding;
                    }
                    else
                    {
                        borderLeft = textX - maxLineWidth / 2 - borderPadding;
                        borderRight = textX + maxLineWidth / 2 + borderPadding;
                    }

                    var borderRect = new SKRect(borderLeft, borderTop, borderRight, borderBottom);
                    canvas.DrawRect(borderRect, borderPaint);
                    DrawDebugCornerMarkers(canvas, borderRect, borderPaint);
                }
            }
        }

        void DrawDebugCornerMarkers(SKCanvas canvas, SKRect rect, SKPaint paint)
        {
            float markerSize = 5;

            // 左上角
            canvas.DrawLine(rect.Left, rect.Top, rect.Left + markerSize, rect.Top, paint);
            canvas.DrawLine(rect.Left, rect.Top, rect.Left, rect.Top + markerSize, paint);

            // 右上角
            canvas.DrawLine(rect.Right - markerSize, rect.Top, rect.Right, rect.Top, paint);
            canvas.DrawLine(rect.Right, rect.Top, rect.Right, rect.Top + markerSize, paint);

            // 左下角
            canvas.DrawLine(rect.Left, rect.Bottom - markerSize, rect.Left, rect.Bottom, paint);
            canvas.DrawLine(rect.Left, rect.Bottom, rect.Left + markerSize, rect.Bottom, paint);

            // 右下角
            canvas.DrawLine(rect.Right - markerSize, rect.Bottom, rect.Right, rect.Bottom, paint);
            canvas.DrawLine(rect.Right, rect.Bottom - markerSize, rect.Right, rect.Bottom, paint);
        }
    }

    /// <summary>
    /// 使用 ImageGenerateOption 生成图像
    /// </summary>
    public static void GenerateWithOptions(
        Stream inputStream,
        Stream outputStream,
        ImageGenerateOption options,
        ExifInfo? exifInfo = null,
        bool isPreview = false)
    {
        GenerateWithOptions(
            inputStream,
            outputStream,
            options.Scale,
            options.CornerRadius,
            options.BlurSigma,
            options.ShadowOffsetX,
            options.ShadowOffsetY,
            options.ShadowSigma,
            null,
            exifInfo,
            options,
            isPreview
        );
    }

    /// <summary>
    /// 解析水印模板，替换 EXIF 占位符。
    /// </summary>
    internal static string ParseTemplate(string template, ExifInfo exif)
        => WatermarkTemplateFormatter.Format(template, exif);

    /// <summary>
    /// 旧公共渲染入口沿用白色回退；非法字符与非法长度一样不得中断已有调用方。
    /// </summary>
    internal static SKColor ParseColor(string? colorHex)
    {
        ArgbColor color = ColorHexParser.ParseOrFallback(
            colorHex, new ArgbColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, byte.MaxValue));
        return new SKColor(color.R, color.G, color.B, color.A);
    }

    [Obsolete("此方法已弃用，请使用带 ImageGenerateOption 参数的版本")]
    private static float CalculateOptimalFontSize(SKCanvas canvas, string text, float maxWidth, float maxFontSize = 72, float minFontSize = 12)
    {
        using var paint = new SKPaint { IsAntialias = true };

        for (float fontSize = maxFontSize; fontSize >= minFontSize; fontSize -= 1f)
        {
            paint.TextSize = fontSize;
            float textWidth = paint.MeasureText(text);

            if (textWidth <= maxWidth)
                return fontSize;
        }

        return minFontSize;
    }
}
