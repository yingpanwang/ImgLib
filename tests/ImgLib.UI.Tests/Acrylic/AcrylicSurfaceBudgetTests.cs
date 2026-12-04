using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ImgLib.UI.Services.Acrylic;
using Xunit;

namespace ImgLib.UI.Tests.Acrylic;

/// <summary>
/// 亚克力表面预算与“玻璃不叠玻璃”测试（tasks.md 4.9；spec §4.1.4 / §5.4.1 / AC8；design §2.4.6）。
/// 断言强表面同屏 ≤3（第 4 个起自动降级 medium）与嵌套亚克力诊断。
/// </summary>
public sealed class AcrylicSurfaceBudgetTests
{
    private readonly AcrylicSurfaceBudget _budget = new();

    [AvaloniaFact]
    public void FourthAndLaterStrongSurfacesAreDowngraded()
    {
        var panel = new StackPanel { Spacing = 4 };
        var strongBorders = new List<Border>();
        for (int i = 0; i < 5; i++)
        {
            var border = new Border { Height = 40, Classes = { "acrylic-strong" } };
            strongBorders.Add(border);
            panel.Children.Add(border);
        }

        var window = new Window { Width = 300, Height = 400, Content = panel };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            AcrylicBudgetReport report = _budget.Enforce(window);

            Assert.Equal(5, report.StrongCount);
            Assert.Equal(2, report.DowngradedCount);

            // 降级后仍为 strong 的表面数量必须 ≤3。
            int remainingStrong = window.GetVisualDescendants()
                .OfType<Border>()
                .Count(b => b.Classes.Contains("acrylic-strong"));
            Assert.Equal(3, remainingStrong);

            // 被降级的元素应带上 medium 类。
            int medium = window.GetVisualDescendants()
                .OfType<Border>()
                .Count(b => b.Classes.Contains("acrylic-medium"));
            Assert.Equal(2, medium);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void NestedAcrylicIsReportedAsViolation()
    {
        var inner = new Border { Height = 30, Width = 100, Classes = { "acrylic-medium" } };
        var outer = new Border { Width = 200, Height = 120, Classes = { "acrylic-strong" }, Child = inner };
        var window = new Window { Width = 300, Height = 200, Content = outer };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            AcrylicBudgetReport report = _budget.Enforce(window);

            Assert.Contains(report.Diagnostics, d => d.Contains("嵌套"));
            // 外层 strong + 内层 medium：strong 计数为 1，无需降级。
            Assert.Equal(1, report.StrongCount);
            Assert.Equal(0, report.DowngradedCount);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ExactlyThreeStrongSurfacesAreNotDowngraded()
    {
        var panel = new StackPanel();
        for (int i = 0; i < 3; i++)
        {
            panel.Children.Add(new Border { Height = 30, Classes = { "acrylic-strong" } });
        }

        var window = new Window { Width = 300, Height = 200, Content = panel };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        try
        {
            AcrylicBudgetReport report = _budget.Enforce(window);
            Assert.Equal(3, report.StrongCount);
            Assert.Equal(0, report.DowngradedCount);
        }
        finally
        {
            window.Close();
        }
    }
}
