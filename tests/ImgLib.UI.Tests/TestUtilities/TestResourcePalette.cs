using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace ImgLib.UI.Tests.TestUtilities;

/// <summary>
/// 为直接实例化产品视图的 Headless 用例准备基础画刷资源。
/// 生产应用由 App.axaml 注入这些键；测试应用不加载 App.axaml，故在此按需补齐，避免 StaticResource 解析失败。
/// 仅补齐缺失键，不覆盖既有资源，因此可在多个用例间安全复用。
/// </summary>
internal static class TestResourcePalette
{
    private static readonly object SyncRoot = new();

    /// <summary>
    /// 兼容旧键补齐：既有 40+ 用例依赖此行为，保持“仅补齐缺失键、不覆盖”的语义不变。
    /// </summary>
    public static void Ensure()
    {
        if (Application.Current is not { } application)
            return;

        // 始终补齐缺失键（在锁内），避免并行或首个用例早于应用就绪时出现漏加。
        lock (SyncRoot)
        {
            IResourceDictionary resources = application.Resources;
            Add(resources, "SidebarBg", "#F7F8FA");
            Add(resources, "ContentBg", "#FFFFFF");
            Add(resources, "PanelBg", "#FAFBFC");
            Add(resources, "AccentBrush", "#4F6BED");
            Add(resources, "AccentHoverBrush", "#3B55D9");
            Add(resources, "AccentPressedBrush", "#2E45B8");
            Add(resources, "TextPrimary", "#1F2937");
            Add(resources, "TextSecondary", "#6B7280");
            Add(resources, "TextTertiary", "#9CA3AF");
            Add(resources, "BorderSubtle", "#E5E7EB");
            Add(resources, "HoverBg", "#EEF0F7");
            Add(resources, "SelectedBg", "#E8ECFB");
            Add(resources, "ThumbPlaceholderBg", "#F0F1F3");
            Add(resources, "InputBg", "#F9FAFB");
            Add(resources, "InputBorder", "#D1D5DB");
        }
    }

    /// <summary>
    /// 按语义键补齐：优先尝试加载真实主题令牌（任务 2.1 产物）；
    /// 若尚未落地，语义键由 <see cref="ThemeTestHost"/> 的内存降级表按 Light/Dark 提供。
    /// 说明：本方法刻意不向应用资源注入“平铺语义键”，以免同名兼容键（如 legacy flat <c>AccentBrush</c>）
    /// 遮蔽主题化取值、导致双变体断言失效；语义键的变体解析统一由 <see cref="ThemeTestHost"/> 负责。
    /// 幂等且并发安全。
    /// </summary>
    public static void EnsureSemanticPalette()
    {
        if (Application.Current is null)
            return;

        // 有真实主题则加载；否则下游读取走降级表（见 ThemeTestHost.TryGetBrush）。
        ThemeTestHost.TryLoadRealTheme();
    }

    private static void Add(IResourceDictionary resources, string key, string colorHex)
    {
        if (!resources.TryGetResource(key, null, out _))
            resources[key] = new SolidColorBrush(Color.Parse(colorHex));
    }
}
