using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ImgLib.UI.Services;
using ImgLib.UI.Services.Acrylic;
using ImgLib.UI.ViewModels;

namespace ImgLib.UI;

public partial class MainWindow : Window
{
    /// <summary>窗口宽度低于该阈值时将导航 rail 自动折叠，避免窄窗挤压（spec §5.10 异常场景）。</summary>
    private const double NarrowWidthThreshold = 640;
    private const double CompactNavigationThreshold = 980;
    private const double ExpandedNavigationWidth = 176;
    private const double CompactNavigationWidth = 72;

    private ColumnDefinition? _imageListCol;
    private ColumnDefinition? _splitterCol;
    private Border? _imageListBorder;
    private GridSplitter? _contentSplitter;

    /// <summary>导航 rail 所在列；窄窗时折叠为 0 宽。</summary>
    private ColumnDefinition? _navRailCol;
    private Border? _navRail;

    /// <summary>记录导航 rail 当前是否因窄窗被自动折叠，避免重复设置布局。</summary>
    private bool _navRailAutoCollapsed;
    private bool _navRailCompact;

    /// <summary>当前已订阅属性变化的 ViewModel；DataContext 替换或窗口关闭时成对退订。</summary>
    private MainWindowViewModel? _viewModel;

    /// <summary>保存同一个处理委托实例，保证退订时能精确移除订阅。</summary>
    private readonly PropertyChangedEventHandler _viewModelPropertyChangedHandler;

    public MainWindow()
    {
        AcrylicWindowAttachment.ConfigurePlatformDecorations(this);
        InitializeComponent();

        _viewModelPropertyChangedHandler = OnViewModelPropertyChanged;

        // 平台相关菜单标题、动效令牌与窗口尺寸响应（均不依赖 DataContext，故在构造期完成）。
        ConfigurePlatformMenuHeaders();
        ConfigureWorkspaceMotion();
        SizeChanged += OnSizeChanged;

        DataContextChanged += OnDataContextChanged;
        // 窗口关闭再退订一次，与 DataContext 替换互为幂等兜底。
        Closed += OnClosed;
    }

    /// <summary>
    /// 使用一致的应用名，避免中英文混排的菜单栏。
    /// 依据 design §2.4.1 风险②（避免非 macOS 显示怪名）。
    /// </summary>
    private void ConfigurePlatformMenuHeaders()
    {
        if (this.FindControl<MenuItem>("AppMenu") is { } appMenu)
            appMenu.Header = "ImgLib";
    }

    /// <summary>
    /// 工作区淡入动效令牌化：时长取 MotionBase（Reduce Motion 时由 AccessibilityPreferences 覆写为 0 即瞬时），
    /// 缓动取 MotionEasing；资源缺失时回退 200ms / CubicEaseOut，保证测试与未加载主题时仍可用。
    /// </summary>
    private void ConfigureWorkspaceMotion()
    {
        if (this.FindControl<Border>("WorkspaceHost") is not { } host)
            return;

        host.Transitions = new Transitions
        {
            new DoubleTransition
            {
                Property = Visual.OpacityProperty,
                Duration = ResolveTimeSpan("MotionBase", TimeSpan.FromMilliseconds(200)),
                Easing = ResolveEasing("MotionEasing") ?? new CubicEaseOut()
            }
        };
    }

    /// <summary>从应用资源读取 TimeSpan 令牌，缺失或类型不符时返回回退值。</summary>
    private static TimeSpan ResolveTimeSpan(string key, TimeSpan fallback)
        => Application.Current is { } app
           && app.TryGetResource(key, null, out object? value)
           && value is TimeSpan span
            ? span
            : fallback;

    /// <summary>从应用资源读取缓动令牌，缺失或类型不符时返回 null。</summary>
    private static Easing? ResolveEasing(string key)
        => Application.Current is { } app
           && app.TryGetResource(key, null, out object? value)
           && value is Easing easing
            ? easing
            : null;

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        // 先解除旧 ViewModel 的订阅，避免它继续驱动已失效的窗口布局。
        DetachViewModel();

        if (DataContext is not MainWindowViewModel vm)
            return;

        // 缓存控件引用（OnInitialized 中还未就绪）
        _imageListBorder = this.FindControl<Border>("ImageListBorder");
        _contentSplitter = this.FindControl<GridSplitter>("ContentSplitter");
        _navRail = this.FindControl<Border>("NavRail");

        var contentGrid = this.FindControl<Grid>("ContentGrid");
        if (contentGrid?.ColumnDefinitions.Count >= 4)
        {
            _navRailCol = contentGrid.ColumnDefinitions[0];
            _imageListCol = contentGrid.ColumnDefinitions[1];
            _splitterCol = contentGrid.ColumnDefinitions[2];
        }

        _viewModel = vm;
        vm.PropertyChanged += _viewModelPropertyChangedHandler;

