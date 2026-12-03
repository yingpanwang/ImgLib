using System;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace ImgLib.UI.Converters;

/// <summary>
/// 导航图标转换器：<see cref="ImgLib.UI.Models.NavigationItem.Icon"/> 保存的是“语义图标资源键”
/// （如 <c>IconBrush</c>/<c>IconImage</c>/<c>IconExport</c>/<c>IconWrench</c>），此处按键解析为
/// <see cref="Geometry"/>（来自 Themes/Icons.axaml 的 StreamGeometry）。
/// <para>
/// 说明：
/// 1) 仅做资源字典按键查找（非反射），AOT/裁剪安全；缺失图标返回 null 且不抛异常，
///    便于 Headless 测试在未加载主题资源时仍能安全渲染导航。
/// 2) 保持 <see cref="ImgLib.UI.Models.NavigationItem.Key"/> 语义不变，仅改变图标呈现来源。
/// </para>
/// </summary>
public static class IconConverters
{
    /// <summary>图标资源键 → Geometry。解析失败返回 null（不抛异常）。</summary>
    public static readonly IValueConverter KeyToGeometry = new FuncValueConverter<string?, Geometry?>(key =>
    {
        if (string.IsNullOrWhiteSpace(key))
            return null;

        if (Application.Current is { } app
            && app.TryGetResource(key, null, out object? value)
            && value is Geometry geometry)
        {
            return geometry;
        }

        return null;
    });
}
