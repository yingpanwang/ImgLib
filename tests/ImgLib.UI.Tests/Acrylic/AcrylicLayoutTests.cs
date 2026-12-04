using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Markup.Xaml;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ImgLib.UI.Tests.TestUtilities;
using ImgLib.UI.ViewModels;
using ImgLib.UI.Views;
using Xunit;

namespace ImgLib.UI.Tests.Acrylic;

/// <summary>
/// B4 视图接入的 Headless 布局回归（tasks.md 5.12；design §2.7.7）。
/// 目的：证明主窗口在默认宽度与最小支持宽度下布局正常（无横向溢出、关键功能层尺寸为正），
/// 且导出对话框 chrome 使用亚克力而缩略图内容区仍保持不透明。
/// <para>
/// 说明：Headless 仅验证确定性布局结构，不代表真实 Backdrop 模糊像素（后者由真机截图复核）。
/// </para>
/// </summary>
public sealed class AcrylicLayoutTests
{
    private const string Root = "avares://ImgLib.UI/";

    /// <summary>主窗口默认宽度（远高于 640 窄窗折叠阈值，导航 rail 展开）。</summary>
    private const double DefaultWidth = 1024;

    /// <summary>主窗口最小支持宽度（高于折叠阈值，保持导航 rail 可见）。</summary>
    private const double MinimumWidth = 720;

    private static Styles LoadStyles(string relative)
        => Assert.IsType<Styles>(AvaloniaXamlLoader.Load(new Uri(Root + relative)));

    /// <summary>确保共享 Application 安装 FluentTheme（提供 Menu/Button 等控件模板）。</summary>
    private static void EnsureFluentTheme()
    {
        if (Application.Current is { } app && !app.Styles.OfType<FluentTheme>().Any())
            app.Styles.Add(new FluentTheme());
    }

    /// <summary>为窗口补齐令牌资源与亚克力样式类，使 acrylic-* 样式在 Headless 布局中真实生效。</summary>
    private static void AttachAcrylic(Window window)
    {
        foreach (string dic in new[]
                 {
                     "Themes/ColorTokens.axaml", "Themes/Metrics.axaml", "Themes/Icons.axaml",
                     "Themes/AcrylicTokens.axaml", "Themes/LegacyAliases.axaml"
                 })
        {
            var uri = new Uri(Root + dic);
            window.Resources.MergedDictionaries.Add(new ResourceInclude(uri) { Source = uri });
        }

        window.Styles.Add(LoadStyles("Styles/Acrylic.axaml"));
        window.RequestedThemeVariant = ThemeVariant.Light;
    }

    private static MainWindow CreateMainWindow(double width, double height)
    {
        MainWindowViewModel viewModel = MainWindowTestFactory.CreateViewModel();
        viewModel.InitializeNavigation();
        var window = new MainWindow { DataContext = viewModel, Width = width, Height = height };
        AttachAcrylic(window);
        return window;
    }

    /// <summary>断言内容网格的直接子块不产生横向溢出（Bounds.Right 不超出容器宽度）。</summary>
    private static void AssertNoHorizontalOverflow(Window window)
    {
        Grid contentGrid = Assert.IsType<Grid>(window.FindControl<Grid>("ContentGrid"));
        Assert.True(contentGrid.Bounds.Width > 0, "内容网格宽度应大于 0。");

        foreach (Control child in contentGrid.Children.OfType<Control>())
        {
            if (!child.IsVisible)
                continue;
            double right = child.Bounds.X + child.Bounds.Width;
            Assert.True(
                right <= contentGrid.Bounds.Width + 1.0,
                $"控件 {child.GetType().Name} 右边界 {right:0.#} 超出内容网格宽度 {contentGrid.Bounds.Width:0.#}（横向溢出）。");
        }
    }

