using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ImgLib.UI.Tests.TestUtilities;

/// <summary>
/// 为直接实例化产品视图的 Headless 用例准备基础画刷资源。
/// 生产应用由 App.axaml 注入这些键；测试应用不加载 App.axaml，故在此按需补齐，避免 StaticResource 解析失败。
/// 仅补齐缺失键，不覆盖既有资源，因此可在多个用例间安全复用。
/// </summary>
internal static class TestResourcePalette
{
    private static readonly object SyncRoot = new();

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

    private static void Add(IResourceDictionary resources, string key, string colorHex)
    {
        if (!resources.TryGetResource(key, null, out _))
            resources[key] = new SolidColorBrush(Color.Parse(colorHex));
    }
}
