using Avalonia.Controls;

namespace ImgLib.UI.Services.Acrylic;

/// <summary>
/// 亚克力降级状态机实现（对应 design §2.4.7 状态图）。
/// <para>
/// 保守降级原则（按优先级，越靠前越保守）：
/// 1) 特性关闭 → 表面 Opaque、窗口 Off；
/// 2) Reduce Transparency / High Contrast → 表面 Opaque；
/// 3) 全屏 → 表面 Opaque（专注 + 省电，OQ-8）；
/// 4) 软件渲染 → 表面 Opaque（避免掉帧/异常）；
/// 5) Backdrop 已知不支持 → 表面 Opaque；
/// 6) Backdrop 已知支持 → 表面 RealBackdrop；
/// 7) 能力未知 → 表面 TintSimulated（尝试后视觉验证，先保守）。
/// 窗口模式独立判定：未开启 → Off；开启且遇降级信号 → OpaqueFallback；
/// 开启且实际达成 Blur/AcrylicBlur/Mica → RealWindowBackdrop；否则 OpaqueFallback。
/// </para>
/// </summary>
internal sealed class AcrylicStateResolver : IAcrylicStateResolver
{
    public AcrylicRenderState Resolve(AcrylicSignals signals) => Resolve(signals, AcrylicStrength.Medium);

    public AcrylicRenderState Resolve(AcrylicSignals signals, AcrylicStrength strength)
    {
        AcrylicSurfaceMode surfaceMode = ResolveSurfaceMode(signals);
        AcrylicWindowMode windowMode = ResolveWindowMode(signals);
        return new AcrylicRenderState(surfaceMode, windowMode, strength);
    }

    /// <summary>解析表面模式（保守降级）。</summary>
    internal static AcrylicSurfaceMode ResolveSurfaceMode(AcrylicSignals s)
    {
        // 1) 特性关闭：全部回退不透明（运行期一键回退）。
        if (!s.FeatureEnabled)
        {
            return AcrylicSurfaceMode.Opaque;
        }

        // 2-5) 任一“必须不透明”的信号 → Opaque（保守降级）。
        if (s.ReduceTransparency || s.HighContrast || s.IsFullScreen || s.SoftwareRendering)
        {
            return AcrylicSurfaceMode.Opaque;
        }

        if (s.BackdropCapability == BackdropCapability.KnownUnsupported)
        {
            return AcrylicSurfaceMode.Opaque;
        }

        // 6) 已知支持 → 真实 Backdrop。
        if (s.BackdropCapability == BackdropCapability.KnownSupported)
        {
            return AcrylicSurfaceMode.RealBackdrop;
        }

        // 7) 能力未知 → tint 模拟（尝试后视觉验证）。
        return AcrylicSurfaceMode.TintSimulated;
    }

    /// <summary>解析窗口模式（默认关闭；开启按实际达成级别判定）。</summary>
    internal static AcrylicWindowMode ResolveWindowMode(AcrylicSignals s)
    {
        // 默认关闭：不设置 TransparencyLevelHint，保持系统标题栏 + SurfaceBase 实底。
        if (!s.WindowLevelEnabled)
        {
            return AcrylicWindowMode.Off;
        }

        // 开启但遇降级信号（含特性关闭）→ 不透明回退。
        if (!s.FeatureEnabled || s.ReduceTransparency || s.HighContrast || s.IsFullScreen || s.SoftwareRendering)
        {
            return AcrylicWindowMode.OpaqueFallback;
        }

        if (s.BackdropCapability == BackdropCapability.KnownUnsupported)
        {
            return AcrylicWindowMode.OpaqueFallback;
        }

        // 实际达成的透明级别决定是否真实窗口级背景（Transparent/None 视为未达成模糊）。
        // 说明：WindowTransparencyLevel 为类而非枚举，故用值相等比较（Equals）而非 switch 常量。
        WindowTransparencyLevel level = s.ActualTransparencyLevel;
        if (level.Equals(WindowTransparencyLevel.Blur)
            || level.Equals(WindowTransparencyLevel.AcrylicBlur)
            || level.Equals(WindowTransparencyLevel.Mica))
        {
            return AcrylicWindowMode.RealWindowBackdrop;
        }

        return AcrylicWindowMode.OpaqueFallback;
    }
}
