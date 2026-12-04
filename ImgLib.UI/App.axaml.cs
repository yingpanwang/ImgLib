using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ImgLib.UI.Services;
using ImgLib.UI.Services.Accessibility;
using ImgLib.UI.Services.Acrylic;
using ImgLib.UI.Services.Export;
using ImgLib.UI.ViewModels;
using ImgLib.UI.ViewModels.Design;
using Microsoft.Extensions.DependencyInjection;

namespace ImgLib.UI
{
    public partial class App : Application
    {
        /// <summary>应用级服务容器；保留引用以便退出时统一释放长期存活的单例订阅。</summary>
        private IServiceProvider? _serviceProvider;

        /// <summary>可访问性偏好服务（内部类型）；保留引用以在主题切换时重新下发降级资源。</summary>
        private PlatformAccessibilityPreferences? _accessibilityPreferences;

        /// <summary>主窗口亚克力协商服务；保留引用以便窗口关闭/应用退出时解除订阅。</summary>
        private IWindowAcrylicService? _windowAcrylicService;

        /// <summary>供各 Window 代码后置统一获取亚克力协商服务（含后续创建的对话框窗口）。</summary>
        internal static IWindowAcrylicService? GetWindowAcrylicService()
            => (Application.Current as App)?._serviceProvider?.GetService(typeof(IWindowAcrylicService)) as IWindowAcrylicService;

        public override void Initialize()
        {
            AvaloniaXamlLoader.Load(this);
        }

        public override void OnFrameworkInitializationCompleted()
        {
            // 启动期装配可访问性偏好：读取系统设置并向应用资源下发降级令牌（Reduce Motion/Transparency）。
            // 先于任何窗口创建，确保首帧即按降级策略呈现。
            InitializeAccessibilityPreferences();

            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.MainWindow = new MainWindow();

                var provider = ConfigureServices(desktop);
                _serviceProvider = provider;

                // 窗口级亚克力：主窗口创建后立即接线并启用。
                // 说明：此前 WindowAcrylicService 仅注册未 Attach，导致窗口始终保持不透明背景，
                // 功能层的 BackdropEffect 只能模糊实色背景，视觉上等同于“没有亚克力”。
                // 这里显式启用窗口级协商：Windows 11 优先 AcrylicBlur，确保出现真实背景模糊；
                // 不支持或用户开启 Reduce Transparency/High Contrast 时由状态机回退为不透明。
                _windowAcrylicService = provider.GetRequiredService<IWindowAcrylicService>();
                _windowAcrylicService.Attach(desktop.MainWindow);
                _windowAcrylicService.Enabled = true;

                var mvm = provider.GetRequiredService<MainWindowViewModel>();
                mvm.ParentWindow = desktop.MainWindow;
                mvm.InitializeNavigation();

                // 初始化全局 Toast 服务
                ToastService.Initialize(provider.GetRequiredService<ToastViewModel>());

                // 应用退出时统一释放单例 ViewModel 的 Messenger 订阅与计时器。
                desktop.Exit += OnDesktopExit;

                // mvm.ImgListBoxViewModel.PropertyChanged += (s, e) =>
                // {
                //     if (e.PropertyName == nameof(mvm.ImgListBoxViewModel.SelectedImgItem))
                //     {
                //         if (mvm.ImgListBoxViewModel.SelectedImgItem != null)
                //         {
                //             mvm.WatermarkDesignViewModel.Reset();
                //             mvm.WatermarkDesignViewModel.PreviewFilePath = mvm.ImgListBoxViewModel.SelectedImgItem.FilePath;
                //         }
                //     }
                // };

                desktop.MainWindow.DataContext = mvm;
            }

            base.OnFrameworkInitializationCompleted();
        }

        /// <summary>
        /// 初始化可访问性偏好服务：读取平台设置并把 Reduce Motion/Transparency 的降级令牌下发到应用资源；
        /// 订阅偏好变化与主题切换，及时重新下发（材质不透明回退需按当前外观解析 SurfaceOverlayBrush）。
        /// 服务本身为内部类型，不在公共 API 暴露。
        /// </summary>
        private void InitializeAccessibilityPreferences()
        {
            if (Application.Current is not { } application)
            {
                return;
            }

            var preferences = PlatformAccessibilityPreferences.CreateDefault();
            _accessibilityPreferences = preferences;

            // 首次下发：以当前实际主题解析材质不透明回退色。
            AccessibilityResourceApplicator.Apply(preferences, application.Resources, application.ActualThemeVariant);

            // 系统设置变化（用户切换减少动态/透明度）时重新下发。
            preferences.PreferencesChanged += (_, _) =>
                AccessibilityResourceApplicator.Apply(preferences, application.Resources, application.ActualThemeVariant);

            // 外观切换时材质不透明回退色需按新主题重新解析。
            application.ActualThemeVariantChanged += (_, _) =>
                AccessibilityResourceApplicator.Apply(preferences, application.Resources, application.ActualThemeVariant);
        }

