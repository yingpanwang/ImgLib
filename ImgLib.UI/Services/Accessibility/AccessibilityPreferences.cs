using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Microsoft.Win32;

namespace ImgLib.UI.Services.Accessibility;

/// <summary>
/// 可访问性外观偏好抽象（内部可见，不扩张产品公共 API）。
/// 只暴露三个布尔开关与一个变更事件，不侵入 ViewModel；由应用启动期装配并驱动资源降级。
/// 依据：spec §5.8.3 / §5.8.4 / §7.7；design §2.2.7。
/// </summary>
internal interface IAccessibilityPreferences
{
    /// <summary>系统“减少动态效果”是否开启（开启时动效应降级为即时/淡入）。</summary>
    bool ReduceMotion { get; }

    /// <summary>系统“减少透明度”是否开启（开启时材质层应回退为不透明）。</summary>
    bool ReduceTransparency { get; }

    /// <summary>系统“提高对比度”是否开启（预留：可切换到高对比度字典）。</summary>
    bool HighContrast { get; }

    /// <summary>任一偏好发生变化的通知；订阅方据此重新下发降级资源。</summary>
    event EventHandler? PreferencesChanged;

    /// <summary>重新读取平台设置并在变化时触发 <see cref="PreferencesChanged"/>。</summary>
    void Refresh();
}

/// <summary>
/// 平台默认实现：启动期读取系统设置；Windows 走 SystemParametersInfo/注册表，macOS 平台 API 读不到时按“未开启”。
/// 读取失败一律回退为“未开启”，保证不因单平台 API 使另一平台退化（spec §4.5.1）。
/// </summary>
internal sealed class PlatformAccessibilityPreferences : IAccessibilityPreferences
{
    private bool _reduceMotion;
    private bool _reduceTransparency;
    private bool _highContrast;

    /// <summary>生产用构造：由 <see cref="CreateDefault"/> 读取平台设置后填充。</summary>
    public PlatformAccessibilityPreferences()
    {
    }

    /// <summary>测试/显式构造：直接给定三开关取值，便于断言降级分支。</summary>
    internal PlatformAccessibilityPreferences(bool reduceMotion, bool reduceTransparency, bool highContrast)
    {
        _reduceMotion = reduceMotion;
        _reduceTransparency = reduceTransparency;
        _highContrast = highContrast;
    }

    public bool ReduceMotion => _reduceMotion;

    public bool ReduceTransparency => _reduceTransparency;

    public bool HighContrast => _highContrast;

    public event EventHandler? PreferencesChanged;

    /// <summary>创建默认实例并立即读取一次平台设置。</summary>
    public static PlatformAccessibilityPreferences CreateDefault()
    {
        var preferences = new PlatformAccessibilityPreferences();
        preferences.Refresh();
        return preferences;
    }

