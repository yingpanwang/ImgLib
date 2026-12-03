namespace ImgLib.WatermarkPipeline;

/// <summary>
/// 集中执行渲染边界校验，确保失控参数在任何平铺循环和全分辨率表面分配之前被拒绝。
/// </summary>
internal static class WatermarkRenderValidation
{
    internal const int MaximumTextBlockCount = 100_000;

    internal static void ValidateOptions(ImageGenerateOption options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ValidatePositiveFinite(options.Scale, nameof(options.Scale));
        ValidateNonNegativeFinite(options.CornerRadius, nameof(options.CornerRadius));
        ValidateBlurSigma(options.BlurSigma);
        ValidateFinite(options.ShadowOffsetX, nameof(options.ShadowOffsetX));
        ValidateFinite(options.ShadowOffsetY, nameof(options.ShadowOffsetY));
        ValidateNonNegativeFinite(options.ShadowSigma, nameof(options.ShadowSigma));

        foreach (WatermarkTextItem item in options.GetEffectiveWatermarkTexts())
        {
            if (string.IsNullOrWhiteSpace(item.Template))
                continue;

            ValidateText(
                item.FontSizeRatio, item.LineSpacing, item.VerticalPosition,
                item.UseAdvancedPositioning, item.PositionX, item.PositionY,
                item.Repeat, item.RepeatSpacingX, item.RepeatSpacingY, item.RepeatAngle,
                item.ShadowOffsetX, item.ShadowOffsetY, item.ShadowSigma,
                item.ShowBorder, item.BorderWidth);
        }
    }

    internal static void ValidateTextCommand(TextWatermarkCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ValidateText(
            command.FontSizeRatio, command.LineSpacing, command.VerticalPosition,
            command.UseAdvancedPositioning, command.PositionX, command.PositionY,
            command.Repeat, command.RepeatSpacingX, command.RepeatSpacingY, command.RepeatAngle,
            command.ShadowOffsetX, command.ShadowOffsetY, command.ShadowSigma,
            command.ShowBorder, command.BorderWidth);
    }

    internal static void ValidateBlurSigma(float sigma)
        => ValidateNonNegativeFinite(sigma, nameof(BlurBackgroundCommand.Sigma));

    internal static TilingGrid CreateTilingGrid(
        SKRect reference,
        float spacingRatioX,
        float spacingRatioY,
        float totalBlockHeight)
    {
        ValidatePositiveFinite(spacingRatioX, nameof(TextWatermarkCommand.RepeatSpacingX));
        ValidatePositiveFinite(spacingRatioY, nameof(TextWatermarkCommand.RepeatSpacingY));
        ValidatePositiveFinite(reference.Width, "平铺参考宽度");
        ValidatePositiveFinite(reference.Height, "平铺参考高度");
        ValidateNonNegativeFinite(totalBlockHeight, nameof(totalBlockHeight));

        double spacingX = (double)reference.Width * spacingRatioX;
        double spacingY = (double)reference.Height * spacingRatioY;
        if (!double.IsFinite(spacingX) || spacingX <= 0 || spacingX > float.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(spacingRatioX), "水平平铺步长无效或溢出。");
        if (!double.IsFinite(spacingY) || spacingY <= 0 || spacingY > float.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(spacingRatioY), "垂直平铺步长无效或溢出。");

        // 先以 double 估算并核对预算，再收窄为 int，避免极端输入发生整数回绕。
        double columns = Math.Ceiling(reference.Width / spacingX);
        double rows = Math.Ceiling((reference.Height + (double)totalBlockHeight) / spacingY);
        double blockCount = rows * columns;
        if (!double.IsFinite(rows) || !double.IsFinite(columns) ||
            rows < 1 || columns < 1 || rows > MaximumTextBlockCount || columns > MaximumTextBlockCount ||
            !double.IsFinite(blockCount) || blockCount > MaximumTextBlockCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(spacingRatioX),
                $"平铺密度过高，预计文本块数量不得超过 {MaximumTextBlockCount}。");
        }

