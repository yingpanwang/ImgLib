using Avalonia.Controls;

namespace ImgLib.UI.Views.Compatibility;

/// <summary>
/// 旧拼写保存命令的 XAML 编译绑定夹具。保持 internal 以避免扩大公共 API 承诺，
/// 仅用于证明旧绑定入口仍可被 Avalonia 编译绑定校验通过。
/// </summary>
internal partial class LegacyWatermarkSaveBindings : UserControl
{
    public LegacyWatermarkSaveBindings()
    {
        InitializeComponent();
    }
}
