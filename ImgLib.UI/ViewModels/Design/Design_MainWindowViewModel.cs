using Avalonia.Platform.Storage;

namespace ImgLib.UI.ViewModels.Design;

/// <summary>
/// 主窗口设计时视图模型（拼写修正后的正式类型）。
/// <para>
/// 仅服务于 Avalonia 设计器/预览器：构造期间不访问任何开发者本机绝对路径，也不枚举磁盘目录，
/// 因此任意干净机器都能加载设计视图。对外兼容入口仍为 <see cref="Deisgn_MainWindowViewModel"/>，
/// 其保留至下一个主版本。
/// </para>
/// </summary>
internal sealed class Design_MainWindowViewModel : MainWindowViewModel
{
    public Design_MainWindowViewModel(IStorageProvider storageProvider, WatermarkDesignViewModel wdvm)
        : base(storageProvider, null!, null!, null!, null!, null!, null!, null!)
    {
        // 使用空集合的设计时列表，避免设计器预览读取开发者本机文件。
        ImgListBoxViewModel = new Design_ImgListBoxViewModel(wdvm);
    }
}
