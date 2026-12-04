using Avalonia.Controls;
using Avalonia.Interactivity;
using ImgLib.UI.Services.Acrylic;

namespace ImgLib.UI.Views;

public partial class SettingsWindow : Window
{
    /// <summary>窗格索引：0=系统设置，1=预览设置。</summary>
    private const int SystemPaneIndex = 0;
    private const int PreviewPaneIndex = 1;

    public SettingsWindow()
    {
        AcrylicWindowAttachment.ConfigurePlatformDecorations(this);
        InitializeComponent();
        AcrylicWindowAttachment.Attach(this);
    }

    /// <summary>
    /// 切换左侧窗格时：同步右侧内容显隐并更新窗口标题，使活动页清晰可辨（spec §5.14.3）。
    /// 该逻辑仅作用于布局/标题，不触碰 SettingsWindowViewModel 的任何属性与绑定。
    /// </summary>
    private void OnPaneSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        // 初始化期间事件可能先于字段就绪触发，做空值防御。
        if (SystemPane is null || PreviewPane is null)
            return;

        int index = PaneList?.SelectedIndex ?? SystemPaneIndex;

        bool showPreview = index == PreviewPaneIndex;
        SystemPane.IsVisible = index == SystemPaneIndex;
        PreviewPane.IsVisible = showPreview;

        // 标题随窗格更新；同时保留“设置”语义，便于任务栏识别。
        Title = showPreview ? "设置 — 预览设置" : "设置 — 系统设置";
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        Close();
    }
}
