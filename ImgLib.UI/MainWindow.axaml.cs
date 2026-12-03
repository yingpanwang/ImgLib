using System.ComponentModel;
using Avalonia.Controls;
using ImgLib.UI.ViewModels;

namespace ImgLib.UI;

public partial class MainWindow : Window
{
    private ColumnDefinition? _imageListCol;
    private ColumnDefinition? _splitterCol;
    private Border? _imageListBorder;
    private GridSplitter? _contentSplitter;

    /// <summary>当前已订阅属性变化的 ViewModel；DataContext 替换或窗口关闭时成对退订。</summary>
    private MainWindowViewModel? _viewModel;

    /// <summary>保存同一个处理委托实例，保证退订时能精确移除订阅。</summary>
    private readonly PropertyChangedEventHandler _viewModelPropertyChangedHandler;

    public MainWindow()
    {
        InitializeComponent();

        _viewModelPropertyChangedHandler = OnViewModelPropertyChanged;

        DataContextChanged += OnDataContextChanged;
        // 窗口关闭再退订一次，与 DataContext 替换互为幂等兜底。
        Closed += OnClosed;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        // 先解除旧 ViewModel 的订阅，避免它继续驱动已失效的窗口布局。
        DetachViewModel();

        if (DataContext is not MainWindowViewModel vm)
            return;

        // 缓存控件引用（OnInitialized 中还未就绪）
        _imageListBorder = this.FindControl<Border>("ImageListBorder");
        _contentSplitter = this.FindControl<GridSplitter>("ContentSplitter");

        var contentGrid = this.FindControl<Grid>("ContentGrid");
        if (contentGrid?.ColumnDefinitions.Count >= 4)
        {
            _imageListCol = contentGrid.ColumnDefinitions[1];
            _splitterCol = contentGrid.ColumnDefinitions[2];
        }

        _viewModel = vm;
        vm.PropertyChanged += _viewModelPropertyChangedHandler;

        // 初始同步
        UpdateColumnWidths(vm.IsImageListVisible);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // 仅响应当前订阅的 ViewModel，且只关心图片列表可见性变化。
        if (_viewModel is { } vm && e.PropertyName == nameof(vm.IsImageListVisible))
            UpdateColumnWidths(vm.IsImageListVisible);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        // 关闭窗口时释放订阅并丢弃控件引用，避免窗口对象被 ViewModel 反向保留。
        DetachViewModel();
        _imageListBorder = null;
        _contentSplitter = null;
        _imageListCol = null;
        _splitterCol = null;
    }

    /// <summary>幂等：仅当存在已订阅的 ViewModel 时才退订并置空。</summary>
    private void DetachViewModel()
    {
        if (_viewModel is not { } vm)
            return;

        vm.PropertyChanged -= _viewModelPropertyChangedHandler;
        _viewModel = null;
    }

    private void UpdateColumnWidths(bool imageListVisible)
    {
        if (_imageListBorder is not null)
            _imageListBorder.IsVisible = imageListVisible;
        if (_contentSplitter is not null)
            _contentSplitter.IsVisible = imageListVisible;

        if (_imageListCol is not null)
            _imageListCol.Width = imageListVisible
                ? new GridLength(2, GridUnitType.Star)
                : new GridLength(0);
        if (_splitterCol is not null)
            _splitterCol.Width = imageListVisible
                ? new GridLength(1)
                : new GridLength(0);
    }
}