        return new TilingGrid((int)rows, (int)columns, (float)spacingX, (float)spacingY);
    }

    internal static void ValidateTilingBudget(ImageGenerateOption options, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (width <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0)
            throw new ArgumentOutOfRangeException(nameof(height));

        float newWidth = width * options.Scale;
        float newHeight = height * options.Scale;
        float x = (width - newWidth) / 2f;
        float y = (height - newHeight) / 2f;
        var imageRect = new SKRect(x, y, x + newWidth, y + newHeight);
        var canvasRect = new SKRect(0, 0, width, height);

        foreach (WatermarkTextItem item in options.GetEffectiveWatermarkTexts())
        {
            if (!item.Repeat || string.IsNullOrWhiteSpace(item.Template))
                continue;

            SKRect reference;
            if (item.UseAdvancedPositioning)
            {
                reference = item.RelativeToCanvas ? canvasRect : imageRect;
            }
            else
            {
                reference = new SKRect(imageRect.Left, imageRect.Bottom, imageRect.Right, height);
                if (reference.Width <= 0 || reference.Height <= 0)
                    reference = imageRect;
            }

            // 此处以零文本高度计算保守下限；实际字体测量后访问者仍会复核完整预算。
            CreateTilingGrid(reference, item.RepeatSpacingX, item.RepeatSpacingY, 0);
        }
    }

    private static void ValidateText(
        float fontSizeRatio, float lineSpacing, float verticalPosition,
        bool advancedPositioning, float positionX, float positionY,
        bool repeat, float spacingX, float spacingY, float angle,
        float shadowOffsetX, float shadowOffsetY, float shadowSigma,
        bool showBorder, float borderWidth)
    {
        ValidatePositiveFinite(fontSizeRatio, nameof(TextWatermarkCommand.FontSizeRatio));
        ValidatePositiveFinite(lineSpacing, nameof(TextWatermarkCommand.LineSpacing));
        ValidateFinite(verticalPosition, nameof(TextWatermarkCommand.VerticalPosition));
        ValidateFinite(shadowOffsetX, nameof(TextWatermarkCommand.ShadowOffsetX));
        ValidateFinite(shadowOffsetY, nameof(TextWatermarkCommand.ShadowOffsetY));
        ValidateNonNegativeFinite(shadowSigma, nameof(TextWatermarkCommand.ShadowSigma));

        if (advancedPositioning)
        {
            ValidateFinite(positionX, nameof(TextWatermarkCommand.PositionX));
            ValidateFinite(positionY, nameof(TextWatermarkCommand.PositionY));
        }

        if (repeat)
        {
            ValidatePositiveFinite(spacingX, nameof(TextWatermarkCommand.RepeatSpacingX));
            ValidatePositiveFinite(spacingY, nameof(TextWatermarkCommand.RepeatSpacingY));
            ValidateFinite(angle, nameof(TextWatermarkCommand.RepeatAngle));
        }

        if (showBorder)
            ValidatePositiveFinite(borderWidth, nameof(TextWatermarkCommand.BorderWidth));
    }

    private static void ValidateFinite(float value, string parameterName)
    {
        if (!float.IsFinite(value))
            throw new ArgumentOutOfRangeException(parameterName, value, "参数必须为有限数值。");
    }

    private static void ValidatePositiveFinite(float value, string parameterName)
    {
        if (!float.IsFinite(value) || value <= 0)
            throw new ArgumentOutOfRangeException(parameterName, value, "参数必须为有限正数。");
    }

    private static void ValidateNonNegativeFinite(float value, string parameterName)
    {
        if (!float.IsFinite(value) || value < 0)
            throw new ArgumentOutOfRangeException(parameterName, value, "参数必须为有限非负数。");
    }

    internal readonly record struct TilingGrid(int Rows, int Columns, float SpacingX, float SpacingY);
}
