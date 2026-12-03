using System;
using ImgLib.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace ImgLib.UI.Tests.TestUtilities;

/// <summary>
/// 主窗口测试工厂：构造可用的 <see cref="MainWindowViewModel"/>，供任务组 4 的菜单/快捷键/
/// 导航/侧边栏等 Headless 用例复用。仅填充菜单与导航所需的命令与集合，避免引入导出/主题等重依赖。
/// </summary>
internal static class MainWindowTestFactory
{
    /// <summary>共享的空服务容器（不需要真实对话框/导出服务，仅占位）。</summary>
    private static readonly IServiceProvider EmptyProvider = new ServiceCollection().BuildServiceProvider();

    /// <summary>
    /// 创建主窗口 ViewModel。未显式提供的子 ViewModel 以 null 占位——菜单/导航/标题/侧边栏用例
    /// 不触碰这些子对象的业务逻辑，从而保持用例轻量且不依赖文件系统。
    /// </summary>
    public static MainWindowViewModel CreateViewModel(
        ExportProgressViewModel? exportProgress = null,
        ImgListBoxViewModel? imgListBox = null,
        ToastViewModel? toast = null,
        WatermarkDesignViewModel? watermarkDesign = null,
        GalleryViewModel? gallery = null,
        DebugViewModel? debug = null)
    {
        return new MainWindowViewModel(
            null!,
            EmptyProvider,
            imgListBox!,
            toast!,
            exportProgress ?? new ExportProgressViewModel(),
            watermarkDesign!,
            gallery!,
            debug!);
    }
}
