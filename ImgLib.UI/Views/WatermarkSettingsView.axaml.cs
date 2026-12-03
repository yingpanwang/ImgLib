using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using ImgLib.UI.ViewModels;
using System.ComponentModel;

namespace ImgLib.UI;

public partial class WatermarkSettingsView : UserControl
{
    private WatermarkSettingsViewModel? _viewModel;

    /// <summary>当前挂到模板文本框的上下文菜单；替换或退订时必须断开，避免保留旧 VM。</summary>
    private MenuFlyout? _menuFlyout;

    /// <summary>菜单项 Click 处理委托登记表，退订时可逐个移除，防止旧 Flyout 通过闭包保留 VM。</summary>
    private readonly List<(MenuItem Item, EventHandler<RoutedEventArgs> Handler)> _menuClickHandlers = new();

    /// <summary>测试可见：菜单构建次数，用于验证只在当前有效订阅下重建。</summary>
    internal int MenuBuildCount { get; private set; }

    public WatermarkSettingsView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        // 使用可视树事件而非受保护覆写，保持公共 API 基线不变，同时做到附加/分离成对订阅。
        AttachedToVisualTree += OnAttachedToVisualTreeEvent;
        DetachedFromVisualTree += OnDetachedFromVisualTreeEvent;
    }

    private void OnAttachedToVisualTreeEvent(object? sender, VisualTreeAttachmentEventArgs e)
    {
        // 重新附加到可视树时补回订阅（分离时已退订），确保可重复附加。
        if (_viewModel is null && DataContext is WatermarkSettingsViewModel vm)
            AttachViewModel(vm);
    }

    private void OnDetachedFromVisualTreeEvent(object? sender, VisualTreeAttachmentEventArgs e)
    {
        // 离开可视树即退订并断开菜单，防止脱离界面后仍收到属性回调。
        DetachViewModel();
    }

    private void OnDataContextChanged(object? sender, System.EventArgs e)
    {
        // DataContext 替换：先解除旧 VM 的订阅与菜单，再订阅新 VM。
        DetachViewModel();

        if (DataContext is WatermarkSettingsViewModel vm)
            AttachViewModel(vm);
    }

    private void AttachViewModel(WatermarkSettingsViewModel vm)
    {
        if (ReferenceEquals(_viewModel, vm))
            return;

        _viewModel = vm;
        vm.PropertyChanged += OnViewModelPropertyChanged;
        vm.StorageProvider = TopLevel.GetTopLevel(this)?.StorageProvider;

        BuildContextMenu(vm);
    }

    /// <summary>幂等退订：解除属性订阅、清空旧菜单并丢弃 VM 引用。</summary>
    private void DetachViewModel()
    {
        if (_viewModel is { } vm)
            vm.PropertyChanged -= OnViewModelPropertyChanged;

        _viewModel = null;
        ClearContextMenu();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // ExifInfo 变化（切换图片）先显示禁用加载项；预加载完成后再按快照重建菜单。
        if (_viewModel == null)
            return;

        if (e.PropertyName == nameof(WatermarkSettingsViewModel.ExifInfo) ||
            e.PropertyName == nameof(WatermarkSettingsViewModel.IsExifMenuReady))
        {
            BuildContextMenu(_viewModel);
        }
    }

    private void BuildContextMenu(WatermarkSettingsViewModel vm)
    {
        // 重建前先解除旧菜单的事件引用，避免菜单项闭包长期持有 VM。
        ClearContextMenu();

        var menuFlyout = new MenuFlyout();

        var addExifItem = new MenuItem
        {
            Header = "插入 EXIF 字段"
        };

        if (!vm.IsExifMenuReady)
        {
            // 未就绪时只在 UI 线程展示禁用加载项，绝不在此触发 Lazy 元数据读取。
            addExifItem.Items.Add(new MenuItem
            {
                Header = "EXIF 字段加载中...",
                IsEnabled = false,
            });
        }
        else
        {
            // 仅使用当前上下文的已解析值快照，不为每个菜单项重复取得完整替换字典。
            foreach (var field in vm.ExifFieldValues)
            {
                var header = field.ResolvedValue is { Length: > 0 }
                    ? $"{field.DisplayName}: {field.ResolvedValue}  →  {field.Placeholder}"
                    : $"{field.DisplayName}  →  {field.Placeholder}";

                var exifItem = new MenuItem
                {
                    Header = header
                };
                EventHandler<RoutedEventArgs> handler = (_, _) => InsertAtCursor(field.Placeholder);
                exifItem.Click += handler;
                _menuClickHandlers.Add((exifItem, handler));
                addExifItem.Items.Add(exifItem);
            }
        }
        menuFlyout.Items.Add(addExifItem);

        // 分隔线和清空选项
        menuFlyout.Items.Add(new Separator());
        var clearItem = new MenuItem { Header = "清空模板" };
        EventHandler<RoutedEventArgs> clearHandler = (_, _) =>
        {
            if (vm.SelectedWatermarkText != null)
                vm.SelectedWatermarkText.Template = string.Empty;
        };
        clearItem.Click += clearHandler;
        _menuClickHandlers.Add((clearItem, clearHandler));
        menuFlyout.Items.Add(clearItem);

        TemplateTextBox.ContextFlyout = menuFlyout;
        _menuFlyout = menuFlyout;
        MenuBuildCount++;
    }

    /// <summary>断开当前上下文菜单：置空绑定并移除所有已登记 Click 处理委托。</summary>
    private void ClearContextMenu()
    {
        TemplateTextBox.ContextFlyout = null;

        foreach (var (item, handler) in _menuClickHandlers)
            item.Click -= handler;
        _menuClickHandlers.Clear();

        if (_menuFlyout is not null)
        {
            _menuFlyout.Items.Clear();
            _menuFlyout = null;
        }
    }

    private void InsertAtCursor(string text)
    {
        var caret = TemplateTextBox.CaretIndex;
        TemplateTextBox.Text = TemplateTextBox.Text?.Insert(caret, text) ?? text;
        TemplateTextBox.CaretIndex = caret + text.Length;
    }
}
