using Avalonia.Headless.XUnit;
using Avalonia.Media;
using ImgLib.UI.ViewModels;

namespace ImgLib.UI.Tests.Watermark;

public sealed class ColorBrushTests
{
    [AvaloniaFact]
    public void InvalidColorsUseDistinctTextShadowAndBorderFallbacks()
    {
        var viewModel = new WatermarkSettingsViewModel();
        var item = viewModel.SelectedWatermarkText;
        Assert.NotNull(item);
        item.ColorHex = "#GG0000";
        item.ShadowColorHex = string.Empty;
        item.BorderColorHex = "#12345";

        // 重新选中会刷新三个派生画笔，覆盖用户实际编辑后的绑定路径。
        viewModel.SelectedWatermarkTextIndex = -1;
        viewModel.SelectedWatermarkTextIndex = 0;

        Assert.Equal(Colors.White, GetColor(viewModel.WatermarkColorBrush));
        Assert.Equal(Color.FromArgb(128, 0, 0, 0), GetColor(viewModel.WatermarkShadowColorBrush));
        Assert.Equal(Colors.Lime, GetColor(viewModel.WatermarkBorderColorBrush));
    }

    [AvaloniaFact]
    public void ValidArgbUsesTheSameChannelOrderAsCoreParser()
    {
        var brush = WatermarkSettingsViewModel.ParseColorBrush("#80112233", Colors.White);

        Assert.Equal(Color.FromArgb(128, 17, 34, 51), GetColor(brush));
    }

    private static Color GetColor(IBrush? brush)
    {
        var solidBrush = Assert.IsType<SolidColorBrush>(brush);
        return solidBrush.Color;
    }
}
