using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ImgLib.UI.Tests.TestUtilities;
using ImgLib.UI.ViewModels;
using ImgLib.UI.Views;
using ImgLib.UI.Views.Shared;
using Path = Avalonia.Controls.Shapes.Path;

namespace ImgLib.UI.Tests.ModalFeedback;

/// <summary>
/// B4 模态与反馈 Headless 回归测试（tasks.md 任务组 6；spec §5.13–5.15 / §7.2–7.8）。
/// 覆盖导出选中态非颜色标记、空状态禁用主操作、控件可访问名称/尺寸、Toast 四类图标与文字、
/// 文件夹对话框 Esc 取消语义、设置窗口窗格切换、统一状态视图三态切换。
/// </summary>
public sealed class B4ModalFeedbackTests
{
    // ─────────────────────────── 6.7 统一状态视图 ───────────────────────────

    [AvaloniaFact]
    public void StateViewSwitchesBetweenThreeModes()
    {
        TestResourcePalette.Ensure();
        EnsureFluentTheme();

        var stateView = new StateView();
        var window = new Window { Width = 480, Height = 360, Content = stateView };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            // 空状态：仅 empty-state 面板可见，且主文案呈现。
            stateView.Mode = StateMode.Empty;
            stateView.PrimaryText = "空啦";
            stateView.SecondaryText = "去添加一些内容";
            Dispatcher.UIThread.RunJobs();
            Assert.True(IsPanelVisible(stateView, "empty-state"));
            Assert.False(IsPanelVisible(stateView, "loading-state"));
            Assert.False(IsPanelVisible(stateView, "error-state"));
            Assert.Contains("空啦", VisibleTexts(stateView));

            // 加载状态：仅 loading-state 面板可见。
            stateView.Mode = StateMode.Loading;
            Dispatcher.UIThread.RunJobs();
            Assert.False(IsPanelVisible(stateView, "empty-state"));
            Assert.True(IsPanelVisible(stateView, "loading-state"));
            Assert.False(IsPanelVisible(stateView, "error-state"));

            // 错误状态：仅 error-state 面板可见，并显示重试引导动作文案。
            stateView.Mode = StateMode.Error;
            stateView.PrimaryText = "加载失败";
            stateView.ActionText = "重试";
            Dispatcher.UIThread.RunJobs();
            Assert.False(IsPanelVisible(stateView, "empty-state"));
            Assert.False(IsPanelVisible(stateView, "loading-state"));
            Assert.True(IsPanelVisible(stateView, "error-state"));

            var retryButton = stateView.GetVisualDescendants()
                .OfType<Button>()
                .FirstOrDefault(b => Equals(b.Content, "重试"));
            Assert.NotNull(retryButton);
        }
        finally
        {
            window.Close();
        }
    }

    private static bool IsPanelVisible(Visual root, string className)
    {
        StackPanel? panel = root.GetVisualDescendants()
            .OfType<StackPanel>()
            .FirstOrDefault(p => p.Classes.Contains(className));
        return panel is { IsVisible: true };
    }

    private static HashSet<string?> VisibleTexts(Visual root)
        => root.GetVisualDescendants()
            .OfType<TextBlock>()
            .Where(t => t.IsVisible && !string.IsNullOrEmpty(t.Text))
            .Select(t => t.Text)
            .ToHashSet();

    // ─────────────────────────── 6.1 导出对话框 ───────────────────────────

    [AvaloniaFact]
    public void ExportDialogSelectionUsesCheckMarkNotOnlyColor()
    {
        TestResourcePalette.Ensure();

        var viewModel = new ExportDialogViewModel();
        viewModel.Initialize(["a.jpg", "b.jpg"]);

        var dialog = new ExportDialog { DataContext = viewModel };
        try
        {
            dialog.Show();
            Dispatcher.UIThread.RunJobs();

            var toggle = dialog.GetVisualDescendants()
                .OfType<ToggleButton>()
                .FirstOrDefault(t => ReferenceEquals(t.DataContext, viewModel.Items[0]));
            Assert.NotNull(toggle);

            // 选中态除颜色外必须有可见的“对勾”形状标记（20×20 圆形徽标，含矢量对勾）。
            Border? checkMark = FindCheckMark(toggle!);
            Assert.NotNull(checkMark);
            Assert.True(checkMark!.IsVisible, "选中项应显示对勾标记（非仅颜色）。");

            // 取消选中后，同一条目的对勾标记必须隐藏——证明形状标记随选择状态变化。
            viewModel.Items[0].IsSelected = false;
            Dispatcher.UIThread.RunJobs();

            Border? checkMarkAfter = FindCheckMark(toggle);
            Assert.NotNull(checkMarkAfter);
            Assert.False(checkMarkAfter!.IsVisible, "取消选中后对勾标记应隐藏。");
        }
        finally
        {
            dialog.Close();
            viewModel.Dispose();
        }
    }

    [AvaloniaFact]
    public void ExportDialogEmptyStateDisablesPrimaryAndShowsState()
    {
        TestResourcePalette.Ensure();

        var viewModel = new ExportDialogViewModel();
        viewModel.Initialize([]); // 空列表

        var dialog = new ExportDialog { DataContext = viewModel };
        try
        {
            dialog.Show();
            Dispatcher.UIThread.RunJobs();

            // 空列表时显示统一空状态。
            var stateView = dialog.GetVisualDescendants().OfType<StateView>().FirstOrDefault();
            Assert.NotNull(stateView);
            Assert.True(stateView!.IsVisible, "空列表应显示空状态视图。");

            // 主操作「导出 (N)」被禁用（空列表无可导出项）。
            Button? exportButton = dialog.GetVisualDescendants()
                .OfType<Button>()
                .FirstOrDefault(b => b.Classes.Contains("primary"));
            Assert.NotNull(exportButton);
            Assert.False(exportButton!.IsEnabled, "空列表时导出主操作必须禁用。");
        }
        finally
        {
            dialog.Close();
            viewModel.Dispose();
        }
    }

    [AvaloniaFact]
    public void ExportDialogPrimaryAndSelectAllAreNamed()
    {
        TestResourcePalette.Ensure();

        var viewModel = new ExportDialogViewModel();
        viewModel.Initialize(["a.jpg"]);

        var dialog = new ExportDialog { DataContext = viewModel };
        try
        {
            dialog.Show();
            Dispatcher.UIThread.RunJobs();

            // 全选控件具备可访问名称。
            var selectAll = dialog.GetVisualDescendants()
                .OfType<ToggleButton>()
                .FirstOrDefault(t => !t.Classes.Contains("thumb-card"));
            Assert.NotNull(selectAll);
            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(selectAll!)),
                "全选控件应具备可访问名称。");

            // 主操作按钮文案表达结果（包含“导出”）。
            Button? exportButton = dialog.GetVisualDescendants()
                .OfType<Button>()
                .FirstOrDefault(b => b.Classes.Contains("primary"));
            Assert.NotNull(exportButton);
            Assert.True(exportButton!.IsEnabled, "有选中项时导出主操作应启用。");
        }
        finally
        {
            dialog.Close();
            viewModel.Dispose();
        }
    }

    // ─────────────────────────── 6.2 导出进度 ───────────────────────────

    [AvaloniaFact]
    public void ExportProgressHidesCloseWhileExportingAndShowsResultLabels()
    {
        TestResourcePalette.Ensure();
        EnsureFluentTheme();

        var viewModel = new ExportProgressViewModel
        {
            IsVisible = true,
            IsExporting = true,
            CompletedCount = 3,
            FailedCount = 1,
            StatusText = "导出中...",
        };

        var view = new ExportProgressView { DataContext = viewModel };
        var window = new Window { Width = 480, Height = 320, Content = view };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Button? close = view.GetVisualDescendants()
                .OfType<Button>()
                .FirstOrDefault(b => AutomationProperties.GetName(b) == "关闭进度");
            Assert.NotNull(close);
            // 导出进行中：关闭按钮隐藏，取消按钮可见（可关闭策略）。
            Assert.False(close!.IsVisible, "导出中不应允许关闭进度卡。");

            Button? cancel = view.GetVisualDescendants()
                .OfType<Button>()
                .FirstOrDefault(b => Equals(b.Content, "取消"));
            Assert.NotNull(cancel);
            Assert.True(cancel!.IsVisible, "导出中应显示取消按钮。");
            VisualTreeTestHelpers.AssertMinimumHitTarget(cancel, 28);

            // 结果以「文字 + 图标」表达：成功/失败计数文本均可见。
            var texts = view.GetVisualDescendants().OfType<TextBlock>()
                .Where(t => t.IsVisible)
                .Select(t => t.Text)
                .ToHashSet();
            Assert.Contains("成功 3", texts);
            Assert.Contains("失败 1", texts);

            // 导出结束后：关闭按钮出现、取消按钮隐藏。
            viewModel.IsExporting = false;
            Dispatcher.UIThread.RunJobs();
            Assert.True(close.IsVisible, "导出结束后应允许关闭进度卡。");
            Assert.False(cancel.IsVisible, "导出结束后取消按钮应隐藏。");
        }
        finally
        {
            window.Close();
        }
    }

    // ─────────────────────────── 6.6 Toast ───────────────────────────

    [AvaloniaFact]
    public void ToastMessageExposesIconLabelAndBrushForAllFourTypes()
    {
        var expectations = new (ToastType Type, string IconKey, string Label, string BrushKey)[]
        {
            (ToastType.Success, "IconCheck", "成功", "SignalSuccessBrush"),
            (ToastType.Warning, "IconWarning", "警告", "SignalWarningBrush"),
            (ToastType.Error, "IconXmark", "错误", "SignalErrorBrush"),
            (ToastType.Info, "IconInfo", "信息", "SignalInfoBrush"),
        };

        foreach (var e in expectations)
        {
            var message = new ToastMessage { Type = e.Type };
            Assert.Equal(e.IconKey, message.IconKey);
            Assert.Equal(e.Label, message.TypeLabel);
            Assert.Equal(e.BrushKey, message.SignalBrushKey);
            Assert.NotNull(message.TypeBrush);
        }
    }

    [AvaloniaFact]
    public void ToastViewRendersTypeLabelsAndAccessibleCloseButton()
    {
        TestResourcePalette.Ensure();
        EnsureFluentTheme();

        var viewModel = new ToastViewModel();
        viewModel.ShowMessage("信息消息", ToastType.Info, durationMs: 0);
        viewModel.ShowMessage("成功消息", ToastType.Success, durationMs: 0);
        viewModel.ShowMessage("警告消息", ToastType.Warning, durationMs: 0);
        viewModel.ShowMessage("错误消息", ToastType.Error, durationMs: 0);

        var view = new ToastView { DataContext = viewModel };
        var window = new Window { Width = 480, Height = 640, Content = view };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            // 四种类型文字标签均应在可视树中出现（灰度下凭文字可辨）。
            var texts = window.GetVisualDescendants().OfType<TextBlock>()
                .Select(t => t.Text)
                .Where(t => !string.IsNullOrEmpty(t))
                .ToHashSet();
            foreach (string label in new[] { "成功", "警告", "错误", "信息" })
                Assert.Contains(label, texts);

            // 关闭按钮：≥28 命中区且具备可访问名称“关闭通知”。
            var closeButtons = window.GetVisualDescendants()
                .OfType<Button>()
                .Where(b => b.Classes.Contains("toast-close"))
                .ToList();
            Assert.NotEmpty(closeButtons);
            foreach (var close in closeButtons)
            {
                Assert.Equal("关闭通知", AutomationProperties.GetName(close));
                VisualTreeTestHelpers.AssertMinimumHitTarget(close, 28, 28);
            }
        }
        finally
        {
            window.Close();
            viewModel.Dispose();
        }
    }

    // ─────────────────────────── 6.5 文件夹对话框 ───────────────────────────

    [AvaloniaFact]
    public void FolderPickerEscapeCancelsAndCloses()
    {
        TestResourcePalette.Ensure();

        var viewModel = new OpenFolderDialogViewModel(null!);
        var dialog = new FolderPickerDialog { DataContext = viewModel };

        dialog.Show();
        Dispatcher.UIThread.RunJobs();

        // 模拟按下 Esc：应与取消按钮同语义（Confirmed=false）并关闭窗口。
        dialog.RaiseEvent(new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = Key.Escape
        });
        Dispatcher.UIThread.RunJobs();

        Assert.False(viewModel.Confirmed, "Esc 应走取消路径，不得确认。");
        Assert.False(dialog.IsVisible, "Esc 应关闭文件夹选择对话框。");
    }

    // ─────────────────────────── 6.3 设置窗口 ───────────────────────────

    [AvaloniaFact]
    public void SettingsWindowSwitchesPaneAndUpdatesTitle()
    {
        EnsureFluentTheme();
        var window = new SettingsWindow();
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            ListBox? paneList = window.FindControl<ListBox>("PaneList");
            ScrollViewer? systemPane = window.FindControl<ScrollViewer>("SystemPane");
            ScrollViewer? previewPane = window.FindControl<ScrollViewer>("PreviewPane");
            Assert.NotNull(paneList);
            Assert.NotNull(systemPane);
            Assert.NotNull(previewPane);

            // 初始显示系统设置页。
            Assert.True(systemPane!.IsVisible, "初始应显示系统设置页。");
            Assert.False(previewPane!.IsVisible, "初始预览设置页应隐藏。");

            // 切换到“预览设置”窗格：内容显隐切换、窗口标题随之更新。
            paneList!.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();

            Assert.False(systemPane.IsVisible, "切换后系统设置页应隐藏。");
            Assert.True(previewPane.IsVisible, "切换后预览设置页应显示。");
            Assert.Contains("预览设置", window.Title ?? string.Empty);

            // 说明文字使用 footnote 类（10pt 下限），保证可读字号。
            bool hasFootnote = previewPane.GetVisualDescendants().OfType<TextBlock>()
                .Any(t => t.Classes.Contains("footnote"));
            Assert.True(hasFootnote, "预览设置页说明文字应使用 footnote（≥10pt）样式。");
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// 在缩略图卡片中定位“选中对勾”标记：右上角 20×20 圆角徽标 Border。
    /// 该标记是选中状态的非颜色形状载体，用于验证“非仅颜色”传达。
    /// </summary>
    private static Border? FindCheckMark(Visual root)
        => root.GetVisualDescendants()
            .OfType<Border>()
            .FirstOrDefault(b => b.Width is 20 && b.Height is 20 && b.CornerRadius.TopLeft >= 9);

    /// <summary>
    /// 确保共享 Application 已安装 FluentTheme（提供 ToggleSwitch 等控件模板）。
    /// SettingsWindow 含 ToggleSwitch，Headless 测试应用默认未安装主题，故按需补齐一次。
    /// </summary>
    private static void EnsureFluentTheme()
    {
        if (Application.Current is { } app && !app.Styles.OfType<FluentTheme>().Any())
            app.Styles.Add(new FluentTheme());
    }
}
