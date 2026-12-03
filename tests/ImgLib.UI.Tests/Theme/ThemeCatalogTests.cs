using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;

namespace ImgLib.UI.Tests.Theme;

/// <summary>
/// 主题令牌目录加载测试（tasks.md 2.1–2.4；spec §6.1–6.5）。
/// 直接以 avares:// 加载编译后的主题资源，验证：
/// · ColorTokens 以 ResourceDictionary + ThemeDictionaries 提供 Light/Dark 语义键；
/// · Metrics 提供间距/圆角/动效/图标尺寸等常量且类型正确；
/// · Icons 全部图标可按名解析为 Geometry（AOT 安全的 StreamGeometry）；
/// · Typography 以 Styles 形式提供 ≥10 档文本样式（可被 App.axaml StyleInclude 合并）。
/// </summary>
public sealed class ThemeCatalogTests
{
    private const string BaseUri = "avares://ImgLib.UI/Themes/";

    private static object Load(string file) => AvaloniaXamlLoader.Load(new Uri(BaseUri + file));

    [AvaloniaFact]
    public void ColorTokensIsThemeDictionaryWithLightAndDark()
    {
        var dictionary = Assert.IsType<ResourceDictionary>(Load("ColorTokens.axaml"));

        foreach (ThemeVariant variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            foreach (string key in new[]
                     {
                         "SurfaceBaseBrush", "SurfaceRaisedBrush", "SurfaceSunkenBrush", "SurfaceOverlayBrush",
                         "ContentPrimaryBrush", "ContentSecondaryBrush", "ContentTertiaryBrush",
                         "ContentPlaceholderBrush", "ContentDisabledBrush",
                         "AccentBrush", "AccentHoverBrush", "AccentPressedBrush", "AccentOnBrush",
                         "SignalSuccessBrush", "SignalWarningBrush", "SignalErrorBrush", "SignalInfoBrush",
                         "BorderSubtleBrush", "BorderStrongBrush", "SeparatorBrush"
                     })
            {
                Assert.True(
                    dictionary.TryGetResource(key, variant, out object? value),
                    $"ColorTokens 在 {variant} 下缺少语义键 {key}。");
                Assert.IsAssignableFrom<IBrush>(value);
            }
        }
    }

    [AvaloniaFact]
    public void MetricsExposeExpectedTypedConstants()
    {
        var dictionary = Assert.IsType<ResourceDictionary>(Load("Metrics.axaml"));

        Assert.IsType<Thickness>(dictionary["Space8"]);
        Assert.IsType<CornerRadius>(dictionary["RadiusControl"]);
        Assert.IsType<BoxShadows>(dictionary["ShadowRaised"]);
        Assert.IsType<TimeSpan>(dictionary["MotionFast"]);
        Assert.IsAssignableFrom<Easing>(dictionary["MotionEasing"]);

        Assert.Equal(16d, (double)dictionary["IconSm"]!);
        Assert.Equal(20d, (double)dictionary["IconMd"]!);
        Assert.Equal(28d, (double)dictionary["IconLg"]!);
    }

    [AvaloniaFact]
    public void IconsResolveToGeometry()
    {
        var dictionary = Assert.IsType<ResourceDictionary>(Load("Icons.axaml"));

        string[] iconKeys =
        [
            "IconBrush", "IconImage", "IconExport", "IconWrench", "IconFolderOpen", "IconFolder",
            "IconChevronLeft", "IconChevronRight", "IconXmark", "IconCheck", "IconWarning", "IconInfo",
            "IconArchive", "IconCalendar", "IconClock"
        ];

        foreach (string key in iconKeys)
        {
            Assert.True(dictionary.TryGetResource(key, ThemeVariant.Default, out object? value), $"缺少图标 {key}。");
            Assert.IsAssignableFrom<Geometry>(value);
        }
    }

    [AvaloniaFact]
    public void TypographyProvidesAtLeastTenTextStyles()
    {
        var styles = Assert.IsType<Styles>(Load("Typography.axaml"));
        Assert.True(styles.Count >= 10, $"排版样式应为 10 档，实际 {styles.Count}。");
    }
}
