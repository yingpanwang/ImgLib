using System.Collections.Generic;
using Avalonia.Controls;
using ImgLib.UI.Services.Acrylic;
using Xunit;

namespace ImgLib.UI.Tests.Acrylic;

/// <summary>
/// 亚克力降级状态机表驱动测试（tasks.md 4.9；spec §5.5.1–5.5.6 / AC6；design §2.4.7）。
/// 纯逻辑，无 GPU 依赖；覆盖能力/级别/偏好/全屏/软件渲染/特性开关的全组合关键分支。
/// 说明：AcrylicSignals 等为 internal 服务类型，通过 InternalsVisibleTo 可见；
/// 为避免公共测试方法签名暴露 internal 类型（CS0051），MemberData 统一以 object[] 传递、以 int 表达枚举。
/// </summary>
public sealed class AcrylicStateResolverTests
{
    private readonly AcrylicStateResolver _resolver = new();

    /// <summary>基础信号：能力未知、无透明级别、窗口级关闭、无降级信号、特性开启。</summary>
    private static AcrylicSignals Baseline() => new(
        BackdropCapability: BackdropCapability.Unknown,
        ActualTransparencyLevel: WindowTransparencyLevel.None,
        WindowLevelEnabled: false,
        ReduceTransparency: false,
        HighContrast: false,
        IsFullScreen: false,
        SoftwareRendering: false,
        FeatureEnabled: true);

    public static IEnumerable<object[]> Cases()
    {
        // 参数顺序：场景名、signals、期望 SurfaceMode(int)、期望 WindowMode(int)。
        yield return Row("unknown-baseline", Baseline(), AcrylicSurfaceMode.TintSimulated, AcrylicWindowMode.Off);

        yield return Row("known-supported",
            Baseline() with { BackdropCapability = BackdropCapability.KnownSupported },
            AcrylicSurfaceMode.RealBackdrop, AcrylicWindowMode.Off);

        yield return Row("known-unsupported",
            Baseline() with { BackdropCapability = BackdropCapability.KnownUnsupported },
            AcrylicSurfaceMode.Opaque, AcrylicWindowMode.Off);

        yield return Row("reduce-transparency", Baseline() with { ReduceTransparency = true },
            AcrylicSurfaceMode.Opaque, AcrylicWindowMode.Off);
        yield return Row("high-contrast", Baseline() with { HighContrast = true },
            AcrylicSurfaceMode.Opaque, AcrylicWindowMode.Off);
        yield return Row("fullscreen", Baseline() with { IsFullScreen = true },
            AcrylicSurfaceMode.Opaque, AcrylicWindowMode.Off);
        yield return Row("software-rendering", Baseline() with { SoftwareRendering = true },
            AcrylicSurfaceMode.Opaque, AcrylicWindowMode.Off);
        yield return Row("feature-disabled", Baseline() with { FeatureEnabled = false },
            AcrylicSurfaceMode.Opaque, AcrylicWindowMode.Off);

        yield return Row("supported-but-reduce",
            Baseline() with { BackdropCapability = BackdropCapability.KnownSupported, ReduceTransparency = true },
            AcrylicSurfaceMode.Opaque, AcrylicWindowMode.Off);

        yield return Row("window-mica",
            Baseline() with { WindowLevelEnabled = true, ActualTransparencyLevel = WindowTransparencyLevel.Mica },
            AcrylicSurfaceMode.TintSimulated, AcrylicWindowMode.RealWindowBackdrop);
        yield return Row("window-acrylicblur",
            Baseline() with { WindowLevelEnabled = true, ActualTransparencyLevel = WindowTransparencyLevel.AcrylicBlur },
            AcrylicSurfaceMode.TintSimulated, AcrylicWindowMode.RealWindowBackdrop);
        yield return Row("window-blur",
            Baseline() with { WindowLevelEnabled = true, ActualTransparencyLevel = WindowTransparencyLevel.Blur },
            AcrylicSurfaceMode.TintSimulated, AcrylicWindowMode.RealWindowBackdrop);
        yield return Row("window-none-fallback",
            Baseline() with { WindowLevelEnabled = true, ActualTransparencyLevel = WindowTransparencyLevel.None },
            AcrylicSurfaceMode.TintSimulated, AcrylicWindowMode.OpaqueFallback);
        yield return Row("window-transparent-fallback",
            Baseline() with { WindowLevelEnabled = true, ActualTransparencyLevel = WindowTransparencyLevel.Transparent },
            AcrylicSurfaceMode.TintSimulated, AcrylicWindowMode.OpaqueFallback);

        yield return Row("window-fullscreen-fallback",
            Baseline() with { WindowLevelEnabled = true, ActualTransparencyLevel = WindowTransparencyLevel.Mica, IsFullScreen = true },
            AcrylicSurfaceMode.Opaque, AcrylicWindowMode.OpaqueFallback);
        yield return Row("window-reduce-fallback",
            Baseline() with { WindowLevelEnabled = true, ActualTransparencyLevel = WindowTransparencyLevel.Mica, ReduceTransparency = true },
            AcrylicSurfaceMode.Opaque, AcrylicWindowMode.OpaqueFallback);
        yield return Row("window-unsupported-fallback",
            Baseline() with { WindowLevelEnabled = true, ActualTransparencyLevel = WindowTransparencyLevel.Mica, BackdropCapability = BackdropCapability.KnownUnsupported },
            AcrylicSurfaceMode.Opaque, AcrylicWindowMode.OpaqueFallback);
    }

    private static object[] Row(string scenario, AcrylicSignals signals, AcrylicSurfaceMode surface, AcrylicWindowMode window)
        => new object[] { scenario, signals, (int)surface, (int)window };

    [Theory]
    [MemberData(nameof(Cases))]
    public void ResolveMatchesStateDiagram(string scenario, object signalsBoxed, int expectedSurface, int expectedWindow)
    {
        var signals = (AcrylicSignals)signalsBoxed;
        AcrylicRenderState state = _resolver.Resolve(signals);

        Assert.True(expectedSurface == (int)state.SurfaceMode,
            $"[{scenario}] SurfaceMode 期望 {(AcrylicSurfaceMode)expectedSurface}，实际 {state.SurfaceMode}。");
        Assert.True(expectedWindow == (int)state.WindowMode,
            $"[{scenario}] WindowMode 期望 {(AcrylicWindowMode)expectedWindow}，实际 {state.WindowMode}。");
    }

    [Fact]
    public void StrengthIsPreservedAndNotDowngradedByModeChange()
    {
        // 降级只降模式不降语义：即便回退 Opaque，Strength 仍保持 Strong。
        AcrylicSignals degraded = Baseline() with { ReduceTransparency = true };
        AcrylicRenderState strong = _resolver.Resolve(degraded, AcrylicStrength.Strong);

        Assert.Equal(AcrylicStrength.Strong, strong.Strength);
        Assert.Equal(AcrylicSurfaceMode.Opaque, strong.SurfaceMode);

        AcrylicRenderState weak = _resolver.Resolve(
            Baseline() with { BackdropCapability = BackdropCapability.KnownSupported }, AcrylicStrength.Weak);
        Assert.Equal(AcrylicStrength.Weak, weak.Strength);
        Assert.Equal(AcrylicSurfaceMode.RealBackdrop, weak.SurfaceMode);
    }

    [Fact]
    public void DefaultResolveUsesMediumStrength()
    {
        AcrylicRenderState state = _resolver.Resolve(Baseline());
        Assert.Equal(AcrylicStrength.Medium, state.Strength);
    }
}
