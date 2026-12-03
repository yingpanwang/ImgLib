namespace ImgLib.UI.ViewModels.Design;

/// <summary>
/// 图片列表的设计时视图模型。
/// <para>
/// 构造期间不设置目录路径、不枚举磁盘，仅提供空集合占位，因此不依赖任何开发者本机目录，
/// 任意机器都能打开设计器预览。
/// </para>
/// </summary>
public sealed partial class Design_ImgListBoxViewModel : ImgListBoxViewModel
{
    public Design_ImgListBoxViewModel() : this(new WatermarkDesignViewModel(
        new WatermarkSettingsViewModel(),
        new HistogramViewModel(),
        new PreviewSettingsViewModel(),
        new WatermarkSettingListViewModel()))
    {
    }

    public Design_ImgListBoxViewModel(WatermarkDesignViewModel wdvm) : base(wdvm)
    {
        // 设计时使用空集合：不设置 Path，也不调用目录枚举，避免读取开发者本机文件。
    }
}
