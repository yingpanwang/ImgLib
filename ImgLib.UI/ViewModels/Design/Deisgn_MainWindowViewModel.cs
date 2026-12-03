using Avalonia.Platform.Storage;

namespace ImgLib.UI.ViewModels.Design;

/// <summary>
/// 旧拼写的主窗口设计时视图模型（公共兼容入口，保留至下一个主版本）。
/// <para>
/// 仅为兼容既有引用而保留；新代码请使用拼写正确的 <see cref="Design_MainWindowViewModel"/>。
/// 两者共享同一设计时数据行为，且都不依赖开发者本机绝对路径。
/// </para>
/// </summary>
public sealed partial class Deisgn_MainWindowViewModel : MainWindowViewModel
{
    public Deisgn_MainWindowViewModel(IStorageProvider storageProvider, WatermarkDesignViewModel wdvm)
        : base(storageProvider, null!, null!, null!, null!, null!, null!, null!)
    {
        // 使用空集合的设计时列表，避免设计器预览读取开发者本机文件。
        ImgListBoxViewModel = new Design_ImgListBoxViewModel(wdvm);
    }
}
