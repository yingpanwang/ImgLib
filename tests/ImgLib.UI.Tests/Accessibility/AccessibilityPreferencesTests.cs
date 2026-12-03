using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using ImgLib.UI.Services.Accessibility;

namespace ImgLib.UI.Tests.Accessibility;

/// <summary>
/// 可访问性偏好降级行为测试（tasks.md 2.6；spec §5.8.3 / §5.8.4 / §7.7；design §2.2.7）。
/// 覆盖：Reduce Motion 将动效时长归零；Reduce Transparency 将材质覆写为不透明 SurfaceOverlayBrush；
/// 关闭后回落默认；以及偏好驱动的整合下发。均为纯资源逻辑，Headless 下确定性可测。
/// </summary>
public sealed class AccessibilityPreferencesTests
{
    [AvaloniaFact]
    public void ReduceMotionSetsMotionTokensToZero()
    {
        var resources = new ResourceDictionary();

        AccessibilityResourceApplicator.ApplyReduceMotion(resources, reduceMotion: true);

        Assert.Equal(TimeSpan.Zero, (TimeSpan)resources["MotionFast"]!);
        Assert.Equal(TimeSpan.Zero, (TimeSpan)resources["MotionBase"]!);
        Assert.Equal(TimeSpan.Zero, (TimeSpan)resources["MotionSlow"]!);

        // 关闭后应恢复到 Metrics 默认时长，回落到非降级状态。
        AccessibilityResourceApplicator.ApplyReduceMotion(resources, reduceMotion: false);
        Assert.Equal(TimeSpan.FromMilliseconds(120), (TimeSpan)resources["MotionFast"]!);
        Assert.Equal(TimeSpan.FromMilliseconds(200), (TimeSpan)resources["MotionBase"]!);
        Assert.Equal(TimeSpan.FromMilliseconds(300), (TimeSpan)resources["MotionSlow"]!);
    }

    [AvaloniaFact]
    public void ReduceTransparencyOverridesMaterialsWithOpaqueSurface()
    {
        var resources = new ResourceDictionary();
        var opaqueSurface = new SolidColorBrush(Colors.White);
        resources["SurfaceOverlayBrush"] = opaqueSurface;

        AccessibilityResourceApplicator.ApplyReduceTransparency(resources, reduceTransparency: true, ThemeVariant.Light);

        // 材质层被覆写为与 SurfaceOverlayBrush 同实例的不透明画刷。
        Assert.Same(opaqueSurface, resources["MaterialFunctional"]);
        Assert.Same(opaqueSurface, resources["MaterialOverlay"]);

        // 关闭后移除覆写，回落到合并字典默认的半透明材质。
        AccessibilityResourceApplicator.ApplyReduceTransparency(resources, reduceTransparency: false, ThemeVariant.Light);
        Assert.False(resources.ContainsKey("MaterialFunctional"));
        Assert.False(resources.ContainsKey("MaterialOverlay"));
    }

    [AvaloniaFact]
    public void ApplyDrivesBothDegradationsFromPreferences()
    {
        var preferences = new StubPreferences(reduceMotion: true, reduceTransparency: true, highContrast: false);
        var resources = new ResourceDictionary();
        resources["SurfaceOverlayBrush"] = new SolidColorBrush(Colors.White);

        AccessibilityResourceApplicator.Apply(preferences, resources, ThemeVariant.Light);

        Assert.Equal(TimeSpan.Zero, (TimeSpan)resources["MotionBase"]!);
        Assert.NotNull(resources["MaterialOverlay"]);
        Assert.False(preferences.HighContrast);
    }

    [AvaloniaFact]
    public void DefaultPreferencesExposeBooleansAndDoNotThrow()
    {
        // 读取平台设置不应抛异常；读不到按“未开启”。
        var preferences = PlatformAccessibilityPreferences.CreateDefault();

        Assert.False(preferences.HighContrast && !preferences.HighContrast); // 仅确保可读取布尔值
        Assert.IsType<bool>(preferences.ReduceMotion);
        Assert.IsType<bool>(preferences.ReduceTransparency);
    }

    /// <summary>测试替身：显式给定三开关，避免依赖宿主平台的真实设置。</summary>
    private sealed class StubPreferences : IAccessibilityPreferences
    {
        public StubPreferences(bool reduceMotion, bool reduceTransparency, bool highContrast)
        {
            ReduceMotion = reduceMotion;
            ReduceTransparency = reduceTransparency;
            HighContrast = highContrast;
        }

        public bool ReduceMotion { get; }

        public bool ReduceTransparency { get; }

        public bool HighContrast { get; }

        public event EventHandler? PreferencesChanged
        {
            add { }
            remove { }
        }

        public void Refresh()
        {
        }
    }
}
