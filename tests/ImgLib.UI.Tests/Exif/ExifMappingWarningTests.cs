using Avalonia.Headless.XUnit;
using ImgLib.Services;
using ImgLib.UI.ViewModels;

namespace ImgLib.UI.Tests.Exif;

/// <summary>
/// B5-03 / B5-04 的 UI 侧验证：配置回退只提示一次，以及菜单字段来自服务只读快照。
/// </summary>
public sealed class ExifMappingWarningTests
{
    private static ExifFieldMappingResult CreateDefaultResult(
        ExifFieldMappingStatus status,
        string message)
        => new(
            new Dictionary<string, string> { ["Model"] = "相机型号" },
            ExifFieldMappingSource.Default,
            status,
            message);

    [Fact]
    public void ConfigProblemWarningIsShownOnlyOnce()
    {
        WatermarkSettingsViewModel.ResetExifMappingWarningForTests();

        ExifFieldMappingResult malformed = CreateDefaultResult(
            ExifFieldMappingStatus.MalformedJson, "非法 JSON");

        WatermarkSettingsViewModel.NotifyExifMappingFallbackOnce(malformed);
        WatermarkSettingsViewModel.NotifyExifMappingFallbackOnce(malformed);

        // 进程级只提示一次。
        Assert.Equal(1, WatermarkSettingsViewModel.ExifMappingWarningCount);
    }

    [Fact]
    public void MissingConfigDoesNotWarn()
    {
        WatermarkSettingsViewModel.ResetExifMappingWarningForTests();

        ExifFieldMappingResult missing = CreateDefaultResult(
            ExifFieldMappingStatus.Missing, "未找到配置文件");

        WatermarkSettingsViewModel.NotifyExifMappingFallbackOnce(missing);

        // 纯缺失属正常默认，不提示。
        Assert.Equal(0, WatermarkSettingsViewModel.ExifMappingWarningCount);
    }

    [AvaloniaFact]
    public void MenuFieldsComeFromConfigServiceSnapshot()
    {
        var viewModel = new WatermarkSettingsViewModel();

        // 字段项由服务快照一次性构建，不应为空且包含默认字段。
        Assert.NotEmpty(viewModel.ExifFieldItems);
        ExifFieldItem model = viewModel.ExifFieldItems.First(item => item.Key == "Model");
        Assert.False(string.IsNullOrWhiteSpace(model.DisplayName));
        Assert.Equal("{Model}", model.Placeholder);
    }
}