        /// <summary>应用退出：释放长期存活单例的订阅，避免 Messenger 保留已退出对象。</summary>
        private void OnDesktopExit(object? sender, ControlledApplicationLifetimeExitEventArgs e)
        {
            if (_serviceProvider is not { } provider)
                return;

            // 设计视图模型持有的设置/预设列表单例与其生命周期一致，一并释放其消息订阅。
            if (provider.GetService(typeof(WatermarkDesignViewModel)) is WatermarkDesignViewModel design)
            {
                design.Dispose();
                design.WatermarkSettingsViewModel.Dispose();
                design.WatermarkSettingListViewModel.Dispose();
            }

            // Toast 单例需在界面线程清空集合并释放计时器；Dispose 内部会切回 UI 线程。
            if (provider.GetService(typeof(ToastViewModel)) is ToastViewModel toast)
                toast.Dispose();

            // 窗口级亚克力服务解除对主窗口属性的订阅。
            _windowAcrylicService?.Dispose();
            _windowAcrylicService = null;
        }

        private IServiceProvider ConfigureServices(IClassicDesktopStyleApplicationLifetime desktop)
        {
            var services = new ServiceCollection();

            // 注册 IStorageProvider（从主窗口的 TopLevel 获取）
            var topLevel = TopLevel.GetTopLevel(desktop.MainWindow);
            services.AddSingleton(topLevel!.StorageProvider);

            // ── 亚克力服务（B3）：默认通过 BackdropEffectAdapter 真实设置 BlurEffect；
            //    窗口级服务默认关闭（Enabled=false），本批不接入 MainWindow（B4 再接线）。
            //    可访问性偏好实例沿用启动期创建的同一对象，保证降级信号与窗口级协商同源。
            if (_accessibilityPreferences is not null)
            {
                services.AddSingleton<IAccessibilityPreferences>(_accessibilityPreferences);
            }

            services.AddSingleton<IAcrylicBackdrop, BackdropEffectAdapter>();
            services.AddSingleton<IAcrylicStateResolver, AcrylicStateResolver>();
            services.AddSingleton<AcrylicSurfaceBudget>();
            services.AddSingleton<IWindowAcrylicService>(sp => new WindowAcrylicService(
                sp.GetRequiredService<IAcrylicStateResolver>(),
                _accessibilityPreferences));


            // ── 单例 ViewModels ──
            services.AddSingleton<MainWindowViewModel>();
            services.AddSingleton<ImgListBoxViewModel>();

            services.AddSingleton<ToastViewModel>();
            services.AddSingleton<ExportProgressViewModel>();

            // 导出服务无跨批结果状态，可安全注册单例；处理器内部仍为每项创建独立原生资源。
            services.AddSingleton<IExportImageProcessor, SkiaExportImageProcessor>();
            services.AddSingleton<IImageExportService, ImageExportService>();

            services.AddSingleton<WatermarkDesignViewModel>();
            services.AddSingleton<GalleryViewModel>();
            services.AddSingleton<DebugViewModel>();
            services.AddSingleton<WatermarkSettingListViewModel>();
            services.AddSingleton<HistogramViewModel>();
            services.AddSingleton<SystemSettingsViewModel>(_ => SystemSettingsService.Current);
            services.AddSingleton<PreviewSettingsViewModel>(sp =>
                sp.GetRequiredService<SystemSettingsViewModel>().PreviewSettings);

            // ── 瞬态 ViewModels ──
            services.AddTransient<WatermarkSettingsViewModel>();
            services.AddTransient<SettingsWindowViewModel>();
            services.AddTransient<ExportDialogViewModel>();
            services.AddTransient<OpenFolderDialogViewModel>();

            return services.BuildServiceProvider();
        }
    }
}