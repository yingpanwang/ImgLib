using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Headless.XUnit;

namespace ImgLib.UI.Tests.Theme;

/// <summary>
/// B2 任务 3.3 回归：旧资源键可解析性。
/// <para>
/// 背景：B0 将语义令牌迁入 <c>Themes/ColorTokens.axaml</c> 的 <c>ThemeDictionaries</c>，旧键
/// （<c>MaterialFunctional/MaterialOverlay</c> 与 <c>SidebarBg/TextPrimary/HoverBg…</c>）改由
/// <c>Themes/Metrics.axaml</c> 与 <c>Themes/LegacyAliases.axaml</c> 以扁平资源继续提供，以保证未迁移视图不失效。
/// 本测试直接加载真实 XAML 字典逐键断言“可解析为画刷”，防止升级/重构误删旧键导致运行期缺失资源异常。
/// </para>
/// </summary>
public sealed class LegacyResourceKeyTests
{
    private const string UiAssetRoot = "avares://ImgLib.UI/";

    // LegacyAliases.axaml 中全部旧键（与文件内容一一对应）。
    private static readonly string[] LegacyKeys =
    [
        "SidebarBg", "ContentBg", "PanelBg",
        "AccentBrush", "AccentHoverBrush", "AccentPressedBrush",
        "TextPrimary", "TextSecondary", "TextTertiary",
        "BorderSubtle", "HoverBg", "SelectedBg",
        "ThumbPlaceholderBg", "InputBg", "InputBorder"
    ];

    [AvaloniaFact]
    public void LegacyAliasKeysResolveAsBrushes()
    {
        ResourceDictionary dictionary = LoadDictionary("Themes/LegacyAliases.axaml");

        foreach (string key in LegacyKeys)
        {
            Assert.True(
                dictionary.TryGetResource(key, ThemeVariant.Default, out object? value),
                $"旧资源键 {key} 在 LegacyAliases.axaml 中缺失。");
            Assert.IsAssignableFrom<IBrush>(value);
        }
    }

    [AvaloniaFact]
    public void MaterialKeysResolveAsTranslucentBrushes()
    {
        ResourceDictionary dictionary = LoadDictionary("Themes/Metrics.axaml");

        foreach (string key in new[] { "MaterialFunctional", "MaterialOverlay" })
        {
            Assert.True(
                dictionary.TryGetResource(key, ThemeVariant.Default, out object? value),
                $"材质键 {key} 在 Metrics.axaml 中缺失。");
            var brush = Assert.IsAssignableFrom<ISolidColorBrush>(value);

            // 半透明材质：alpha 必须小于 255（Reduce Transparency 时由可访问性服务覆写为不透明）。
            Assert.True(brush.Color.A < 255, $"材质键 {key} 预期为半透明，实际 alpha={brush.Color.A}。");
        }
    }

    private static ResourceDictionary LoadDictionary(string relativePath)
        => Assert.IsType<ResourceDictionary>(AvaloniaXamlLoader.Load(new Uri(UiAssetRoot + relativePath)));
}
