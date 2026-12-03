using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ImgLib.UI.Tests.TestUtilities;
using ImgLib.UI.ViewModels;
using ImgLib.UI.Views;

namespace ImgLib.UI.Tests.ExportDialogTests;

/// <summary>
/// B4-05：导出选择列表虚拟化网格的结构与选择状态回归测试。
/// <para>
/// 说明：Headless 平台无法可靠证明“真实可视实例数被限制在可视区域”——它不做真实滚动合成，
/// 也不能反映 GPU/渲染层的复用时机。因此本测试只验证可自动化的部分：
/// 1) 列表确实使用 ItemsRepeater + UniformGridLayout（替换了非虚拟化 ItemsControl + WrapPanel）；
/// 2) 选择状态只保存在 ViewModel，容器回收/布局失效后状态与总数仍准确；
/// 3) 编译绑定（含 DataTemplate 内的双向 IsSelected 与 Thumbnail）通过。
/// “1,000 项滚动到底、可视项正常复用”需在 Windows/macOS 手动可视验证补足，此处不伪称自动覆盖。
/// </para>
/// </summary>
public sealed class ExportDialogVirtualizationTests
{
    [AvaloniaFact]
    public void ExportDialogUsesVirtualizingItemsRepeaterGrid()
    {
        TestResourcePalette.Ensure();

        var viewModel = new ExportDialogViewModel();
        viewModel.Initialize(CreateFakePaths(1000));

        var dialog = new ExportDialog { DataContext = viewModel };
        try
        {
            dialog.Show();
            Dispatcher.UIThread.RunJobs();

            var repeater = dialog.GetVisualDescendants().OfType<ItemsRepeater>().FirstOrDefault();
            Assert.NotNull(repeater);

            // 布局必须是虚拟化的 UniformGridLayout，而不是旧的 WrapPanel。
            Assert.IsType<UniformGridLayout>(repeater!.Layout);
            Assert.Same(viewModel.Items, repeater.ItemsSource);

            // 不应再残留非虚拟化 ItemsControl 作为缩略图容器（底部按钮区域不含 ItemsControl）。
            Assert.Empty(dialog.GetVisualDescendants().OfType<WrapPanel>());
        }
        finally
        {
            dialog.Close();
            viewModel.Dispose();
        }
    }

    [AvaloniaFact]
    public void SelectionStateSurvivesLayoutInvalidationAndScrolling()
    {
        TestResourcePalette.Ensure();

        var viewModel = new ExportDialogViewModel();
        viewModel.Initialize(CreateFakePaths(1000));

        var dialog = new ExportDialog { DataContext = viewModel };
        try
        {
            dialog.Show();
            Dispatcher.UIThread.RunJobs();

            var repeater = dialog.GetVisualDescendants().OfType<ItemsRepeater>().FirstOrDefault();
            Assert.NotNull(repeater);

            // 选择状态仅存于 ViewModel：取消中间一项。
            viewModel.Items[500].IsSelected = false;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(999, viewModel.SelectedCount);
            Assert.Null(viewModel.IsAllSelected);

            // 触发容器回收/重排（布局失效），再滚动到底部，模拟可视项复用。
            repeater!.InvalidateMeasure();
            Dispatcher.UIThread.RunJobs();

            var scrollViewer = dialog.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
            Assert.NotNull(scrollViewer);
            scrollViewer!.Offset = new Vector(0, scrollViewer.Extent.Height);
            Dispatcher.UIThread.RunJobs();

            // 回收/滚动后已选状态与总数不丢失：仍为 999 / 1000，中间项仍未选中。
            Assert.Equal(1000, viewModel.TotalCount);
            Assert.Equal(999, viewModel.SelectedCount);
            Assert.False(viewModel.Items[500].IsSelected);

            // 确认快照仍为线性枚举出的 999 项。
            viewModel.Confirm();
            Assert.Equal(999, viewModel.SelectedPaths.Count);
            Assert.DoesNotContain("fake-img-500.jpg", viewModel.SelectedPaths);
        }
        finally
        {
            dialog.Close();
            viewModel.Dispose();
        }
    }

    private static IReadOnlyList<string> CreateFakePaths(int count)
    {
        var paths = new string[count];
        for (int i = 0; i < count; i++)
            paths[i] = $"fake-img-{i}.jpg";
        return paths;
    }
}
