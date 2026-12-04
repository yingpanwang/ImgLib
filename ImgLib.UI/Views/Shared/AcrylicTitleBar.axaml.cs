using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace ImgLib.UI.Views.Shared;

/// <summary>
/// 统一亚克力标题栏：Windows 上去除系统标题栏（保留边框），绘制带亚克力材质的标题条。
/// 窗口标题/最大化状态变化时同步更新；按钮提供最小化、最大化/还原、关闭。
/// </summary>
public partial class AcrylicTitleBar : UserControl
{
    private Window? _window;

    public AcrylicTitleBar()
    {
        InitializeComponent();
        AttachedToVisualTree += OnAttachedToVisualTree;
        DetachedFromVisualTree += OnDetachedFromVisualTree;
    }

    private void OnAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        _window = TopLevel.GetTopLevel(this) as Window;
        if (_window is null)
        {
            return;
        }

        // 仅 Windows 使用自绘标题栏；macOS 保持原生标题栏（含 traffic lights）。
        if (!OperatingSystem.IsWindows())
        {
            IsVisible = false;
            return;
        }

        _window.PropertyChanged += OnWindowPropertyChanged;
        TitleText.Text = _window.Title;
        UpdateMaximizeGlyph();
    }

    private void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (_window is not null)
        {
            _window.PropertyChanged -= OnWindowPropertyChanged;
            _window = null;
        }
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (_window is null)
        {
            return;
        }

        if (e.Property == Window.TitleProperty && TitleText is not null)
        {
            TitleText.Text = _window.Title;
        }
        else if (e.Property == Window.WindowStateProperty)
        {
            UpdateMaximizeGlyph();
        }
    }

    private void UpdateMaximizeGlyph()
    {
        // 按钮本身不切换图形，保持同一命中区域；提示文字随状态变化便于识别。
        ToolTip.SetTip(MaximizeButton, _window?.WindowState == WindowState.Maximized ? "还原" : "最大化");
    }

    private void OnMinimizeClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_window is not null)
        {
            _window.WindowState = WindowState.Minimized;
        }
    }

    private void OnMaximizeClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ToggleMaximize();

    private void ToggleMaximize()
    {
        if (_window is null)
        {
            return;
        }

        _window.WindowState = _window.WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    private void OnCloseClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => _window?.Close();
}
