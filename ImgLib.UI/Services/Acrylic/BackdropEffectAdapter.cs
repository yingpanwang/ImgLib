using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace ImgLib.UI.Services.Acrylic;

/// <summary>
/// 真实 Backdrop 适配器：直接设置 <see cref="Visual.BackdropEffect"/> 为 <see cref="BlurEffect"/>。
/// <para>
/// 关键约束（design §2.4.4.C）：不依赖反射、不加载外部资源，编译期类型引用，AOT 友好。
/// 半径取自令牌语义（强 24 / 中 12 / 弱 0=不施加），与本类构造参数一致。
/// 任何异常都被捕获并返回 <see cref="BackdropApplyResult.NotApplied"/>，绝不抛出（spec §4.2.2）。
/// </para>
/// </summary>
internal sealed class BackdropEffectAdapter : IAcrylicBackdrop
{
    /// <summary>强档模糊半径（px），与 AcrylicBlurRadiusStrong 令牌一致。</summary>
    public const double StrongRadius = 24;

    /// <summary>中档模糊半径（px），与 AcrylicBlurRadiusWeak 令牌一致（中档更克制）。</summary>
    public const double MediumRadius = 12;

    public BackdropCapability Probe(TopLevel topLevel)
    {
        // Headless / 设计器无真实 DWM/WindowServer，明确不支持真实模糊，直接判定不支持。
        if (IsHeadless(topLevel))
        {
            return BackdropCapability.KnownUnsupported;
        }

        // 其余平台按“尝试后视觉验证”处理（公共 API 无控件级查询）。
        return BackdropCapability.Unknown;
    }

    public BackdropApplyResult TryApply(Visual target, AcrylicStrength strength, AcrylicBackdropPolicy policy)
    {
        if (target is null)
        {
            return BackdropApplyResult.NotApplied("target 为空");
        }

        // 弱档不施加真实 Backdrop（仅轻量半透明 tint）。
        if (strength == AcrylicStrength.Weak)
        {
            Clear(target);
            return BackdropApplyResult.NotApplied("弱档不施加真实 Backdrop");
        }

        try
        {
            double radius = strength == AcrylicStrength.Strong ? StrongRadius : MediumRadius;

            // 顺序：先设辅助属性再设效果，避免中间态影响渲染。
            target.BackdropEffectBoundsSource = BackdropEffectBoundsSource.Layout;
            target.BackdropEffectCache = policy == AcrylicBackdropPolicy.Volatile
                ? BackdropEffectCache.Parse("Volatile")
                : BackdropEffectCache.Parse("Retained");

            // 直接以对象形式设置 BlurEffect（编译期类型引用，AOT 安全，可在运行期调半径）。
            target.BackdropEffect = new BlurEffect { Radius = radius };
            return BackdropApplyResult.Success();
        }
        catch (Exception ex)
        {
            // 失败时确保无残留效果，交由上层 tint 回退。
            try
            {
                target.BackdropEffect = null;
            }
            catch
            {
                // 清理亦失败时忽略，避免二次异常。
            }

            Debug.WriteLine($"[Acrylic] BackdropEffectAdapter 施加失败: {ex.GetType().Name}: {ex.Message}");
            return BackdropApplyResult.NotApplied(ex.Message);
        }
    }

    public void Clear(Visual target)
    {
        if (target is null)
        {
            return;
        }

        try
        {
            target.BackdropEffect = null;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Acrylic] BackdropEffectAdapter 清除失败: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>判定 TopLevel 是否为 Headless/设计器平台（依据平台实现类型名，避免引用 Headless 程序集）。</summary>
    internal static bool IsHeadless(TopLevel? topLevel)
    {
        if (topLevel?.PlatformImpl is not { } platformImpl)
        {
            return false;
        }

        string fullName = platformImpl.GetType().FullName ?? string.Empty;
        return fullName.Contains("Headless", StringComparison.OrdinalIgnoreCase)
            || fullName.Contains("Designer", StringComparison.OrdinalIgnoreCase);
    }
}
