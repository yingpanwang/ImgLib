using Avalonia.Controls;

namespace ImgLib.UI.Services.Acrylic;

/// <summary>
/// 窗口亚克力统一接入助手：所有对话框在主窗口之后创建，直接从前台 App 服务容器获取
/// 同一个 <see cref="IWindowAcrylicService"/> 实例并绑定，实现全应用窗口材质一致。
/// 说明：主窗口由 App 在启动阶段显式绑定；本助手用于其余 Window（设置、导出、预设、文件夹选择）。
/// </summary>
internal static class AcrylicWindowAttachment
{
    /// <summary>在窗口初始化前配置平台窗口框架，避免原生标题栏先参与首次布局。</summary>
    public static void ConfigurePlatformDecorations(Window window)
    {
        if (window is not null && OperatingSystem.IsWindows())
        {
            window.WindowDecorations = WindowDecorations.BorderOnly;
            window.ExtendClientAreaToDecorationsHint = true;
        }
    }

    /// <summary>将窗口绑定到应用级亚克力服务并启用；重复调用安全（服务内部按窗口去重）。</summary>
    public static void Attach(Window window)
    {
        if (window is null)
        {
            return;
        }

        if (Avalonia.Application.Current is not global::ImgLib.UI.App app)
        {
            return;
        }

        if (global::ImgLib.UI.App.GetWindowAcrylicService() is not { } service)
        {
            return;
        }

        service.Attach(window);
        service.Enabled = true;
    }
}
