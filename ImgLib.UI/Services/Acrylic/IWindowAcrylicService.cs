using System;
using Avalonia;
using Avalonia.Controls;

namespace ImgLib.UI.Services.Acrylic;

/// <summary>
/// 窗口级亚克力协商服务：按平台生成有序回退链、订阅实际级别变化、全屏自适应。
/// 服务实例由 DI/App 持有，应用退出时通过 <see cref="IDisposable"/> 解除窗口订阅。
/// 主窗口在启动时显式启用；不支持的平台或可访问性降级信号下自动回退为不透明。
/// </summary>
internal interface IWindowAcrylicService : IDisposable
{
    /// <summary>窗口级亚克力开关（默认 false）。设置时立即重新协商。</summary>
    bool Enabled { get; set; }

    /// <summary>当前解析出的渲染状态（供视图/测试读取）。</summary>
    AcrylicRenderState Current { get; }

    /// <summary>绑定窗口并订阅级别/状态变化；重复调用会先解绑旧窗口。</summary>
    void Attach(Window window);

    /// <summary>解绑窗口与事件订阅。</summary>
    void Detach();

    /// <summary>重新解析并应用当前状态（外部信号变化时调用）。</summary>
    void ReEvaluate();
}
