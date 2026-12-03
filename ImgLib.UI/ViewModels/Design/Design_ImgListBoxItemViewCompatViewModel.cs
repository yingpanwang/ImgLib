using ImgLib.Models;

namespace ImgLib.UI.ViewModels.Design;

/// <summary>
/// 列表项设计时占位视图模型。
/// <para>
/// 使用随项目复制的相对占位图片（<c>DesignAssets/design-placeholder.png</c>），
/// 不引用任何开发者本机绝对路径；占位文件缺失时缩略图会安全降级为空，设计器仍可加载。
/// </para>
/// </summary>
internal partial class Design_ImgListBoxItemViewCompatViewModel : ImgListItemViewModel
{
    /// <summary>相对占位图片路径；不使用驱动器盘符或用户主目录。</summary>
    internal const string PlaceholderPath = "DesignAssets/design-placeholder.png";

    public Design_ImgListBoxItemViewCompatViewModel() : base(new PngFile(PlaceholderPath))
    {
    }
}