        // 快捷键按平台生成（Ctrl / Command），并绑定到既有命令（不新增业务语义）。
        ConfigureKeyBindings(vm);
        // 菜单快捷键提示随平台设置。
        ConfigureMenuInputGestures();

        // 初始同步
        UpdateColumnWidths(vm.IsImageListVisible);
        UpdateResponsiveLayout(Bounds.Width);
    }

    /// <summary>
    /// 标准快捷键：设置 Ctrl/Cmd+,、打开目录 Ctrl/Cmd+O、导出 Ctrl/Cmd+E、取消 Esc、默认 Enter。
    /// 平台差异（design §2.5.3）：Windows 用 Control，macOS 用 Meta（Command）。Esc/Enter 用无修饰键。
    /// </summary>
    private void ConfigureKeyBindings(MainWindowViewModel vm)
    {
        KeyBindings.Clear();

        KeyModifiers primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

        // 三个主要命令复用既有 ViewModel 命令。
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.OemComma, primary), Command = vm.OpenSettingsCommand });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.O, primary), Command = vm.OpenRootFolderCommand });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.E, primary), Command = vm.ExportCurrentCommand });

        // 取消 / 默认：Esc 取消进行中的导出；Enter 为主窗口占位默认动作（无全局语义，避免误触发导出）。
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Escape), Command = vm.CancelCommand });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.Enter), Command = vm.DefaultCommand });
    }

    /// <summary>为「打开目录 / 导出当前 / 设置」菜单项设置随平台的快捷键提示文本。</summary>
    private void ConfigureMenuInputGestures()
    {
        KeyModifiers primary = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

        if (this.FindControl<MenuItem>("OpenFolderMenuItem") is { } openItem)
            openItem.InputGesture = new KeyGesture(Key.O, primary);
        if (this.FindControl<MenuItem>("ExportCurrentMenuItem") is { } exportItem)
            exportItem.InputGesture = new KeyGesture(Key.E, primary);
        if (this.FindControl<MenuItem>("SettingsMenuItem") is { } settingsItem)
            settingsItem.InputGesture = new KeyGesture(Key.OemComma, primary);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // 仅响应当前订阅的 ViewModel，且只关心图片列表可见性变化。
        if (_viewModel is { } vm && e.PropertyName == nameof(vm.IsImageListVisible))
            UpdateColumnWidths(vm.IsImageListVisible);
    }

    /// <summary>窄窗响应：窄屏使用图标导航，极窄时折叠导航；恢复宽度后回到完整导航。</summary>
    private void OnSizeChanged(object? sender, SizeChangedEventArgs e)
        => UpdateResponsiveLayout(e.NewSize.Width);

    private void UpdateResponsiveLayout(double width)
    {
        if (_navRailCol is null)
            return;

        // width<=0 视为尚未完成布局，不据此折叠。
        if (width <= 0)
            return;

        bool collapse = width > 0 && width < NarrowWidthThreshold;
        bool compact = !collapse && width < CompactNavigationThreshold;
        if (collapse == _navRailAutoCollapsed && compact == _navRailCompact)
            return;

        _navRailAutoCollapsed = collapse;
        _navRailCompact = compact;
        _navRailCol.Width = collapse
            ? new GridLength(0)
            : new GridLength(compact ? CompactNavigationWidth : ExpandedNavigationWidth);
        if (_navRail is not null)
        {
            _navRail.IsVisible = !collapse;
            if (compact && !_navRail.Classes.Contains("compact"))
                _navRail.Classes.Add("compact");
            else if (!compact)
                _navRail.Classes.Remove("compact");
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        // 关闭窗口时释放订阅并丢弃控件引用，避免窗口对象被 ViewModel 反向保留。
        DetachViewModel();
        _imageListBorder = null;
        _contentSplitter = null;
        _imageListCol = null;
        _splitterCol = null;
        _navRailCol = null;
        _navRail = null;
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

    /// <summary>Window 菜单「最小化」：调用窗口级 API 最小化。</summary>
    private void OnMinimizeClick(object? sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    /// <summary>Window 菜单「缩放」：在最大化与还原间切换。</summary>
    private void OnZoomClick(object? sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    /// <summary>Help 菜单「关于」：以轻量 Toast 呈现，避免新增对话框窗口（OQ-5 不改造自绘标题栏）。</summary>
    private void OnAboutClick(object? sender, RoutedEventArgs e)
        => ToastService.ShowSuccess("ImgLib — 图片水印工具", 5000);

    /// <summary>Help 菜单「帮助」：提示标准快捷键。</summary>
    private void OnHelpClick(object? sender, RoutedEventArgs e)
        => ToastService.ShowSuccess("快捷键：Ctrl/Cmd+O 打开目录，Ctrl/Cmd+E 导出，Ctrl/Cmd+, 设置", 5000);
}
