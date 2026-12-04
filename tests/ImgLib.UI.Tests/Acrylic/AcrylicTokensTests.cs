using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;
using Xunit;

namespace ImgLib.UI.Tests.Acrylic;

/// <summary>
/// 亚克力令牌测试（tasks.md 4.9；spec §6.1 / AC12；design §2.4.5 / §2.7.2）。
/// 覆盖：令牌存在性 + Light/Dark 双变体 + 降级三态（*OpaqueBrush）+ 取值区间 + 合成面透明度分级。
/// </summary>
public sealed class AcrylicTokensTests
{
    private const string TokensUri = "avares://ImgLib.UI/Themes/AcrylicTokens.axaml";

    private static readonly ThemeVariant[] Variants = [ThemeVariant.Light, ThemeVariant.Dark];

    /// <summary>需为 IBrush 的令牌键（含合成面与降级三态）。</summary>
    private static readonly string[] BrushKeys =
    [
        "AcrylicTintBrush",
        "AcrylicBorderHighlightBrush",
        "AcrylicFallbackBrush",
        "AcrylicSurfaceStrongBrush", "AcrylicSurfaceMediumBrush", "AcrylicSurfaceWeakBrush",
        "AcrylicSurfaceStrongOpaqueBrush", "AcrylicSurfaceMediumOpaqueBrush", "AcrylicSurfaceWeakOpaqueBrush"
    ];

    /// <summary>需为 double 的令牌键。</summary>
    private static readonly string[] DoubleKeys =
    [
        "AcrylicTintOpacityLight", "AcrylicTintOpacityDark",
        "AcrylicMaterialOpacityStrong", "AcrylicMaterialOpacityMedium", "AcrylicMaterialOpacityWeak",
        "AcrylicBlurRadiusWeak", "AcrylicBlurRadiusStrong", "AcrylicNoiseOpacity"
    ];

    private static ResourceDictionary LoadTokens()
        => Assert.IsType<ResourceDictionary>(AvaloniaXamlLoader.Load(new Uri(TokensUri)));

    [AvaloniaFact]
    public void AllTokensResolveInBothVariants()
    {
        ResourceDictionary tokens = LoadTokens();

        foreach (ThemeVariant variant in Variants)
        {
            foreach (string key in BrushKeys)
            {
                Assert.True(tokens.TryGetResource(key, variant, out object? value), $"{key} 在 {variant} 下缺失。");
                Assert.IsAssignableFrom<IBrush>(value);
            }

            foreach (string key in DoubleKeys)
            {
                Assert.True(tokens.TryGetResource(key, variant, out object? value), $"{key} 在 {variant} 下缺失。");
                Assert.IsType<double>(value);
            }

            // 特性开关：Light/Dark 均为 true。
            Assert.True(tokens.TryGetResource("AcrylicFeatureEnabled", variant, out object? feature));
            Assert.True(Assert.IsType<bool>(feature));
        }
    }

    [AvaloniaFact]
    public void OpaqueBrushVariantsExistAndAreFullyOpaque()
    {
        ResourceDictionary tokens = LoadTokens();

        foreach (ThemeVariant variant in Variants)
        {
            foreach (string key in new[]
                     {
                         "AcrylicSurfaceStrongOpaqueBrush", "AcrylicSurfaceMediumOpaqueBrush",
                         "AcrylicSurfaceWeakOpaqueBrush"
                     })
            {
                Assert.True(tokens.TryGetResource(key, variant, out object? value));
                var brush = Assert.IsAssignableFrom<ISolidColorBrush>(value);
                Assert.Equal((byte)255, brush.Color.A);
            }
        }
    }

    [AvaloniaFact]
    public void TokenValuesAreWithinSpecRanges()
    {
        ResourceDictionary tokens = LoadTokens();
        double Get(string key, ThemeVariant variant)
        {
            Assert.True(tokens.TryGetResource(key, variant, out object? value));
            return Assert.IsType<double>(value);
        }

        // tint opacity：浅 0.40–0.70 / 深 0.50–0.80（spec §6.1.2）。
        Assert.InRange(Get("AcrylicTintOpacityLight", ThemeVariant.Light), 0.40, 0.70);
        Assert.InRange(Get("AcrylicTintOpacityDark", ThemeVariant.Dark), 0.50, 0.80);

        // material opacity：0.55–0.85（spec §6.1.3），且强 < 中 < 弱（强更通透）。
        foreach (ThemeVariant variant in Variants)
        {
            double strong = Get("AcrylicMaterialOpacityStrong", variant);
            double medium = Get("AcrylicMaterialOpacityMedium", variant);
            double weak = Get("AcrylicMaterialOpacityWeak", variant);
            Assert.InRange(strong, 0.55, 0.85);
            Assert.InRange(medium, 0.55, 0.85);
            Assert.InRange(weak, 0.55, 0.85);
            Assert.True(strong < medium && medium < weak, "材质不透明度应满足 强<中<弱。");
        }

        // blur 半径：弱 8–16 / 强 20–32（spec §6.1.4）。
        Assert.InRange(Get("AcrylicBlurRadiusWeak", ThemeVariant.Light), 8, 16);
        Assert.InRange(Get("AcrylicBlurRadiusStrong", ThemeVariant.Light), 20, 32);

        // 噪声默认关闭（OQ-6）。
        Assert.Equal(0.0, Get("AcrylicNoiseOpacity", ThemeVariant.Light));
    }

    [AvaloniaFact]
    public void SurfaceBrushesAreSemiTransparentAndGradedStrongToWeak()
    {
        ResourceDictionary tokens = LoadTokens();

        foreach (ThemeVariant variant in Variants)
        {
            byte Alpha(string key)
            {
                Assert.True(tokens.TryGetResource(key, variant, out object? value));
                var brush = Assert.IsAssignableFrom<ISolidColorBrush>(value);
                return brush.Color.A;
            }

            byte strong = Alpha("AcrylicSurfaceStrongBrush");
            byte medium = Alpha("AcrylicSurfaceMediumBrush");
            byte weak = Alpha("AcrylicSurfaceWeakBrush");

            // 半透明（未达全不透明）：0.55–0.90 的 alpha 区间。
            Assert.InRange(strong / 255.0, 0.55, 0.90);
            Assert.True(strong < medium && medium < weak, "合成面 alpha 应满足 强<中<弱。");
        }
    }

    [AvaloniaFact]
    public void BlurEffectResourcesMatchRadiusTokens()
    {
        ResourceDictionary tokens = LoadTokens();

        Assert.True(tokens.TryGetResource("AcrylicBlurStrongEffect", null, out object? strongEffect));
        Assert.True(tokens.TryGetResource("AcrylicBlurWeakEffect", null, out object? weakEffect));

        var strongBlur = Assert.IsType<BlurEffect>(strongEffect);
        var weakBlur = Assert.IsType<BlurEffect>(weakEffect);

        Assert.True(tokens.TryGetResource("AcrylicBlurRadiusStrong", ThemeVariant.Light, out object? strongRadius));
        Assert.True(tokens.TryGetResource("AcrylicBlurRadiusWeak", ThemeVariant.Light, out object? weakRadius));

        Assert.Equal(Assert.IsType<double>(strongRadius), strongBlur.Radius);
        Assert.Equal(Assert.IsType<double>(weakRadius), weakBlur.Radius);
    }
}
