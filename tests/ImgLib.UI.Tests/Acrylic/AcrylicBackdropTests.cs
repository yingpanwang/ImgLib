using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using ImgLib.UI.Services.Acrylic;
using Xunit;

namespace ImgLib.UI.Tests.Acrylic;

/// <summary>
/// 控件级 Backdrop 适配器测试（tasks.md 4.9；spec §5.3.1 / AC5；design §2.4.4.C / §2.7.2）。
/// Headless 无真实 GPU 模糊，故仅验证：
/// · NullBackdropAdapter 恒回退、不触碰效果；
/// · BackdropEffectAdapter 真实设置 BlurEffect 类型与半径、Clear 复原、Probe 判定 Headless 不支持。
/// </summary>
public sealed class AcrylicBackdropTests
{
    [AvaloniaFact]
    public void NullAdapterAlwaysFallsBackWithoutEffect()
    {
        var border = new Border();
        var adapter = new NullBackdropAdapter();

        BackdropApplyResult result = adapter.TryApply(border, AcrylicStrength.Strong, AcrylicBackdropPolicy.Retained);

        Assert.False(result.Applied);
        Assert.Null(border.BackdropEffect);
    }

    [AvaloniaFact]
    public void BackdropAdapterSetsBlurEffectAndClears()
    {
        var border = new Border { Width = 120, Height = 80 };
        var window = new Window { Width = 300, Height = 200, Content = border };
        window.Show();

        try
        {
            var adapter = new BackdropEffectAdapter();

            BackdropApplyResult strong = adapter.TryApply(border, AcrylicStrength.Strong, AcrylicBackdropPolicy.Retained);
            Assert.True(strong.Applied);
            var blur = Assert.IsType<BlurEffect>(border.BackdropEffect);
            Assert.Equal(BackdropEffectAdapter.StrongRadius, blur.Radius);

            // 中档使用弱半径（更克制）。
            adapter.TryApply(border, AcrylicStrength.Medium, AcrylicBackdropPolicy.Volatile);
            Assert.Equal(BackdropEffectAdapter.MediumRadius, Assert.IsType<BlurEffect>(border.BackdropEffect).Radius);

            // 弱档不施加真实 Backdrop。
            BackdropApplyResult weak = adapter.TryApply(border, AcrylicStrength.Weak, AcrylicBackdropPolicy.Retained);
            Assert.False(weak.Applied);
            Assert.Null(border.BackdropEffect);

            // 清除复原。
            adapter.TryApply(border, AcrylicStrength.Strong, AcrylicBackdropPolicy.Retained);
            adapter.Clear(border);
            Assert.Null(border.BackdropEffect);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ProbeReportsHeadlessAsUnsupported()
    {
        var window = new Window { Width = 200, Height = 100 };
        window.Show();
        try
        {
            var adapter = new BackdropEffectAdapter();
            BackdropCapability capability = adapter.Probe(window);
            Assert.Equal(BackdropCapability.KnownUnsupported, capability);
        }
        finally
        {
            window.Close();
        }
    }
}
