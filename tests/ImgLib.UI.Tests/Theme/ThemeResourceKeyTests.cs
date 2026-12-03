using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using ImgLib.UI.Tests.TestUtilities;

namespace ImgLib.UI.Tests.Theme;

/// <summary>
/// 语义颜色令牌“存在性 + 双变体”测试（tasks.md 1.3；spec §4.4.2 / §6.1；design §2.2.6 / §2.7.1）。
/// <para>
/// 骨架语义：任务 2.1 落地 <c>Themes/ColorTokens.axaml</c> 之前，<see cref="ThemeTestHost.TryLoadRealTheme"/>
/// 返回 false，<see cref="TestResourcePalette.EnsureSemanticPalette"/> 注入同结构的兜底调色板，
/// 使本测试先验证“键可解析 + 变体切换机制”本身；真实令牌落地后自动改为对真实主题断言，无需改写。
/// </para>
/// </summary>
public sealed class ThemeResourceKeyTests
{
    private static readonly ThemeVariant[] Variants = [ThemeVariant.Light, ThemeVariant.Dark];

    [AvaloniaFact]
    public void SemanticColorKeysResolveToBrushInBothVariants()
    {
        TestResourcePalette.Ensure();
        TestResourcePalette.EnsureSemanticPalette();

        // 任务 2.1 之后必须解析真实 Themes/ColorTokens.axaml（而非内存降级表），否则说明资源未打包/加载失败。
        Assert.True(ThemeTestHost.IsRealThemeLoaded, "应已加载真实主题 Themes/ColorTokens.axaml。");

        foreach (ThemeVariant variant in Variants)
        {
            ThemeTestHost.UseThemeVariant(variant);
            foreach (string key in ThemeTestHost.AllSemanticKeys)
            {
                bool resolved = ThemeTestHost.TryGetBrush(key, variant, out IBrush? brush);
                Assert.True(resolved, $"语义键 {key} 在 {variant} 下未能解析为 IBrush。");
                Assert.NotNull(brush);
            }
        }
    }

    [AvaloniaFact]
    public void SemanticColorKeysDifferBetweenLightAndDark()
    {
        TestResourcePalette.Ensure();
        TestResourcePalette.EnsureSemanticPalette();

        foreach (string key in ThemeTestHost.KeysRequiringVariantDifference)
        {
            ThemeTestHost.UseLightTheme();
            Assert.True(
                ThemeTestHost.TryGetColor(key, ThemeVariant.Light, out Color light),
                $"{key} 在浅色下无法解析为纯色画刷。");

            ThemeTestHost.UseDarkTheme();
            Assert.True(
                ThemeTestHost.TryGetColor(key, ThemeVariant.Dark, out Color dark),
                $"{key} 在深色下无法解析为纯色画刷。");

            Assert.NotEqual(WcagContrast.ToHex(light), WcagContrast.ToHex(dark));
        }
    }
}
