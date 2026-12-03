using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;

// 整个 UI 测试程序集共用同一 Headless 应用，避免测试间重复初始化平台服务。
[assembly: AvaloniaTestApplication(typeof(ImgLib.UI.Tests.TestUtilities.HeadlessTestApplicationBuilder))]

namespace ImgLib.UI.Tests.TestUtilities;

public sealed class HeadlessTestApplication : Application
{
}

public static class HeadlessTestApplicationBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<HeadlessTestApplication>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions
            {
                UseHeadlessDrawing = true
            });
    }
}

/// <summary>
/// 主题测试宿主辅助：集中封装“加载真实主题令牌 / 切换 Light·Dark / 读取语义键画刷”三项能力，
/// 供 1.3/1.4 及后续任务共用。全部基于 <see cref="Application.Current"/>，可在 Headless 下工作。
/// <para>
/// 两条解析路径：
/// 1) 真实主题 <c>Themes/ColorTokens.axaml</c>（任务 2.1 产物）存在时：直接从该主题资源提供者按变体解析；
///    刻意绕过 <see cref="Application.Current"/> 的平铺资源，避免既有兼容键（如 flat <c>AccentBrush</c>）
///    遮蔽同名的主题化语义键。
/// 2) 真实主题尚未落地时：语义键改由本类的内存“降级表”按 Light/Dark 提供，用于骨架断言；
///    真实主题落地后自动切换为路径 1，同一批测试无需改写。
/// </para>
/// </summary>
public static class ThemeTestHost
{
    /// <summary>真实主题令牌字典的程序集资源 URI（任务 2.1 产物）。</summary>
    public const string ThemeTokensAssetUri = "avares://ImgLib.UI/Themes/ColorTokens.axaml";

    private static readonly object SyncRoot = new();
    private static bool _loadAttempted;
    private static IResourceProvider? _realThemeProvider;

    // spec §6.1 全部分级语义键清单（资源键名与 design §2.2.3 令牌表一致，均带 Brush 后缀）。
    public static readonly IReadOnlyList<string> SurfaceKeys =
    [
        "SurfaceBaseBrush", "SurfaceRaisedBrush", "SurfaceSunkenBrush", "SurfaceOverlayBrush"
    ];

    public static readonly IReadOnlyList<string> ContentKeys =
    [
        "ContentPrimaryBrush", "ContentSecondaryBrush", "ContentTertiaryBrush",
        "ContentPlaceholderBrush", "ContentDisabledBrush"
    ];

    public static readonly IReadOnlyList<string> AccentKeys =
    [
        "AccentBrush", "AccentHoverBrush", "AccentPressedBrush", "AccentOnBrush"
    ];

    public static readonly IReadOnlyList<string> SignalKeys =
    [
        "SignalSuccessBrush", "SignalWarningBrush", "SignalErrorBrush", "SignalInfoBrush"
    ];

    public static readonly IReadOnlyList<string> BorderKeys =
    [
        "BorderSubtleBrush", "BorderStrongBrush", "SeparatorBrush"
    ];

    /// <summary>spec §6.1 全部语义键（Surface + Content + Accent + Signal + Border）。</summary>
    public static readonly IReadOnlyList<string> AllSemanticKeys =
        SurfaceKeys.Concat(ContentKeys).Concat(AccentKeys).Concat(SignalKeys).Concat(BorderKeys).ToArray();

    /// <summary>
    /// 需要断言“浅/深变体颜色不同”的键：除 AccentOnBrush 外全部。
    /// 原因：accent.on 是强调底上的文字色，浅/深两套外观都可能取白色（#FFFFFF），
    /// 其可达性由 accent.base 的双变体保证；强行要求它两变体不同属误判。
    /// </summary>
    public static readonly IReadOnlyList<string> KeysRequiringVariantDifference =
        AllSemanticKeys.Where(key => !string.Equals(key, "AccentOnBrush", StringComparison.Ordinal)).ToArray();

    // 降级调色板：真实主题落地前的临时取值（design §2.2.3 / §2.3.12 候选 A，已按 WCAG 校验关键组合达标）。
    // 与“兼容旧键”分离存放，避免同名 legacy 平铺键（flat AccentBrush 等）遮蔽主题化取值。
    private static readonly Dictionary<string, (string Light, string Dark)> FallbackSemanticColors =
        new(StringComparer.Ordinal)
        {
            ["SurfaceBaseBrush"] = ("#FFFFFF", "#1C1C1E"),
            ["SurfaceRaisedBrush"] = ("#FAFBFC", "#2C2C2E"),
            ["SurfaceSunkenBrush"] = ("#F9FAFB", "#3A3A3C"),
            ["SurfaceOverlayBrush"] = ("#FFFFFF", "#2C2C2E"),
            ["ContentPrimaryBrush"] = ("#1F2937", "#F5F5F7"),
            ["ContentSecondaryBrush"] = ("#4B5563", "#C7C7CC"),
            ["ContentTertiaryBrush"] = ("#6B7280", "#AEAEB2"),
            ["ContentPlaceholderBrush"] = ("#6B7280", "#AEAEB2"),
            ["ContentDisabledBrush"] = ("#A1A1A6", "#6E6E73"),
            ["AccentBrush"] = ("#4F6BED", "#3B55D9"),
            ["AccentHoverBrush"] = ("#3B55D9", "#4F6BED"),
            ["AccentPressedBrush"] = ("#2E45B8", "#2637A0"),
            ["AccentOnBrush"] = ("#FFFFFF", "#FFFFFF"),
            ["SignalSuccessBrush"] = ("#0E7C57", "#34D399"),
            ["SignalWarningBrush"] = ("#8A5A00", "#F5B54A"),
            ["SignalErrorBrush"] = ("#C0362C", "#FF6B6B"),
            ["SignalInfoBrush"] = ("#2563A8", "#5AA9F0"),
            ["BorderSubtleBrush"] = ("#E5E7EB", "#38383A"),
            ["BorderStrongBrush"] = ("#D1D5DB", "#48484A"),
            ["SeparatorBrush"] = ("#E5E7EB", "#38383A")
        };

