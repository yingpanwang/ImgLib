using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using ImgLib.UI.Services;
using ImgLib.UI.ViewModels;

namespace ImgLib.UI;

public partial class WatermarkDesignView : UserControl
{
    private bool _isDragging;
    private double _dragStartX;
    private double _dragStartY;
    private double _initialTranslateX;
    private double _initialTranslateY;
    private bool _initialPositionSet;
    private IPointer? _capturedPointer;

    const double histogramWidth = 200;
    const double histogramHeight = 140;
    const double margin = 12;

    public WatermarkDesignView()
    {
        InitializeComponent();
    }

    /// <summary>测试可见：一次性布局订阅是否仍待完成（true 表示尚未完成首次定位）。</summary>
    internal bool IsInitialPositionPending => !_initialPositionSet;

    protected override void OnAttachedToVisualTree(global::Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // 先移除旧处理器，避免重复附加导致同一 handler 被订阅多次。
        PreviewGrid.LayoutUpdated -= OnPreviewGridLayoutUpdated;
        PreviewGrid.LayoutUpdated += OnPreviewGridLayoutUpdated;
    }

    protected override void OnDetachedFromVisualTree(global::Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        PreviewGrid.LayoutUpdated -= OnPreviewGridLayoutUpdated;

        // 复位一次性布局状态，确保重新 attach 后能再次重新订阅并完成首次定位。
        _initialPositionSet = false;
    }

    private void OnPreviewGridLayoutUpdated(object? sender, System.EventArgs e)
    {
        if (_initialPositionSet)
        {
            // 初始位置已设置，取消订阅以节省开销
            PreviewGrid.LayoutUpdated -= OnPreviewGridLayoutUpdated;
            return;
        }

        if (DataContext is not WatermarkDesignViewModel vm)
            return;

        var grid = PreviewGrid;
        if (grid.Bounds.Width <= 0 || grid.Bounds.Height <= 0)
            return;

        vm.HistogramTranslateX = grid.Bounds.Width - histogramWidth - margin * 2;
        vm.HistogramTranslateY = grid.Bounds.Height - histogramHeight - margin * 2;
        _initialPositionSet = true;

        PreviewGrid.LayoutUpdated -= OnPreviewGridLayoutUpdated;
    }

    /// <summary>
    /// 将直方图重置到右下角默认位置
    /// </summary>
    public void ResetHistogramPosition()
    {
        _initialPositionSet = false;
        if (DataContext is WatermarkDesignViewModel vm && PreviewGrid.Bounds.Width > 0)
        {

            vm.HistogramTranslateX = PreviewGrid.Bounds.Width - histogramWidth - margin * 2;
            vm.HistogramTranslateY = PreviewGrid.Bounds.Height - histogramHeight - margin * 2;
            _initialPositionSet = true;
        }
    }

    public void OnHistogramPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not WatermarkDesignViewModel vm)
            return;

        var point = e.GetPosition(PreviewGrid);
        _dragStartX = point.X;
        _dragStartY = point.Y;
        _initialTranslateX = vm.HistogramTranslateX;
        _initialTranslateY = vm.HistogramTranslateY;
        _isDragging = true;
        vm.IsDraggingHistogram = true;

        _capturedPointer = e.Pointer;
        _capturedPointer.Capture(HistogramOverlay);
        e.Handled = true;
    }

    public void OnHistogramPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isDragging || DataContext is not WatermarkDesignViewModel vm)
            return;

        var point = e.GetPosition(PreviewGrid);
        var deltaX = point.X - _dragStartX;
        var deltaY = point.Y - _dragStartY;

        var transX = _initialTranslateX + deltaX;
        var transY = _initialTranslateY + deltaY;


        if (transX <= 0 && transX + (histogramWidth / 2) < 0)
        {
            EndDrag();
            ToastService.ShowInfo("直方图拖动位置超出限制");
            return;
        }
        else if (transX >= PreviewGrid.Bounds.Width - (histogramWidth / 2))
        {
            EndDrag();
            ToastService.ShowInfo("直方图拖动位置超出限制");
            return;
        }

        vm.HistogramTranslateX = transX;
        vm.HistogramTranslateY = transY;

        Debug.WriteLine($"直方图坐标 ({transX},{transY})");
    }

    public void OnHistogramPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        EndDrag();
    }

    public void OnHistogramPointerReleased(object? sender, PointerCaptureLostEventArgs e)
    {
        EndDrag();
    }

    private void EndDrag()
    {
        if (!_isDragging)
            return;

        _isDragging = false;

        if (DataContext is WatermarkDesignViewModel vm)
        {
            vm.IsDraggingHistogram = false;
        }

        _capturedPointer?.Capture(null);
        _capturedPointer = null;
    }
}
