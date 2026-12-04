using Avalonia.Controls;

namespace ImgLib.UI.Services.Acrylic;

/// <summary>
/// 表面渲染模式：真实 Backdrop → tint 模拟 → 不透明（保守降级方向，design §2.4.7）。
/// </summary>
internal enum AcrylicSurfaceMode
{
    /// <summary>真实控件级模糊（Backdrop 可用且无降级信号）。</summary>
    RealBackdrop = 0,

    /// <summary>tint + hairline 模拟（能力未知/未确认时保守默认）。</summary>
    TintSimulated = 1,

    /// <summary>不透明回退（Reduce Transparency/高对比/全屏/能力不支持等）。</summary>
    Opaque = 2
}

/// <summary>
/// 窗口级渲染模式：默认关闭 → 真实窗口级 Backdrop → 不透明回退（design §2.4.4.B）。
/// </summary>
internal enum AcrylicWindowMode
{
    /// <summary>窗口级关闭（默认，不设置 TransparencyLevelHint）。</summary>
    Off = 0,

    /// <summary>窗口级真实背景（Mica/AcrylicBlur/Blur 实际达成）。</summary>
    RealWindowBackdrop = 1,

    /// <summary>窗口级请求但只能不透明回退。</summary>
    OpaqueFallback = 2
}

/// <summary>
/// 解析器输入信号集合（纯数据，无副作用）。任一信号异常按“降级保守”处理。
/// </summary>
internal readonly record struct AcrylicSignals(
    BackdropCapability BackdropCapability,
    WindowTransparencyLevel ActualTransparencyLevel,
    bool WindowLevelEnabled,
    bool ReduceTransparency,
    bool HighContrast,
    bool IsFullScreen,
    bool SoftwareRendering,
    bool FeatureEnabled);

/// <summary>
/// 解析器输出状态：表面模式 + 窗口模式 + 强度（强度由表面角色决定，降级只降模式不降语义）。
/// </summary>
internal readonly record struct AcrylicRenderState(
    AcrylicSurfaceMode SurfaceMode,
    AcrylicWindowMode WindowMode,
    AcrylicStrength Strength);

/// <summary>
/// 亚克力降级状态解析器（纯逻辑、无副作用、可 Headless 表驱动单测）。
/// </summary>
internal interface IAcrylicStateResolver
{
    /// <summary>按信号解析渲染状态（强度默认 Medium）。</summary>
    AcrylicRenderState Resolve(AcrylicSignals signals);

    /// <summary>按信号与表面角色强度解析渲染状态。</summary>
    AcrylicRenderState Resolve(AcrylicSignals signals, AcrylicStrength strength);
}
