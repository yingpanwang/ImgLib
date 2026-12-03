using System;
using Avalonia.Data.Converters;
using ImgLib.UI.Views.Shared;

namespace ImgLib.UI.Converters;

/// <summary>
/// 统一状态视图（<see cref="StateView"/>）模式转换器。
/// <para>
/// 用途：把 <see cref="StateMode"/> 枚举转换为对应子面板的可见性布尔值。
/// 为什么用转换器而非代码后置属性：<c>Mode</c> 是 <c>StyledProperty</c>，模式变化时绑定会自动重新求值，
/// 无需在视图层手工维护 <c>INotifyPropertyChanged</c>，也避免引入运行期反射或额外可写状态。
/// </para>
/// <para>
/// 说明：仅做纯函数枚举判定，AOT/裁剪安全；空/加载/错误三态的“非仅颜色”语义由各自面板的
/// 矢量图标 + 主次文案 + 引导动作共同承载（spec §5.15.4 / §7.8）。
/// </para>
/// </summary>
public static class StateModeConverters
{
    /// <summary>空状态：邀请下一步。</summary>
    public static readonly IValueConverter IsEmpty =
        new FuncValueConverter<StateMode, bool>(mode => mode == StateMode.Empty);

    /// <summary>加载状态：即时出现、静态可退化。</summary>
    public static readonly IValueConverter IsLoading =
        new FuncValueConverter<StateMode, bool>(mode => mode == StateMode.Loading);

    /// <summary>错误状态：含重试入口。</summary>
    public static readonly IValueConverter IsError =
        new FuncValueConverter<StateMode, bool>(mode => mode == StateMode.Error);
}
