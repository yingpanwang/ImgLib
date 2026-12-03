namespace ImgLib.UI.Tests.TestUtilities;

/// <summary>
/// 集中测试防挂死边界；异步状态同步由 AsyncGate 控制，而不是用固定延时猜测完成顺序。
/// </summary>
public static class UiTestDefaults
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
}
