using System;
using System.IO;
using System.Linq;
using System.Text;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ImgLib.UI.Tests.TestUtilities;
using ImgLib.UI.ViewModels;

namespace ImgLib.UI.Tests.Navigation;

/// <summary>
/// 任务 4.5 / 4.6 / 4.7 / 4.8 的 Headless 与静态检查：
/// 侧边栏/工具栏显隐命令、窗口标题语义化、工作区动效令牌化、以及菜单/导航无 emoji 与无硬编码时长。
/// </summary>
public sealed class MainWindowLayoutTests
{
    [AvaloniaFact]
    public void ToggleSidebarCommandTogglesImageListVisibilityAndColumn()
    {
        TestResourcePalette.Ensure();

        var viewModel = MainWindowTestFactory.CreateViewModel();
        viewModel.InitializeNavigation();

        var window = new MainWindow { DataContext = viewModel };
        try
        {
            var border = window.FindControl<Border>("ImageListBorder");
            Assert.NotNull(border);
            Assert.True(viewModel.IsImageListVisible);
            Assert.True(border!.IsVisible);

            // 隐藏：命令切换可见性，code-behind 同步列宽。
            viewModel.ToggleSidebarCommand.Execute(null);
            Assert.False(viewModel.IsImageListVisible);
            Assert.False(border.IsVisible);

            // 恢复：可再次显示（spec §5.10.2「可从菜单恢复」）。
            viewModel.ToggleSidebarCommand.Execute(null);
            Assert.True(viewModel.IsImageListVisible);
            Assert.True(border.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ToggleToolbarCommandControlsToolbarVisibility()
    {
        TestResourcePalette.Ensure();

        var viewModel = MainWindowTestFactory.CreateViewModel();
        viewModel.InitializeNavigation();

        var window = new MainWindow { DataContext = viewModel };
        try
        {
            var toolbar = window.FindControl<Border>("MainToolbar");
            Assert.NotNull(toolbar);
            Assert.True(toolbar!.IsVisible);

            viewModel.ToggleToolbarCommand.Execute(null);
            Assert.False(viewModel.IsToolbarVisible);
            Assert.False(toolbar.IsVisible);

            viewModel.ToggleToolbarCommand.Execute(null);
            Assert.True(toolbar.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void WindowTitleReflectsCurrentWorkspaceLocation()
    {
        var viewModel = MainWindowTestFactory.CreateViewModel();
        viewModel.InitializeNavigation();

        // 默认选中「水印设计」，标题应包含位置而非仅应用名。
        Assert.Contains("ImgLib", viewModel.WindowTitle);
        Assert.Contains("水印设计", viewModel.WindowTitle);

        // 切换到「图片浏览」后标题随之更新。
        viewModel.SelectedNavigationItem = viewModel.NavigationItems[1];
        Assert.Contains("图片浏览", viewModel.WindowTitle);
        Assert.DoesNotContain("水印设计", viewModel.WindowTitle);
    }

    [AvaloniaFact]
    public void WorkspaceOpacityTransitionIsTokenizedDoubleTransition()
    {
        TestResourcePalette.Ensure();

        var window = new MainWindow();
        try
        {
            var host = window.FindControl<Border>("WorkspaceHost");
            Assert.NotNull(host);
            Assert.NotNull(host!.Transitions);

            DoubleTransition? opacity = host.Transitions!
                .OfType<DoubleTransition>()
                .FirstOrDefault(transition => transition.Property == Visual.OpacityProperty);
            Assert.NotNull(opacity);

            // 时长来自 MotionBase 令牌；资源缺失回退 200ms，恒为正值（Reduce Motion 时由资源覆写为 0）。
            Assert.True(opacity!.Duration > TimeSpan.Zero,
                $"工作区动效时长应大于 0，实际 {opacity.Duration}。");
        }
        finally
        {
            window.Close();
        }
    }

    [Fact]
    public void MainWindowSourcesContainNoEmojiOrHardcodedMotionDurations()
    {
        string root = FindRepositoryRoot();
        string mainXaml = File.ReadAllText(Path.Combine(root, "ImgLib.UI", "MainWindow.axaml"));
        string mainCodeBehind = File.ReadAllText(Path.Combine(root, "ImgLib.UI", "MainWindow.axaml.cs"));

        // 无 emoji（spec §5.9.5 / §5.10.5）。
        Assert.False(ContainsEmoji(mainXaml), "MainWindow.axaml 含 emoji，应改用矢量图标。");

        // 动效时长已令牌化：不得残留旧的 0.15s 硬编码过渡与 80ms 延时（任务 4.6）。
        Assert.DoesNotContain("0:0:0.15", mainXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Task.Delay(80)", mainCodeBehind, StringComparison.Ordinal);
    }

    /// <summary>按 Unicode 码点范围检测 emoji（含星形区、符号区、变体选择符与补充符号平面）。</summary>
    private static bool ContainsEmoji(string text)
    {
        foreach (Rune rune in text.EnumerateRunes())
        {
            int value = rune.Value;
            if ((value >= 0x2600 && value <= 0x27BF)
                || (value >= 0x2B00 && value <= 0x2BFF)
                || value == 0xFE0F
                || (value >= 0x1F000 && value <= 0x1FAFF))
            {
                return true;
            }
        }

        return false;
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null
            && !File.Exists(Path.Combine(directory.FullName, "ImgLib.sln")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return directory!.FullName;
    }
}
