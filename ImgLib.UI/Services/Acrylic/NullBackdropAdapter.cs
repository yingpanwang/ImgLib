using Avalonia;
using Avalonia.Controls;

namespace ImgLib.UI.Services.Acrylic;

/// <summary>
/// 空 Backdrop 适配器：Headless / 设计器 / 亚克力特性关闭时使用，不触碰 GPU。
/// <para>
/// 恒不施加真实模糊（返回 <see cref="BackdropApplyResult.NotApplied"/>），由上层改用 tint 回退；
/// 用于保证测试与 AOT / 无 GPU 环境稳定、可预测（design §2.4.4.C）。
/// </para>
/// </summary>
internal sealed class NullBackdropAdapter : IAcrylicBackdrop
{
    public BackdropCapability Probe(TopLevel topLevel) => BackdropCapability.KnownUnsupported;

    public BackdropApplyResult TryApply(Visual target, AcrylicStrength strength, AcrylicBackdropPolicy policy)
        => BackdropApplyResult.NotApplied("Null 适配器：不施加真实 Backdrop");

    public void Clear(Visual target)
    {
        // 空实现：Null 适配器从不设置效果，无需清理；仍防御性置空以保持契约一致。
        if (target is not null)
        {
            target.BackdropEffect = null;
        }
    }
}
