using System.Globalization;

namespace ImgLib.UI.ViewModels;

/// <summary>
/// RGB直方图数据模型
/// </summary>
public class HistogramData
{
    public string RPath { get; set; } = string.Empty;
    public string GPath { get; set; } = string.Empty;
    public string BPath { get; set; } = string.Empty;
    public bool IsEmpty => string.IsNullOrEmpty(RPath) && string.IsNullOrEmpty(GPath) && string.IsNullOrEmpty(BPath);
}

/// <summary>
/// 直方图视图模型
/// </summary>
public partial class HistogramViewModel : ViewModelBase
{
    /// <summary>单次直方图计算允许的采样像素上限（NFR-PERF-004）。</summary>
    internal const long MaxSamplePixels = 1_000_000;

    [ObservableProperty]
    private HistogramData histogramData = new();

    [ObservableProperty]
    private bool isLoading = false;

    [ObservableProperty]
    private string? imageFilePath;

    /// <summary>当前代次的取消源；每次路径变化都会整体替换。</summary>
    private CancellationTokenSource? _cts;

    /// <summary>请求代次，只增不减；旧请求无论成功/失败/取消都不得再提交状态。</summary>
    private int _generation;

    /// <summary>最近一次后台计算任务；供测试精确等待完成，避免以固定延时时序同步。</summary>
    private Task _histogramTask = Task.CompletedTask;
    internal Task HistogramCompletionForTests => _histogramTask;

    /// <summary>
    /// 测试专用：注入可控的直方图计算实现，用于验证乱序完成、失败与取消终态。
    /// </summary>
    internal Func<string, CancellationToken, Task<HistogramData>>? HistogramComputerForTests { get; set; }

    /// <summary>
    /// 测试专用：记录实际执行完整像素遍历的托管线程 id，用于验证遍历不在 UI 线程发生。
    /// </summary>
    internal static Action<int>? ComputationThreadObserverForTests { get; set; }

    /// <summary>
    /// 内部计算产物：除对外路径外额外保留三通道计数、实际采样点数和步长，
    /// 供有界采样回归测试精确断言；仅在测试程序集内可见，不进入公共契约。
    /// </summary>
    internal sealed class HistogramComputationResult
    {
        public required int[] RHistogram { get; init; }
        public required int[] GHistogram { get; init; }
        public required int[] BHistogram { get; init; }
        public required int SampleCount { get; init; }
        public required int Step { get; init; }
        public required HistogramData Data { get; init; }
    }

    partial void OnImageFilePathChanged(string? value)
    {
        LoadHistogram(value);
    }

    /// <summary>
    /// 加载直方图。每次路径变化（含空路径）都会先取消并释放旧请求，再以新代次启动计算。
    /// </summary>
    public void LoadHistogram(string? filePath)
    {
        // 先取消并释放上一次请求；旧任务即使晚完成也只能被丢弃
        var previous = _cts;
        _cts = null;
        previous?.Cancel();
        previous?.Dispose();

        var generation = unchecked(++_generation);

        // 空路径或文件不存在：不启动后台任务，直接结束加载并清空数据
        if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
        {
            HistogramData = new HistogramData();
            IsLoading = false;
            return;
        }

        var cts = new CancellationTokenSource();
        _cts = cts;
        // 局部捕获路径与 token，避免旧任务读到新请求的共享字段
        var path = filePath;
        var token = cts.Token;

        HistogramData = new HistogramData();
        IsLoading = true;

        // 不把 token 交给 Task.Run：即使请求在启动前被取消，也要进入任务内部按代次完成终态处理
        _histogramTask = Task.Run(() => CalculateHistogramAsync(path, token, generation));
    }

