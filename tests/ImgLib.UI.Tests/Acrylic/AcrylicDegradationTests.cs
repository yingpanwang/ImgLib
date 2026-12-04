using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;
using ImgLib.UI.Services.Accessibility;
using Xunit;

namespace ImgLib.UI.Tests.Acrylic;

/// <summary>
/// 亚克力降级覆写/移除测试（tasks.md 4.9；spec §5.5.2–5.5.4 / AC6；design §2.4.7 / §2.4.8）。
/// 断言 Reduce Transparency / High Contrast 下 AcrylicSurface* / AcrylicTintBrush / BorderHighlight 的覆写与 Remove 回落。
/// </summary>
public sealed class AcrylicDegradationTests
{
    private static ResourceDictionary Load(string relative)
        => Assert.IsType<ResourceDictionary>(AvaloniaXamlLoader.Load(new Uri("avares://ImgLib.UI/" + relative)));

    /// <summary>构造仅含本测试所需令牌的宿主字典（颜色语义键 + 亚克力令牌）。</summary>
    private static ResourceDictionary CreateHost()
    {
        var host = new ResourceDictionary();
        host.MergedDictionaries.Add(Load("Themes/ColorTokens.axaml"));
        host.MergedDictionaries.Add(Load("Themes/AcrylicTokens.axaml"));
        return host;
    }

    private static byte Alpha(ResourceDictionary host, string key, ThemeVariant variant)
    {
        Assert.True(host.TryGetResource(key, variant, out object? value), $"{key} 无法解析。");
        return Assert.IsAssignableFrom<ISolidColorBrush>(value).Color.A;
    }

    [AvaloniaFact]
    public void ReduceTransparencyOverridesSurfacesToOpaqueAndRemoveRestores()
    {
        var host = CreateHost();

        // 默认（未降级）：强表面为半透明。
        Assert.True(Alpha(host, "AcrylicSurfaceStrongBrush", ThemeVariant.Light) < 255, "默认强表面应为半透明。");

        // 开启 Reduce Transparency：三档表面均覆写为不透明。
        AccessibilityResourceApplicator.ApplyAcrylicDegradation(host, reduceTransparency: true, highContrast: false, ThemeVariant.Light);
        foreach (string key in new[] { "AcrylicSurfaceStrongBrush", "AcrylicSurfaceMediumBrush", "AcrylicSurfaceWeakBrush" })
        {
            Assert.Equal((byte)255, Alpha(host, key, ThemeVariant.Light));
        }

        // 关闭：Remove 覆写，回落半透明默认值。
        AccessibilityResourceApplicator.ApplyAcrylicDegradation(host, reduceTransparency: false, highContrast: false, ThemeVariant.Light);
        Assert.True(Alpha(host, "AcrylicSurfaceStrongBrush", ThemeVariant.Light) < 255, "关闭后应回落到半透明默认值。");
    }

    [AvaloniaFact]
    public void HighContrastOverridesSurfacesAndBorderHighlight()
    {
        var host = CreateHost();

        AccessibilityResourceApplicator.ApplyAcrylicDegradation(host, reduceTransparency: false, highContrast: true, ThemeVariant.Light);

        // 表面不透明。
        Assert.Equal((byte)255, Alpha(host, "AcrylicSurfaceWeakBrush", ThemeVariant.Light));

        // 边框高光覆写为 BorderStrong。
        Assert.True(host.TryGetResource("AcrylicBorderHighlightBrush", ThemeVariant.Light, out object? hl));
        Assert.True(host.TryGetResource("BorderStrongBrush", ThemeVariant.Light, out object? bs));
        Assert.Equal(
            Assert.IsAssignableFrom<ISolidColorBrush>(bs).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(hl).Color);

        // 关闭后移除高光覆写（回落默认高光，不再等于 BorderStrong）。
        AccessibilityResourceApplicator.ApplyAcrylicDegradation(host, reduceTransparency: false, highContrast: false, ThemeVariant.Light);
        Assert.True(host.TryGetResource("AcrylicBorderHighlightBrush", ThemeVariant.Light, out object? restored));
        Assert.NotEqual(
            Assert.IsAssignableFrom<ISolidColorBrush>(bs).Color,
            Assert.IsAssignableFrom<ISolidColorBrush>(restored).Color);
    }

    [AvaloniaFact]
    public void DarkThemeDegradationUsesDarkOpaqueSurfaces()
    {
        var host = CreateHost();

        AccessibilityResourceApplicator.ApplyAcrylicDegradation(host, reduceTransparency: true, highContrast: false, ThemeVariant.Dark);
        Assert.Equal((byte)255, Alpha(host, "AcrylicSurfaceStrongBrush", ThemeVariant.Dark));
    }
}