    public void Refresh()
    {
        bool reduceMotion = false;
        bool reduceTransparency = false;
        bool highContrast = false;

        if (OperatingSystem.IsWindows())
        {
            // Windows：动画开关取自 SystemParametersInfo；高对比度取自 SPI_GETHIGHCONTRAST；
            // 透明效果在“设置→个性化→颜色”中以注册表 EnableTransparency 体现（0 视为减少透明）。
            reduceMotion = WindowsAccessibilityReader.GetReduceMotion();
            reduceTransparency = WindowsAccessibilityReader.GetReduceTransparency();
            highContrast = WindowsAccessibilityReader.GetHighContrast();
        }
        else if (OperatingSystem.IsMacOS())
        {
            // macOS 对应 API（NSWorkspace.accessibilityDisplayShouldReduceMotion 等）需真机接入与验证，
            // 当前读不到时统一按“未开启”处理（design §2.2.7 已标注为需实现期验证的局限）。
            reduceMotion = false;
            reduceTransparency = false;
            highContrast = false;
        }

        bool changed = reduceMotion != _reduceMotion
            || reduceTransparency != _reduceTransparency
            || highContrast != _highContrast;

        _reduceMotion = reduceMotion;
        _reduceTransparency = reduceTransparency;
        _highContrast = highContrast;

        if (changed)
        {
            PreferencesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Windows 平台读取实现；所有 P/Invoke 与注册表访问均捕获异常并回退“未开启”。</summary>
    private static class WindowsAccessibilityReader
    {
        private const uint SpiGetClientAreaAnimation = 0x1042;
        private const uint SpiGetHighContrast = 0x0042;
        private const uint HcfHighContrastOn = 0x00000001;

        [StructLayout(LayoutKind.Sequential)]
        private struct HighContrast
        {
            public uint Size;
            public uint Flags;
            public IntPtr DefaultScheme;
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SystemParametersInfo(uint action, uint param, ref bool value, uint winIni);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SystemParametersInfo(uint action, uint param, ref HighContrast value, uint winIni);

        public static bool GetReduceMotion()
        {
            try
            {
                bool animationsEnabled = true;
                if (SystemParametersInfo(SpiGetClientAreaAnimation, 0, ref animationsEnabled, 0))
                {
                    // 系统“在 Windows 中显示动画”关闭 → 视为 Reduce Motion 开启。
                    return !animationsEnabled;
                }
            }
            catch
            {
                // 读取失败按“未开启”，不阻塞启动。
            }

            return false;
        }

        public static bool GetHighContrast()
        {
            try
            {
                var contrast = new HighContrast { Size = (uint)Marshal.SizeOf<HighContrast>() };
                if (SystemParametersInfo(SpiGetHighContrast, contrast.Size, ref contrast, 0))
                {
                    return (contrast.Flags & HcfHighContrastOn) != 0;
                }
            }
            catch
            {
            }

            return false;
        }

        public static bool GetReduceTransparency()
        {
            // 注册表仅在 Windows 可用；显式平台守卫既保证跨平台安全，也满足平台兼容性分析器要求。
            if (!OperatingSystem.IsWindows())
            {
                return false;
            }

            try
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                if (key?.GetValue("EnableTransparency") is int value)
                {
                    // EnableTransparency=0 → 用户关闭透明效果 → 视为 Reduce Transparency 开启。
                    return value == 0;
                }
            }
            catch
            {
            }

            return false;
        }
    }
}

/// <summary>
/// 把可访问性偏好翻译为 <see cref="Application.Resources"/> 上的降级资源覆写，视图无需感知即可生效：
/// · Reduce Motion：把 <c>MotionFast/Base/Slow</c> 置为 <see cref="TimeSpan.Zero"/>（仅保留即时/淡入）。
/// · Reduce Transparency：把 <c>MaterialFunctional/MaterialOverlay</c> 覆写为不透明 <c>SurfaceOverlayBrush</c>。
/// · High Contrast：高对比时把亚克力表面降级为不透明并增强边框（见 <see cref="ApplyAcrylicDegradation"/>）。
/// 说明：以顶层 key 覆写合并字典中的默认令牌，禁用时移除覆写即可回落到 Metrics/AcrylicTokens 默认值。
/// </summary>
internal static class AccessibilityResourceApplicator
{
    private static readonly TimeSpan MotionFastDefault = TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan MotionBaseDefault = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan MotionSlowDefault = TimeSpan.FromMilliseconds(300);

    // 亚克力表面三档的默认键与对应“不透明回退”键（降级时一一覆写）。
    private static readonly string[] AcrylicSurfaceKeys =
    {
        "AcrylicSurfaceStrongBrush", "AcrylicSurfaceMediumBrush", "AcrylicSurfaceWeakBrush"
    };

    private static readonly string[] AcrylicOpaqueKeys =
    {
        "AcrylicSurfaceStrongOpaqueBrush", "AcrylicSurfaceMediumOpaqueBrush", "AcrylicSurfaceWeakOpaqueBrush"
    };

    /// <summary>按偏好一次性下发全部降级资源。</summary>
    internal static void Apply(IAccessibilityPreferences preferences, IResourceDictionary? resources, ThemeVariant? theme = null)
    {
        if (resources is null)
        {
            return;
        }

        ApplyReduceMotion(resources, preferences.ReduceMotion);
        ApplyReduceTransparency(resources, preferences.ReduceTransparency, theme);
        // 亚克力降级挂接到同一入口，避免“首帧闪透明”，并保证新旧材质键同源覆写（design §2.4.7 / §2.4.8）。
        ApplyAcrylicDegradation(resources, preferences.ReduceTransparency, preferences.HighContrast, theme);
    }

    /// <summary>Reduce Motion：开启时动效时长归零；关闭时恢复到 Metrics 默认时长。</summary>
    internal static void ApplyReduceMotion(IResourceDictionary resources, bool reduceMotion)
    {
        resources["MotionFast"] = reduceMotion ? TimeSpan.Zero : MotionFastDefault;
        resources["MotionBase"] = reduceMotion ? TimeSpan.Zero : MotionBaseDefault;
        resources["MotionSlow"] = reduceMotion ? TimeSpan.Zero : MotionSlowDefault;
    }

    /// <summary>Reduce Transparency：开启时材质回退不透明；关闭时移除覆写，回落到 Metrics 半透明默认值。</summary>
    internal static void ApplyReduceTransparency(IResourceDictionary resources, bool reduceTransparency, ThemeVariant? theme = null)
    {
        if (!reduceTransparency)
        {
            // 移除顶层覆写；合并字典中的 MaterialFunctional/MaterialOverlay 默认值重新生效。
            resources.Remove("MaterialFunctional");
            resources.Remove("MaterialOverlay");
            return;
        }

        IBrush opaque = ResolveSurfaceOverlay(resources, theme);
        resources["MaterialFunctional"] = opaque;
        resources["MaterialOverlay"] = opaque;
    }

    /// <summary>
    /// 亚克力降级：Reduce Transparency 或 High Contrast 为真时，把三档 <c>AcrylicSurface*Brush</c> 与
    /// <c>AcrylicTintBrush</c> 顶层覆写为对应的不透明回退（*OpaqueBrush / SurfaceOverlay）；
    /// High Contrast 额外把 <c>AcrylicBorderHighlightBrush</c> 覆写为 <c>BorderStrongBrush</c> 增强边界。
    /// 关闭时移除覆写，回落到 AcrylicTokens 默认半透明值（design §2.4.7 / §2.4.8；spec §5.5.2–5.5.4）。
    /// <para>
    /// 新旧同源：与 <see cref="ApplyReduceTransparency"/> 一样走“顶层覆写、关闭即 Remove”，
    /// 保证旧视图（Material*）与新视图（AcrylicSurface*）在 Reduce Transparency 下同时不透明，避免观感不一致。
    /// macOS 三项偏好恒 false（本类不涉及平台读取），故 macOS 以 Blur→None / 不透明回退为主。
    /// </para>
    /// </summary>
    internal static void ApplyAcrylicDegradation(
        IResourceDictionary resources, bool reduceTransparency, bool highContrast, ThemeVariant? theme = null)
    {
        if (resources is null)
        {
            return;
        }

        bool degrade = reduceTransparency || highContrast;

        if (!degrade)
        {
            // 移除顶层覆写：合并字典中的 AcrylicTokens 半透明默认值重新生效。
            foreach (string key in AcrylicSurfaceKeys)
            {
                resources.Remove(key);
            }

            resources.Remove("AcrylicTintBrush");
            resources.Remove("AcrylicBorderHighlightBrush");
            return;
        }

        // 三档表面统一覆写为对应的不透明回退画刷。
        for (int i = 0; i < AcrylicSurfaceKeys.Length; i++)
        {
            resources[AcrylicSurfaceKeys[i]] = ResolveBrush(resources, AcrylicOpaqueKeys[i], theme);
        }

        // tint 同步覆写为不透明 SurfaceOverlay（避免残留半透明 tint 造成“旧视图透明”观感）。
        resources["AcrylicTintBrush"] = ResolveBrush(resources, "SurfaceOverlayBrush", theme);

        // 高对比：增强 1px hairline 边界为 BorderStrong；Reduce Transparency 单独开启时恢复默认高光。
        if (highContrast)
        {
            resources["AcrylicBorderHighlightBrush"] = ResolveBrush(resources, "BorderStrongBrush", theme);
        }
        else
        {
            resources.Remove("AcrylicBorderHighlightBrush");
        }
    }

    /// <summary>按资源键与主题解析画刷；失败回退为不透明白（保证可读底线）。</summary>
    private static IBrush ResolveBrush(IResourceDictionary resources, string key, ThemeVariant? theme)
    {
        if (resources.TryGetResource(key, theme, out object? value) && value is IBrush brush)
        {
            return brush;
        }

        return new SolidColorBrush(Colors.White);
    }

    private static IBrush ResolveSurfaceOverlay(IResourceDictionary resources, ThemeVariant? theme)
    {
        if (resources.TryGetResource("SurfaceOverlayBrush", theme, out object? value) && value is IBrush brush)
        {
            return brush;
        }

        // 极端情况下语义令牌尚未就绪：回退为不透明白，仍满足“可读”的底线。
        return new SolidColorBrush(Colors.White);
    }
}