    /// <summary>真实主题是否已成功加载（任务 2.1 之前为 false）。</summary>
    public static bool IsRealThemeLoaded => _realThemeProvider is not null;

    /// <summary>
    /// 尝试加载真实 <c>Themes/ColorTokens.axaml</c>。文件不存在或加载失败时返回 false（降级），
    /// 且仅尝试一次，避免重复合并资源。并发安全。
    /// </summary>
    public static bool TryLoadRealTheme()
    {
        lock (SyncRoot)
        {
            if (_loadAttempted)
                return _realThemeProvider is not null;

            _loadAttempted = true;

            if (Application.Current is not { } application)
                return false;

            try
            {
                var uri = new Uri(ThemeTokensAssetUri);
                var include = new ResourceInclude(uri) { Source = uri };

                // 判定“真实主题可用”的关键：能否解析一个已知语义键。
                // 说明：Avalonia 11 的 axaml 经 XamlIL 编译后可由 ResourceInclude 解析，但 AssetLoader.Exists
                // 对“编译型 axaml”并不返回 true（其只索引原始资源），因此不能用 Exists 作为门槛；
                // 这里直接尝试解析，失败才降级到内存调色板。
                if (!include.TryGetResource("ContentPrimaryBrush", ThemeVariant.Light, out _))
                    return false;

                // 合并进应用资源使动态引用可用；同时保留 provider 供本类按变体精确解析。
                application.Resources.MergedDictionaries.Add(include);
                _realThemeProvider = include;
            }
            catch
            {
                // 加载异常同样降级：测试据此转用内存降级表，避免基础设施本身导致红。
                _realThemeProvider = null;
            }

            return _realThemeProvider is not null;
        }
    }

    /// <summary>切换应用请求的主题变体；ThemeDictionaries 将据此解析同名语义键。</summary>
    public static void UseThemeVariant(ThemeVariant variant)
    {
        if (Application.Current is { } application)
            application.RequestedThemeVariant = variant;
    }

    public static void UseLightTheme() => UseThemeVariant(ThemeVariant.Light);

    public static void UseDarkTheme() => UseThemeVariant(ThemeVariant.Dark);

    /// <summary>当前实际生效的主题变体（未设置时为 Default，实际按 Light 处理）。</summary>
    public static ThemeVariant CurrentVariant =>
        Application.Current?.ActualThemeVariant ?? ThemeVariant.Default;

    /// <summary>在指定变体下按语义键解析画刷；解析失败或非画刷返回 false。</summary>
    public static bool TryGetBrush(string key, ThemeVariant variant, out IBrush? brush)
    {
        brush = null;

        if (Application.Current is not { } application)
            return false;

        // 路径 1：真实主题存在时，直接从主题资源提供者按变体解析，规避 legacy 平铺键遮蔽。
        if (TryLoadRealTheme() && _realThemeProvider is { } provider)
        {
            if (!provider.TryGetResource(key, variant, out object? themedValue))
                return false;

            brush = themedValue as IBrush;
            return brush is not null;
        }

        // 路径 2：降级表优先（语义键），确保双变体取值不被同名的 legacy 平铺键覆盖。
        if (TryGetFallbackColor(key, variant, out Color fallbackColor))
        {
            brush = new SolidColorBrush(fallbackColor);
            return true;
        }

        // 兜底：非语义键仍回落到应用资源（例如其它测试自定义键）。
        if (application.TryGetResource(key, variant, out object? value))
        {
            brush = value as IBrush;
            return brush is not null;
        }

        return false;
    }

    /// <summary>在指定变体下按语义键解析纯色；解析失败或非纯色画刷返回 false。</summary>
    public static bool TryGetColor(string key, ThemeVariant variant, out Color color)
    {
        color = default;
        if (!TryGetBrush(key, variant, out IBrush? brush))
            return false;

        if (brush is ISolidColorBrush solid)
        {
            color = solid.Color;
            return true;
        }

        return false;
    }

    private static bool TryGetFallbackColor(string key, ThemeVariant variant, out Color color)
    {
        color = default;
        if (!FallbackSemanticColors.TryGetValue(key, out (string Light, string Dark) pair))
            return false;

        string hex = variant == ThemeVariant.Dark ? pair.Dark : pair.Light;
        color = Color.Parse(hex);
        return true;
    }
}
