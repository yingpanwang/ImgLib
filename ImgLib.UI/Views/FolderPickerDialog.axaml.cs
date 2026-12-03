using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ImgLib.UI.ViewModels;

namespace ImgLib.UI.Views;

public partial class FolderPickerDialog : Window
{
    public FolderPickerDialog()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Esc 安全取消：与「取消」按钮同语义，取消 VM 确认状态并以 null 关闭，
    /// 保证 ShowDialog 返回值语义与既有取消路径完全一致（spec §5.7.4）。
    /// </summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (DataContext is OpenFolderDialogViewModel vm)
            {
                vm.Cancel();
            }
            Close(null);
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    /// <summary>
    /// 用户点击"打开"按钮
    /// </summary>
    private void OnConfirmClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is OpenFolderDialogViewModel vm)
        {
            vm.Confirm();

            if (vm.Confirmed)
            {
                Close(vm.FolderPath);
            }
        }
    }

    /// <summary>
    /// 用户点击"取消"按钮
    /// </summary>
    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is OpenFolderDialogViewModel vm)
        {
            vm.Cancel();
        }
        Close(null);
    }

    /// <summary>
    /// TextBox 获得焦点 → 展开完整路径，方便用户编辑
    /// </summary>
    private void OnTextBoxGotFocus(object? sender, GotFocusEventArgs e)
    {
        if (DataContext is OpenFolderDialogViewModel vm)
        {
            vm.ExpandForEditing();
        }
    }

    /// <summary>
    /// TextBox 失去焦点 → 缩略显示
    /// </summary>
    private void OnTextBoxLostFocus(object? sender, RoutedEventArgs e)
    {
        if (DataContext is OpenFolderDialogViewModel vm)
        {
            vm.TruncateForDisplay();
        }
    }
}
