using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ImgLib.UI.Tests.TestUtilities;

namespace ImgLib.UI.Tests.Navigation;

/// <summary>
/// 任务 4.4 / 4.5 / spec §5.10.1、§5.10.3、§5.10.5、§7.2：
/// 导航 rail 标签使用 ≥11pt（Subheadline）令牌、仅图标控件具备可访问名称、选中态明确，
/// 且导航图标改为语义资源键（无 emoji）。
/// <para>
/// 说明：Headless 精简主题未提供 ItemsControl 的默认模板，条目容器不一定能被真实布局生成；
/// 本用例改用 <see cref="IDataTemplate.Build"/> 逐项构造模板内容进行断言，语义等价且更稳定。
/// </para>
/// </summary>
public sealed class NavigationRailTests
{
    [AvaloniaFact]
    public void NavigationLabelsUseSubheadlineTokenAndIconsAreVectorKeys()
    {
        var viewModel = MainWindowTestFactory.CreateViewModel();
        viewModel.InitializeNavigation();

        // 图标呈现来源改为语义资源键（IconBrush/IconImage/IconExport/IconWrench），不再是 emoji。
        Assert.All(viewModel.NavigationItems, item =>
            Assert.StartsWith("Icon", item.Icon, StringComparison.Ordinal));

        Assert.Equal(4, viewModel.NavigationItems.Count);
    }

    [AvaloniaFact]
    public void NavigationItemTemplateRendersSubheadlineLabelsWithAccessibleNamesAndSelection()
    {
        TestResourcePalette.Ensure();

        var viewModel = MainWindowTestFactory.CreateViewModel();
        viewModel.InitializeNavigation();

        var window = new MainWindow { DataContext = viewModel };
        Window? host = null;
        try
        {
            var navRail = window.FindControl<Border>("NavRail")
                ?? throw new Xunit.Sdk.XunitException("未找到导航 rail。");
            var itemsControl = navRail.GetLogicalDescendants().OfType<ItemsControl>().FirstOrDefault()
                ?? throw new Xunit.Sdk.XunitException("未找到导航 ItemsControl。");
            IDataTemplate template = itemsControl.ItemTemplate
                ?? throw new Xunit.Sdk.XunitException("导航项缺少 ItemTemplate。");

            // 按真实模板为每个导航条目构造内容，显式设置 DataContext 后放入临时窗口触发绑定与模板应用。
            var panel = new StackPanel();
            foreach (ImgLib.UI.Models.NavigationItem item in viewModel.NavigationItems)
            {
                var content = (Control)template.Build(item)!;
                content.DataContext = item;
                panel.Children.Add(content);
            }

            host = new Window { Content = panel, Width = 160, Height = 500 };
            host.Show();
            Dispatcher.UIThread.RunJobs();

            // 1) 标签使用 subheadline 令牌（11pt，满足 ≥11pt）。
            List<TextBlock> labelBlocks = panel.GetVisualDescendants()
                .OfType<TextBlock>()
                .Where(block => block.Classes.Contains("subheadline"))
                .ToList();
            Assert.Equal(viewModel.NavigationItems.Count, labelBlocks.Count);
            Assert.All(labelBlocks, block => Assert.Contains("nav-label", block.Classes));

            // 2) 导航按钮具备可访问名称，且与条目名称一致（图标配文字标签，不得仅图标）。
            HashSet<string> expectedNames = viewModel.NavigationItems.Select(item => item.Name).ToHashSet();
            HashSet<string> navNames = panel.GetVisualDescendants()
                .OfType<Button>()
                .Select(VisualTreeTestHelpers.GetAccessibleName)
                .OfType<string>()
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .ToHashSet();
            Assert.All(expectedNames, name => Assert.Contains(name, navNames));

            // 3) 选中态明确：默认选中第一项，且仅一个导航项带 selected 类。
            List<Border> navBorders = panel.GetVisualDescendants()
                .OfType<Border>()
                .Where(border => border.Classes.Contains("nav-item"))
                .ToList();
            Assert.Equal(viewModel.NavigationItems.Count, navBorders.Count);
            Assert.Single(navBorders, border => border.Classes.Contains("selected"));
        }
        finally
        {
            host?.Close();
            window.Close();
        }
    }
}
