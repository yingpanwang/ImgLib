using Avalonia.Controls;
using Avalonia.Interactivity;
using ImgLib.UI.Services.Acrylic;
using ImgLib.UI.ViewModels;

namespace ImgLib.UI.Views;

public partial class ExportDialog : Window
{
    public ExportDialog()
    {
        AcrylicWindowAttachment.ConfigurePlatformDecorations(this);
        InitializeComponent();
        AcrylicWindowAttachment.Attach(this);
        // Closed 与调用方 finally 共用同一幂等 Dispose，避免任一入口遗漏或重复释放。
        Closed += OnClosed;
    }

    /// <summary>
    /// 用户点击"导出 (N)"按钮
    /// </summary>
    private void OnConfirmClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ExportDialogViewModel vm)
        {
            vm.Confirm();
            Close(vm.SelectedPaths);
        }
    }

    /// <summary>
    /// 用户点击"取消"按钮
    /// </summary>
    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ExportDialogViewModel vm)
        {
            vm.Cancel();
        }
        Close(null);
    }

    /// <summary>窗口关闭时清理 ViewModel 的订阅与缩略图；Dispose 幂等，重复调用安全。</summary>
    private void OnClosed(object? sender, System.EventArgs e)
    {
        if (DataContext is ExportDialogViewModel vm)
            vm.Dispose();
    }
}
