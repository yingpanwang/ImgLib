using System.Runtime.InteropServices;
using System.Text;

namespace ImgLib.AotSmoke;

/// <summary>
/// Native AOT Smoke 宿主入口。
/// 在干净临时目录内依序验证生产组件的真实文件与图像行为；任一步失败最终以非零退出码结束。
/// 该宿主仅用于验证，不属于 ImgLib.UI 产品包。
/// </summary>
internal static class Program
{
    /// <summary>进程入口：设置 UTF-8 控制台输出以确保中文断言日志在 Windows 控制台可读。</summary>
    public static async Task<int> Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = Encoding.UTF8;
        }
        catch (Exception)
        {
            // 某些无控制台环境下设置编码会失败；不影响断言逻辑，忽略即可。
        }

        return await SmokeProgram.RunAsync().ConfigureAwait(false);
    }
}

/// <summary>Smoke 场景编排：组织有序步骤、环境信息与退出码。</summary>
internal static class SmokeProgram
{
    public static async Task<int> RunAsync()
    {
        Console.WriteLine("========== ImgLib Native AOT Smoke ==========");
        Console.WriteLine($"运行时描述     : {RuntimeInformation.FrameworkDescription}");
        Console.WriteLine($"操作系统        : {RuntimeInformation.OSDescription}");
        Console.WriteLine($"处理器架构      : {RuntimeInformation.OSArchitecture} / {RuntimeInformation.ProcessArchitecture}");
        Console.WriteLine($"运行时 RID       : {RuntimeInformation.RuntimeIdentifier}");
        Console.WriteLine($"进程内存上限    : {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes} 字节");
        Console.WriteLine($"是否自包含/AOT  : {IsNativeAot()}");
        Console.WriteLine("=============================================");

        // 每次运行使用全新唯一临时目录，确保不遗留、不复用上一次的状态。
        string root = Path.Combine(
            Path.GetTempPath(),
            "imglib-aot-smoke-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Console.WriteLine($"临时根目录      : {root}");

        var runner = new SmokeRunner();

        try
        {
            await runner.StepAsync("1. 自定义 EXIF 映射与非法 JSON 回退", () => ExifMappingScenario.RunAsync(root)).ConfigureAwait(false);
            await runner.StepAsync("2. Nikon 字段与模板格式化", () => NikonMetadataScenario.RunAsync(root)).ConfigureAwait(false);
            await runner.StepAsync("3. 零虚化 JPEG 背景非黑", () => ExportScenario.RunZeroBlurJpegAsync(root)).ConfigureAwait(false);
            await runner.StepAsync("4. PNG/JPEG 20/95 实际编码", () => ExportScenario.RunFormatsQualityAsync(root)).ConfigureAwait(false);
            await runner.StepAsync("5. 同名不同扩展批量输出不覆盖", () => ExportScenario.RunSameNameBatchAsync(root)).ConfigureAwait(false);
            await runner.StepAsync("6. 损坏图片失败不计成功", () => ExportScenario.RunCorruptFailureAsync(root)).ConfigureAwait(false);
            await runner.StepAsync("7. 已开始项取消与计数守恒", () => CancellationScenario.RunAsync(root)).ConfigureAwait(false);
            await runner.StepAsync("8. 临时文件清理与活动数归零", () => ExportScenario.RunTempCleanupAsync(root)).ConfigureAwait(false);
            await runner.StepAsync("9. 设置只读安装目录与迁移", () => SettingsScenario.RunAsync(root)).ConfigureAwait(false);
        }
        finally
        {
            // 尽力清理整个临时根目录；失败只记录，不影响最终结果。
            TryCleanup(root);
        }

        return runner.Finish();
    }

    /// <summary>Native AOT 产物中不存在 JIT，可通过运行时特征粗判；仅用于日志展示。</summary>
    private static bool IsNativeAot()
    {
        // 反射仅在极少数诊断场景：这里通过已发布编译特征判断即可，避免依赖额外 API。
        return !System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported;
    }

    private static void TryCleanup(string root)
    {
        try
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
            Console.WriteLine("[清理] 已删除临时根目录。");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[清理][警告] 临时目录删除失败（{root}）：{ex.Message}");
        }
    }
}