    /// <summary>
    /// 后台计算直方图；只产生不可变数据，UI 提交统一在 Post 内复核代次。
    /// </summary>
    private async Task CalculateHistogramAsync(string filePath, CancellationToken cancellationToken, int generation)
    {
        try
        {
            HistogramData data;
            var computer = HistogramComputerForTests;
            if (computer is not null)
            {
                data = await computer(filePath, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                data = ComputeHistogram(filePath, cancellationToken);
            }

            if (cancellationToken.IsCancellationRequested)
                return;

            // 后台只返回不可变数据；真正的状态提交在 UI 线程内再次复核代次与 token
            Dispatcher.UIThread.Post(() =>
            {
                if (generation != _generation || cancellationToken.IsCancellationRequested)
                    return; // 旧结果直接丢弃，不覆盖新图片数据或加载状态

                HistogramData = data;
                IsLoading = false;
            });
        }
        catch (OperationCanceledException)
        {
            // 取消不是失败：不记录错误、不通知；终态交由 finally 按代次处理
        }
        catch (Exception ex)
        {
            ReportFailure(generation, filePath, ex);
        }
        finally
        {
            // 仅当前代次允许结束加载，旧任务的 finally 不得干扰新请求
            Dispatcher.UIThread.Post(() =>
            {
                if (generation == _generation)
                    IsLoading = false;
            });
        }
    }

    /// <summary>
    /// 当前代次失败：清空不可用数据、记录并通知，结束加载；旧代次失败不得影响新图片。
    /// </summary>
    private void ReportFailure(int generation, string filePath, Exception ex)
    {
        Debug.WriteLine($"[HistogramViewModel] 直方图计算失败({filePath}): {ex.Message}");

        Dispatcher.UIThread.Post(() =>
        {
            if (generation != _generation)
                return;

            HistogramData = new HistogramData();
            IsLoading = false;
            ToastService.ShowError($"直方图计算失败: {ex.Message}");
        });
    }

    /// <summary>
    /// 同步计算直方图（在后台线程调用）。返回对外路径数据；采样细节由内部核心方法提供。
    /// </summary>
    private static HistogramData ComputeHistogram(string filePath, CancellationToken cancellationToken)
        => ComputeHistogramCore(filePath, cancellationToken).Data;

    /// <summary>
    /// 有界采样核心：先读头部尺寸，优先缩放解码；缩放不可用时完整解码并保守步长采样，
    /// 实际采样点始终不超过 <see cref="MaxSamplePixels"/>。三通道共用同一归一化最大值。
    /// </summary>
    internal static HistogramComputationResult ComputeHistogramCore(string filePath, CancellationToken cancellationToken)
    {
        // 记录执行遍历的线程，便于回归测试验证不在 UI 线程进行完整像素遍历。
        ComputationThreadObserverForTests?.Invoke(Environment.CurrentManagedThreadId);

        using var stream = File.OpenRead(filePath);
        using var codec = SKCodec.Create(stream);
        if (codec is null)
            throw new InvalidDataException("无法解码图像：" + filePath);

        SKImageInfo header = codec.Info;
        long width = header.Width;
        long height = header.Height;
        if (width <= 0 || height <= 0)
            throw new InvalidDataException("无效图像尺寸：" + filePath);

        cancellationToken.ThrowIfCancellationRequested();

        // 以 long 计算像素量并规划保守步长；目标缩放尺寸即为各维 ceil(尺寸/步长)
        int step = ComputeSampleStep(width, height);
        long targetWidth = CeilDiv(width, step);
        long targetHeight = CeilDiv(height, step);

        var targetInfo = new SKImageInfo(
            (int)Math.Max(1, targetWidth),
            (int)Math.Max(1, targetHeight),
            SKColorType.Rgba8888,
            SKAlphaType.Premul);

        // 优先请求缩放解码，避免对超大图做完整解码；个别 codec 不支持缩放会返回 null 或抛异常，均走兼容回退
        SKBitmap? scaled = null;
        try
        {
            scaled = SKBitmap.Decode(codec, targetInfo);
        }
        catch (Exception)
        {
            scaled = null;
        }

        if (scaled is not null && scaled.Width == targetInfo.Width && scaled.Height == targetInfo.Height)
        {
            using (scaled)
            {
                int[] scaledCounts = CountPixels(scaled, cancellationToken);
                return BuildResult(scaledCounts, step, sampleCount: scaled.Width * scaled.Height);
            }
        }

        // 兼容回退：完整解码后按保守步长采样，真实遍历点仍受预算约束
        scaled?.Dispose();
        cancellationToken.ThrowIfCancellationRequested();

        using var full = SKBitmap.Decode(filePath);
        if (full is null)
            throw new InvalidDataException("无法解码图像：" + filePath);

        int fallbackStep = ComputeSampleStep(full.Width, full.Height);
        int[] sampledCounts = CountPixelsSampled(full, fallbackStep, cancellationToken);
        long sampledWidth = CeilDiv(full.Width, fallbackStep);
        long sampledHeight = CeilDiv(full.Height, fallbackStep);
        return BuildResult(sampledCounts, fallbackStep, sampleCount: (int)(sampledWidth * sampledHeight));
    }

    /// <summary>
    /// 以缩放后位图的整幅像素缓冲统计三通道直方图，避免逐点高成本访问。
    /// </summary>
    private static int[] CountPixels(SKBitmap bitmap, CancellationToken cancellationToken)
    {
        int[] counts = new int[256 * 3];

        // 一次性取整幅像素数组（缩放后规模已受预算约束），按行连续读取
        SKColor[] pixels = bitmap.Pixels;
        for (int i = 0; i < pixels.Length; i++)
        {
            // 大图分段检查取消，避免长时间不响应
            if ((i & 0x3FFF) == 0)
                cancellationToken.ThrowIfCancellationRequested();

            SKColor color = pixels[i];
            counts[color.Red]++;
            counts[256 + color.Green]++;
            counts[512 + color.Blue]++;
        }

        return counts;
    }

    /// <summary>
    /// 完整解码回退时的保守步长采样，按 <c>ceil(width/step)*ceil(height/step)</c> 实际点数遍历。
    /// </summary>
    private static int[] CountPixelsSampled(SKBitmap bitmap, int step, CancellationToken cancellationToken)
    {
        int[] counts = new int[256 * 3];
        int width = bitmap.Width;
        int height = bitmap.Height;

        for (int y = 0; y < height; y += step)
        {
            cancellationToken.ThrowIfCancellationRequested();

            for (int x = 0; x < width; x += step)
            {
                SKColor color = bitmap.GetPixel(x, y);
                counts[color.Red]++;
                counts[256 + color.Green]++;
                counts[512 + color.Blue]++;
            }
        }

        return counts;
    }

    /// <summary>
    /// 计算保守采样步长：初始按预算估计，再以实际 <c>ceil(width/step)*ceil(height/step)</c> 复核并递增，
    /// 直到采样点数不超过 <see cref="MaxSamplePixels"/>。
    /// </summary>
    private static int ComputeSampleStep(long width, long height)
    {
        if (width <= 0 || height <= 0)
            return 1;

        long pixelCount = width * height; // long 计算，避免千万像素级乘积的 Int32 溢出
        if (pixelCount <= MaxSamplePixels)
            return 1;

        long step = (long)Math.Sqrt(pixelCount / (double)MaxSamplePixels);
        if (step < 1)
            step = 1;

        while (SampleCountOf(width, height, step) > MaxSamplePixels)
            step++;

        return (int)step;
    }

    private static long SampleCountOf(long width, long height, long step)
        => CeilDiv(width, step) * CeilDiv(height, step);

    private static long CeilDiv(long value, long divisor)
        => (value + divisor - 1) / divisor;

    /// <summary>由三通道计数构建不可变结果：三通道共用同一归一化最大值。</summary>
    private static HistogramComputationResult BuildResult(int[] combinedCounts, int step, int sampleCount)
    {
        var r = new int[256];
        var g = new int[256];
        var b = new int[256];
        Array.Copy(combinedCounts, 0, r, 0, 256);
        Array.Copy(combinedCounts, 256, g, 0, 256);
        Array.Copy(combinedCounts, 512, b, 0, 256);

        int maxValue = new[] { r.Max(), g.Max(), b.Max() }.Max();

        var data = new HistogramData
        {
            RPath = GenerateHistogramPath(r, maxValue),
            GPath = GenerateHistogramPath(g, maxValue),
            BPath = GenerateHistogramPath(b, maxValue)
        };

        return new HistogramComputationResult
        {
            RHistogram = r,
            GHistogram = g,
            BHistogram = b,
            SampleCount = sampleCount,
            Step = step,
            Data = data
        };
    }

    /// <summary>
    /// 生成直方图 SVG 路径字符串。所有坐标显式使用不变区域与固定 F1，
    /// 保证在逗号小数区域（如 fr-FR/de-DE）与点号小数区域产出完全一致的合法路径。
    /// </summary>
    internal static string GenerateHistogramPath(int[] histogram, int maxValue)
    {
        if (maxValue <= 0)
            return string.Empty;

        const double width = 1000;
        const double height = 1000;

        var builder = new StringBuilder();

        // 起始点 (左下角)
        builder.Append("M 0,").Append(FormatCoordinate(height)).Append(' ');

        // 生成路径点
        for (int i = 0; i < 256; i++)
        {
            double x = (i / 255.0) * width;
            double y = height - (histogram[i] / (double)maxValue) * height;
            builder.Append("L ")
                .Append(FormatCoordinate(x))
                .Append(',')
                .Append(FormatCoordinate(y))
                .Append(' ');
        }

        // 闭合路径到右下角
        builder.Append("L ")
            .Append(FormatCoordinate(width))
            .Append(',')
            .Append(FormatCoordinate(height))
            .Append(" Z");

        return builder.ToString();
    }

    /// <summary>固定使用不变区域与 F1 格式，与当前线程区域无关。</summary>
    private static string FormatCoordinate(double value)
        => value.ToString("F1", CultureInfo.InvariantCulture);
}
