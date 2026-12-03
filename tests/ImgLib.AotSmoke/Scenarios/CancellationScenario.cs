using System.Diagnostics;
using ImgLib.UI.Services.Export;

namespace ImgLib.AotSmoke;

/// <summary>
/// 场景 7：受控处理器验证"已开始项取消"，以及取消后计数守恒与活动数归零。
/// 通过确定性的启动门闩同步，避免使用任意长 Task.Delay 代替状态同步。
/// </summary>
internal static class CancellationScenario
{
    public static async Task RunAsync(string root)
    {
        string dir = Path.Combine(root, "cancel");
        string outDir = Path.Combine(dir, "out");
        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(outDir);

        // 20 个来源仅用于形成批次规模，受控处理器不会真正读取文件。
        string[] sources = Enumerable.Range(0, 20)
            .Select(i => Path.Combine(dir, $"photo{i:00}.jpg"))
            .ToArray();

        var processor = new BlockingProcessor();
        var service = new ImageExportService(processor);
        var progress = new ProgressCollector();

        var request = new ExportBatchRequest(
            sources,
            outDir,
            new ExportSettingsSnapshot(ExportFormat.Jpeg, 90, new ImageGenerateOption(1f) { BlurSigma = 0f }));

        using var cts = new CancellationTokenSource();
        var stopwatch = Stopwatch.StartNew();

        Task<ExportBatchSummary> batchTask = service.ExportBatchAsync(request, progress, cts.Token);

        // 确定性等待至少 2 个 worker 已进入处理器（并发上限为 2），再触发取消。
        bool started = await processor.WaitForTwoStartedAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        SmokeRunner.Require(started, "在 5 秒内未观察到已开始的处理项。");

        cts.Cancel();

        ExportBatchSummary summary;
        try
        {
            summary = await batchTask.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new SmokeAssertionException("批量取消未在 5 秒内进入终态（疑似挂死）。");
        }

        stopwatch.Stop();
        SmokeRunner.Require(
            stopwatch.Elapsed < TimeSpan.FromSeconds(2),
            $"取消未在 2 秒内进入本地终态，实际耗时 {stopwatch.Elapsed.TotalMilliseconds:F0} 毫秒。");

        // 计数守恒：总数 = 成功 + 失败 + 取消，且已开始项全部计入取消而非失败。
        SmokeRunner.Require(summary.Total == 20, $"批量总数应为 20，实际 {summary.Total}。");
        SmokeRunner.Require(summary.Failed == 0, $"取消不应产生失败项，实际失败 {summary.Failed}。");
        SmokeRunner.Require(summary.Succeeded == 0, $"取消不应产生成功项，实际成功 {summary.Succeeded}。");
        SmokeRunner.Require(summary.Cancelled == 20, $"全部项应记为取消，实际取消 {summary.Cancelled}。");
        SmokeRunner.Require(processor.StartedCount >= 2, $"应有至少 2 个项已开始处理，实际 {processor.StartedCount}。");

        // 终态进度活动数必须归零。
        ExportProgressSnapshot last = progress.Last;
        SmokeRunner.Require(last.Total == 20, $"终态进度总数应为 20，实际 {last.Total}。");
        SmokeRunner.Require(last.Active == 0, $"终态活动数应归零，实际 {last.Active}。");

        Console.WriteLine(
            $"[信息] 已开始 {processor.StartedCount} 项在 {stopwatch.Elapsed.TotalMilliseconds:F0} 毫秒内进入取消终态；" +
            $"总计 {summary.Total}、取消 {summary.Cancelled}、失败 {summary.Failed}、活动 {last.Active}。");
    }

    /// <summary>受控处理器：记录已开始数量，并在取消令牌触发时抛出取消异常。</summary>
    private sealed class BlockingProcessor : IExportImageProcessor
    {
        private readonly TaskCompletionSource _twoStarted =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _started;

        public int StartedCount => Volatile.Read(ref _started);

        public async Task<ExportItemResult> ProcessAsync(ExportItemRequest request, CancellationToken cancellationToken)
        {
            int started = Interlocked.Increment(ref _started);
            if (started >= 2)
                _twoStarted.TrySetResult();

            // 无限等待取消信号；被取消时抛 OperationCanceledException，由调度器结算为取消。
            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            return ExportItemResult.Success(request);
        }

        public async Task<bool> WaitForTwoStartedAsync(TimeSpan timeout)
        {
            Task completed = await Task.WhenAny(_twoStarted.Task, Task.Delay(timeout)).ConfigureAwait(false);
            return completed == _twoStarted.Task;
        }
    }

    /// <summary>线程安全的进度收集器，保留最后一次快照。</summary>
    private sealed class ProgressCollector : IProgress<ExportProgressSnapshot>
    {
        private readonly object _gate = new();
        private ExportProgressSnapshot _last;

        public ExportProgressSnapshot Last
        {
            get { lock (_gate) return _last; }
        }

        public void Report(ExportProgressSnapshot value)
        {
            lock (_gate) _last = value;
        }
    }
}
