using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Media;
using ImgLib.UI.Tests.TestUtilities;
using ImgLib.UI.Views;
using Path = Avalonia.Controls.Shapes.Path;

namespace ImgLib.UI.Tests.Accessibility;

/// <summary>
/// 控件尺寸与可访问名称测试（tasks.md 1.5；spec §5.5.3 / §5.6.1 / §7.3；design §2.3.1 / §2.7.1）。
/// <para>
/// 本文件提供可复用的通用断言辅助（经由 <see cref="VisualTreeTestHelpers"/>）并给出至少一个针对
/// 现有视图的可运行断言。任务 2–6 落地后，可对更多真实视图逐一声明尺寸/可访问名称断言。
/// </para>
/// </summary>
public sealed class ControlSizeAndNameTests
{
    [AvaloniaFact]
    public void FolderPickerBrowseButtonMeetsMinimumHitTarget()
    {
        TestResourcePalette.Ensure();

        // 直接实例化现有视图，无需注入 ViewModel；通过逻辑树定位 36×36 的“浏览文件夹”图标按钮。
        var dialog = new FolderPickerDialog();
        Button? browseButton = dialog.GetLogicalDescendants()
            .OfType<Button>()
            .FirstOrDefault(button => button.Width is >= 35 and <= 37);

        Assert.NotNull(browseButton);

        // 该按钮为 36×36，满足最小 20×20（spec §7.3）。断言内部使用 Measure(∞,∞) 触发布局测量。
        VisualTreeTestHelpers.AssertMinimumHitTarget(browseButton!);
    }

    [AvaloniaFact]
    public void HelperEnforcesAccessibleNameForIconOnlyControls()
    {
        // 正向：仅图标但已命名 → 通过。
        var named = new Button { Content = new Path { Data = Geometry.Parse("M0,0 L10,10") } };
        AutomationProperties.SetName(named, "测试图标按钮");
        Assert.True(VisualTreeTestHelpers.IsIconOnly(named));
        VisualTreeTestHelpers.AssertIconOnlyControlsHaveAccessibleName(named);

        // 反向：仅图标且未命名 → 门禁应触发断言失败，证明该校验有效（非空壳）。
        var unnamed = new Button { Content = new Path { Data = Geometry.Parse("M0,0 L10,10") } };
        Assert.ThrowsAny<Exception>(() => VisualTreeTestHelpers.AssertIconOnlyControlsHaveAccessibleName(unnamed));
    }

    [AvaloniaFact]
    public void TextButtonIsNotTreatedAsIconOnly()
    {
        // 含可读文字（中文/字母/数字）的按钮不是“仅图标”，不要求其必须额外命名。
        var textButton = new Button { Content = "打开" };
        Assert.False(VisualTreeTestHelpers.IsIconOnly(textButton));
    }
}
