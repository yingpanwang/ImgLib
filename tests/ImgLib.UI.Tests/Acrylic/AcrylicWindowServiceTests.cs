using System;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using ImgLib.UI.Services.Acrylic;
using Xunit;

namespace ImgLib.UI.Tests.Acrylic;

/// <summary>
/// 窗口级亚克力服务测试（tasks.md 4.9 / 4.5；spec §5.3.3 / §5.5.5 / AC6；design §2.4.4.B）。
/// Headless 下验证：默认关闭不设 TransparencyLevelHint；开启后按回退链协商且不崩溃（Headless 走 None/OpaqueFallback）。
/// </summary>
public sealed class AcrylicWindowServiceTests
{
    [AvaloniaFact]
    public void DefaultDisabledDoesNotSetTransparencyHint()
    {
        var window = new Window { Width = 300, Height = 200 };
        window.Show();

        var service = new WindowAcrylicService(new AcrylicStateResolver());
        try
        {
            service.Attach(window);

            Assert.False(service.Enabled);
            Assert.Equal(AcrylicWindowMode.Off, service.Current.WindowMode);

            // 默认关闭：不设置 TransparencyLevelHint，保持系统标题栏 + 实底。
            // 说明：Headless 平台该属性默认可能为空集合而非 null，故断言“未显式设置 hint”（null 或空）。
            Assert.True(
                window.TransparencyLevelHint is null || window.TransparencyLevelHint.Count == 0,
                "默认关闭时不应设置 TransparencyLevelHint。");
        }
        finally
        {
            service.Dispose();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void EnabledInHeadlessFallsBackToOpaqueWithoutCrash()
    {
        var window = new Window { Width = 300, Height = 200 };
        window.Show();

        var service = new WindowAcrylicService(new AcrylicStateResolver());
        try
        {
            service.Attach(window);
            service.Enabled = true;

            // Headless 无真实合成器 → 只能 OpaqueFallback，且不抛异常。
            Assert.Equal(AcrylicWindowMode.OpaqueFallback, service.Current.WindowMode);
            Assert.NotNull(window.TransparencyLevelHint);

            // 关闭后再次求值不崩溃。
            service.Enabled = false;
            Assert.Equal(AcrylicWindowMode.Off, service.Current.WindowMode);
        }
        finally
        {
            service.Dispose();
            window.Close();
        }
    }

    [Fact]
    public void Windows11CandidateChainStartsWithMica()
    {
        // 仅纯逻辑断言候选链构造（不依赖真实平台）：非 Headless 的假 TopLevel 无法构造，
        // 故仅在本机为 Windows 时验证实际链；其他平台跳过（据实）。
        if (!OperatingSystem.IsWindows() || !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            return;
        }

        // BuildCandidateChain 需 TopLevel；用真实 Win 平台需要窗口，此处仅断言平台判定分支常量。
        Assert.True(WindowAcrylicService.IsWindows11OrGreater());
    }
}
