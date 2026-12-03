using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using ImgLib.UI.Tests.TestUtilities;

namespace ImgLib.UI.Tests.Theme;

/// <summary>
/// 对比度计算与关键组合断言（tasks.md 1.4；spec §5.2.3 / §7.1；design §2.3.12 / §2.7.1）。
/// <para>
/// 骨架语义：任务 2.1 前对兜底调色板断言，真实令牌落地后自动对 <c>Themes/ColorTokens.axaml</c> 断言。
/// 正文（≤17pt）要求 ≥4.5:1；大字/粗体（≥18pt）要求 ≥3:1。此处列出的内容/信号/强调文字组合均按正文
/// 阈值 4.5:1 断言；大字阈值由 <see cref="ThresholdsSeparateNormalAndLargeText"/> 证明分支有效。
/// </para>
/// </summary>
public sealed class ContrastRatioTests
{
    // 正文与表面组合：content.primary/secondary/tertiary × surface.base/raised。
    private static readonly (string Foreground, string Background)[] ContentTextCombinations =
    [
        ("ContentPrimaryBrush", "SurfaceBaseBrush"),
        ("ContentPrimaryBrush", "SurfaceRaisedBrush"),
        ("ContentSecondaryBrush", "SurfaceBaseBrush"),
        ("ContentSecondaryBrush", "SurfaceRaisedBrush"),
        ("ContentTertiaryBrush", "SurfaceBaseBrush"),
        ("ContentTertiaryBrush", "SurfaceRaisedBrush")
    ];

    private const double NormalTextMinimumRatio = 4.5;
    private const double LargeTextMinimumRatio = 3.0;

    [Fact]
    public void WcagFormulaMatchesReferenceValues()
    {
        // 黑白对比度为 21:1，同色为 1:1，均为 WCAG 公式的确定性参考值。
        Assert.Equal(21.0, WcagContrast.Ratio(Colors.Black, Colors.White), 2);
        Assert.Equal(1.0, WcagContrast.Ratio(Colors.White, Colors.White), 3);

        // 品牌强调色 #4F6BED 对白字应落在约 4.5:1（design §2.2.3 的边界达标点）。
        double accentOnWhite = WcagContrast.Ratio(Color.Parse("#4F6BED"), Colors.White);
        Assert.InRange(accentOnWhite, 4.4, 4.7);
    }

    [Fact]
    public void ThresholdsSeparateNormalAndLargeText()
    {
        // 白字对 #6C86F5 ≈ 3.3:1：达到大字阈值（≥3），但不足以满足正文阈值（≥4.5）。
        double ratio = WcagContrast.Ratio(Colors.White, Color.Parse("#6C86F5"));
        Assert.True(ratio >= LargeTextMinimumRatio, "白字对 #6C86F5 应达大字阈值 ≥3:1。");
        Assert.True(ratio < NormalTextMinimumRatio, "白字对 #6C86F5 应低于正文阈值 <4.5:1（说明阈值分支有效）。");
    }

    [AvaloniaFact]
    public void KeyTextCombinationsMeetWcagAaInBothThemes()
    {
        TestResourcePalette.EnsureSemanticPalette();

        // 任务 2.1 之后必须对真实 Themes/ColorTokens.axaml 断言（而非内存降级表）。
        Assert.True(ThemeTestHost.IsRealThemeLoaded, "应已加载真实主题 Themes/ColorTokens.axaml。");

        foreach (ThemeVariant variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            ThemeTestHost.UseThemeVariant(variant);

            // content 分级 × surface 分层。
            foreach ((string foreground, string background) in ContentTextCombinations)
            {
                AssertRatioAtLeast(foreground, background, variant, NormalTextMinimumRatio);
            }

            // signal 文本变体 × 主表面。
            foreach (string signalKey in ThemeTestHost.SignalKeys)
            {
                AssertRatioAtLeast(signalKey, "SurfaceBaseBrush", variant, NormalTextMinimumRatio);
            }

            // 强调底上的文字（accent.on × accent.base）。
            AssertRatioAtLeast("AccentOnBrush", "AccentBrush", variant, NormalTextMinimumRatio);
        }
    }

    private static void AssertRatioAtLeast(string foregroundKey, string backgroundKey, ThemeVariant variant, double minimum)
    {
        Color foreground = GetColor(foregroundKey, variant);
        Color background = GetColor(backgroundKey, variant);
        double ratio = WcagContrast.Ratio(foreground, background);

        Assert.True(
            ratio >= minimum - 0.01,
            $"{foregroundKey} 对 {backgroundKey} 在 {variant} 下对比度 {ratio:0.00}:1 未达 {minimum:0.0}:1" +
            $"（前景={WcagContrast.ToHex(foreground)}，背景={WcagContrast.ToHex(background)}）。");
    }

    private static Color GetColor(string key, ThemeVariant variant)
    {
        Assert.True(
            ThemeTestHost.TryGetColor(key, variant, out Color color),
            $"语义色 {key} 在 {variant} 下无法解析为纯色画刷。");
        return color;
    }
}
