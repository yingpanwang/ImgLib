namespace ImgLib.Tests.TestUtilities;

/// <summary>
/// 独占一个随机临时目录；释放时只清理本实例创建的目录，不触碰调用方的其他文件。
/// </summary>
public sealed class TemporaryDirectory : IDisposable
{
    private int _disposed;

    public TemporaryDirectory()
    {
        RootPath = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            $"ImgLib.Tests.{Guid.NewGuid():N}");
        Directory.CreateDirectory(RootPath);
    }

    public string RootPath { get; }

    public string GetFilePath(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        return System.IO.Path.Combine(RootPath, fileName);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        if (!Directory.Exists(RootPath))
            return;

        // Windows 上图像解码器/测试替身可能短暂持有文件句柄；有限重试避免清理阶段偶发失败，
        // 重试仍失败时保留目录而不让清理噪声掩盖真实断言结果（目录位于系统临时区）。
        const int maxAttempts = 10;
        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                Directory.Delete(RootPath, recursive: true);
                return;
            }
            catch (IOException) when (attempt < maxAttempts)
            {
                Thread.Sleep(100);
            }
            catch (UnauthorizedAccessException) when (attempt < maxAttempts)
            {
                Thread.Sleep(100);
            }
            catch (IOException)
            {
                return;
            }
            catch (UnauthorizedAccessException)
            {
                return;
            }
        }
    }
}
