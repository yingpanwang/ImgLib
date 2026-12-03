using Avalonia.Headless.XUnit;
using Avalonia.Media;
using ImgLib.UI.Messages;
using ImgLib.UI.Models;
using ImgLib.UI.Services;
using ImgLib.UI.ViewModels;

namespace ImgLib.UI.Tests.Watermark;

public sealed class PresetApplicationTests
{
    [AvaloniaFact]
    public void LoadingPresetSynchronizesAllDerivedStateAndRequestsPreviewOnce()
    {
        var viewModel = new WatermarkSettingsViewModel();
        int baseline = viewModel.PreviewRequestCount;

        WatermarkSettings preset = BuildDistinctPreset();
        int previewBefore = viewModel.PreviewRequestCount;

        viewModel.Settings = preset;

        Assert.Equal(previewBefore + 1, viewModel.PreviewRequestCount);

        // 设置对象身份与全部派生状态都来自新预设。
        Assert.Same(preset, viewModel.Settings);
        Assert.Equal(preset.WatermarkTextItems.Count, viewModel.WatermarkTextItems.Count);
        Assert.Equal(0, viewModel.SelectedWatermarkTextIndex);

        var selected = viewModel.SelectedWatermarkText;
        Assert.NotNull(selected);
        Assert.Equal("LEFT {Model}", selected!.Template);
        Assert.Equal("Left", selected.HorizontalAlignment);
        Assert.Equal("Right", selected.AdvancedHAlign);
        Assert.Equal("Top", selected.AdvancedVAlign);

        Assert.Equal(0, viewModel.HorizontalAlignIndex);
        Assert.Equal(2, viewModel.AdvancedHAlignIndex);
        Assert.Equal(0, viewModel.AdvancedVAlignIndex);
        Assert.Equal(25, viewModel.PositionXPercent);
        Assert.Equal(75, viewModel.PositionYPercent);

        // 非匹配预设值应进入自定义态，而非残留旧索引。
        Assert.True(viewModel.IsCornerRadiusCustom);
        Assert.True(viewModel.IsBlurSigmaCustom);
        Assert.True(viewModel.IsShadowOffsetCustom);

        var color = Assert.IsType<SolidColorBrush>(viewModel.WatermarkColorBrush);
        Assert.Equal(Color.Parse("#112233"), color.Color);

        Assert.True(viewModel.PreviewRequestCount > baseline);
    }

    [AvaloniaFact]
    public void LoadingSecondPresetUnsubscribesOldAndSubscribesNew()
    {
        var viewModel = new WatermarkSettingsViewModel();
        WatermarkSettings first = BuildDistinctPreset();
        WatermarkSettings second = BuildDistinctPreset();

        viewModel.Settings = first;
        viewModel.Settings = second;

        // 只保留一份自动预览订阅：外部改写新预设时恰好触发一次请求。
        try
        {
            SystemSettingsService.Current.PreviewSettings.AutoPreview = true;
            int before = viewModel.PreviewRequestCount;

            second.Scale = 0.71f;
            Assert.Equal(before + 1, viewModel.PreviewRequestCount);

            // 旧预设已退订，不应再触发任何预览请求。
            int afterNew = viewModel.PreviewRequestCount;
            first.Scale = 0.66f;
            Assert.Equal(afterNew, viewModel.PreviewRequestCount);
        }
        finally
        {
            SystemSettingsService.Current.PreviewSettings.AutoPreview = false;
        }
    }

    private static WatermarkSettings BuildDistinctPreset()
    {
        var item = new WatermarkTextItemSettings
        {
            Template = "LEFT {Model}",
            ColorHex = "#112233",
            HorizontalAlignment = "Left",
            AdvancedHAlign = "Right",
            AdvancedVAlign = "Top",
            PositionX = 0.25f,
            PositionY = 0.75f,
            ShadowOffsetX = 4f,
            ShadowOffsetY = 6f,
            ShadowSigma = 9f,
        };

        var settings = new WatermarkSettings
        {
            CornerRadius = 999f,
            BlurSigma = 888f,
            ShadowOffsetX = 123f,
            ShadowOffsetY = 456f,
        };
        settings.WatermarkTextItems.Clear();
        settings.WatermarkTextItems.Add(item);
        return settings;
    }
}
