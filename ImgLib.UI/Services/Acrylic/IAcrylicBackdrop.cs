using System;
using Avalonia;
using Avalonia.Controls;

namespace ImgLib.UI.Services.Acrylic;

/// <summary>
/// 亚克力材质强度档位（由表面角色决定，降级时只降模式不降语义）。
/// 对应 design §2.4.6 的强/中/弱三档；weak 不施加真实 Backdrop。
/// </summary>
internal enum AcrylicStrength
{
    /// <summary>弱档：仅轻量半透明 tint，不施加真实模糊（如列表背景层）。</summary>
    Weak = 0,

    /// <summary>中档：真实 Backdrop + 中等模糊（如菜单栏/工具栏/侧边栏）。</summary>
    Medium = 1,

    /// <summary>强档：真实 Backdrop + 强模糊（如 Toast/进度卡/对话框工具区）。</summary>
    Strong = 2
}

/// <summary>
/// Backdrop 快照缓存策略（映射 Avalonia.Media.BackdropEffectCache）。
/// 静态面用 Retained（缓存快照省算力），滚动上方浮层用 Volatile（每帧重读）。
/// </summary>
internal enum AcrylicBackdropPolicy
{
    /// <summary>缓存快照，适合静态侧边栏/工具栏。</summary>
    Retained = 0,

    /// <summary>每帧重读，适合滚动上方浮层。</summary>
    Volatile = 1
}

/// <summary>
/// 平台 Backdrop 能力探测结果。公共 API 未暴露控件级 SupportsBackdrop 查询，
/// 故 Unknown 表示“按尝试后视觉验证处理”，由上层结合真机复核决定是否加入不支持表。
/// </summary>
internal enum BackdropCapability
{
    /// <summary>无法预判，需尝试施加并由视觉验证。</summary>
    Unknown = 0,

    /// <summary>已知支持（例如经真机确认的平台）。</summary>
    KnownSupported = 1,

    /// <summary>已知不支持（Headless/设计器/明确禁用的后端）。</summary>
    KnownUnsupported = 2
}

/// <summary>
/// Backdrop 施加结果。Applied=false 时 target 应保持透明/无效果，由上层改用 tint 回退，
/// 绝不让 UI 崩溃（spec §4.2.2）。
/// </summary>
internal readonly record struct BackdropApplyResult(bool Applied, string? Reason)
{
    /// <summary>施加成功。</summary>
    public static BackdropApplyResult Success() => new(true, null);

    /// <summary>施加失败/未施加，附带可读原因（用于诊断日志，不抛异常）。</summary>
    public static BackdropApplyResult NotApplied(string reason) => new(false, reason);
}

/// <summary>
/// 控件级真实背景模糊抽象（隔离尚未完全确认的 Visual.BackdropEffect 行为）。
/// 实现须保证：任何失败都被捕获并返回 Applied=false，不抛异常。
/// </summary>
internal interface IAcrylicBackdrop
{
    /// <summary>
    /// 探测给定 TopLevel 的 Backdrop 能力。返回 Unknown 表示“尝试后视觉验证”。
    /// </summary>
    BackdropCapability Probe(TopLevel topLevel);

    /// <summary>
    /// 对目标视觉施加真实 Backdrop 模糊。pre: target 已加载到可视树；strength/policy 来自令牌。
    /// post: Applied=true 时 target.BackdropEffect 已设为对应 BlurEffect；
    ///       Applied=false 时保证 target 无效果（由上层改用 tint 回退）。
    /// </summary>
    BackdropApplyResult TryApply(Visual target, AcrylicStrength strength, AcrylicBackdropPolicy policy);

    /// <summary>清除目标视觉上的 Backdrop 效果（降级/关闭时调用），保证回落纯 tint。</summary>
    void Clear(Visual target);
}