    private static void AssertKeyFunctionLayersHavePositiveSize(Window window)
    {
        Border toolbar = Assert.IsType<Border>(window.FindControl<Border>("MainToolbar"));
        Border navRail = Assert.IsType<Border>(window.FindControl<Border>("NavRail"));
        Border imageList = Assert.IsType<Border>(window.FindControl<Border>("ImageListBorder"));
        Border workspace = Assert.IsType<Border>(window.FindControl<Border>("WorkspaceHost"));

        // 工具栏高度契约保持 44（5.2 明确不改尺寸）。
        Assert.Equal(44, toolbar.Bounds.Height);

        Assert.True(navRail.IsVisible && navRail.Bounds.Width > 0, "导航 rail 应可见且宽度为正。");
        Assert.True(imageList.IsVisible && imageList.Bounds.Width > 0, "图像列表应可见且宽度为正。");
        Assert.True(workspace.Bounds.Width > 0 && workspace.Bounds.Height > 0, "工作区应有正尺寸。");

        // 亚克力样式类已真实挂到功能层（背景为半透明画刷），确保接入了而不仅是结构占位。
        Assert.True(toolbar.Classes.Contains("acrylic-medium"), "工具栏应挂 acrylic-medium。");
        Assert.True(navRail.Classes.Contains("acrylic-medium"), "导航 rail 应挂 acrylic-medium。");
        Assert.True(imageList.Classes.Contains("acrylic-weak"), "图像列表背景应挂 acrylic-weak。");

        // 工作区为内容层，必须保持不透明 SurfaceBase（不得亚克力化）。
        Assert.False(workspace.Classes.Any(c => c.StartsWith("acrylic-", StringComparison.Ordinal)),
            "工作区不得挂任何 acrylic-* 样式类。");
    }

    [AvaloniaFact]
    public void MainWindowAtDefaultWidthHasNoLayoutOverflow()
    {
        EnsureFluentTheme();
        TestResourcePalette.Ensure();

        MainWindow window = CreateMainWindow(DefaultWidth, 700);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            AssertKeyFunctionLayersHavePositiveSize(window);
            AssertNoHorizontalOverflow(window);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void MainWindowAtMinimumWidthHasNoLayoutOverflow()
    {
        EnsureFluentTheme();
        TestResourcePalette.Ensure();

        MainWindow window = CreateMainWindow(MinimumWidth, 560);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            AssertKeyFunctionLayersHavePositiveSize(window);
            AssertNoHorizontalOverflow(window);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ExportDialogChromeIsAcrylicButThumbnailAreaStaysOpaque()
    {
        EnsureFluentTheme();
        TestResourcePalette.Ensure();

        var viewModel = new ExportDialogViewModel();
        viewModel.Initialize(["photo1.jpg", "photo2.png"]);

        var dialog = new ExportDialog { DataContext = viewModel };
        AttachAcrylic(dialog);
        dialog.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            // 标题区 + 底栏 chrome 应为中亚克力（medium），且不出现强档（强档预算留给 Toast/进度卡）。
            var chromeBorders = dialog.GetVisualDescendants()
                .OfType<Border>()
                .Where(b => b.Classes.Contains("acrylic-medium"))
                .ToList();
            Assert.True(chromeBorders.Count >= 2, $"导出对话框应有标题区与底栏两处亚克力 chrome，实际 {chromeBorders.Count}。");
            Assert.DoesNotContain(
                dialog.GetVisualDescendants().OfType<Border>(),
                b => b.Classes.Contains("acrylic-strong"));

            // 缩略图卡片内容区必须不透明（SurfaceRaised，alpha=255），不得透明化。
            var thumbCard = dialog.GetVisualDescendants()
                .OfType<ToggleButton>()
                .FirstOrDefault(t => t.Classes.Contains("thumb-card"));
            Assert.NotNull(thumbCard);
            var background = Assert.IsAssignableFrom<ISolidColorBrush>(thumbCard!.Background);
            Assert.Equal((byte)255, background.Color.A);
        }
        finally
        {
            dialog.Close();
        }
    }
}
