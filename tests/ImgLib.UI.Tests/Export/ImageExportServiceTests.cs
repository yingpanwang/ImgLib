using ImgLib.Tests.TestUtilities;
using ImgLib.UI.Services.Export;
using ImgLib.UI.Tests.TestDoubles;
using ImgLib.UI.Tests.TestUtilities;

namespace ImgLib.UI.Tests.Export;

public sealed class ImageExportServiceTests
{
    [Fact]
    public async Task MixedSuccessAndFailureHaveConservedCounts()
    {
        using var temp = new TemporaryDirectory();
        var processor = new ControllableExportImageProcessor((request, _) =>
            request.SourcePath.Contains("bad", StringComparison.OrdinalIgnoreCase)
                ? throw new InvalidOperationException("损坏图片")
                : Task.FromResult(ExportItemResult.Success(request)));
        var service = new ImageExportService(processor);
        var progress = new RecordingExportProgress();

        ExportBatchSummary summary = await service.ExportBatchAsync(
            CreateRequest(temp, "one.jpg", "bad.jpg", "two.png", "three.jpg"),
            progress,
            CancellationToken.None).WaitAsync(UiTestDefaults.Timeout);

        Assert.Equal(4, summary.Total);
        Assert.Equal(3, summary.Succeeded);
        Assert.Equal(1, summary.Failed);
        Assert.Equal(0, summary.Cancelled);
        Assert.Equal(summary.Total, summary.Succeeded + summary.Failed + summary.Cancelled);
        Assert.Equal(0, processor.Active);
        Assert.Equal(0, progress.Last.Active);
        Assert.Equal(0, progress.Last.Pending);
    }

    [Fact]
    public async Task CancellationWaitsForStartedItemsAndCountsMixedTerminalsOnce()
    {
        using var temp = new TemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        var hold = new AsyncGate();
        var cleanup = new AsyncGate();
        var holdsStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanupsStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int started = 0;
        int holding = 0;
        int cleaning = 0;

        var processor = new ControllableExportImageProcessor(async (request, token) =>
        {
            Interlocked.Increment(ref started);
            if (request.SourcePath.Contains("bad", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("普通失败");

            if (!request.SourcePath.Contains("hold", StringComparison.OrdinalIgnoreCase))
                return ExportItemResult.Success(request);

            if (Interlocked.Increment(ref holding) == 2)
                holdsStarted.TrySetResult();

            try
            {
                await hold.WaitAsync(UiTestDefaults.Timeout, token);
                return ExportItemResult.Success(request);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                if (Interlocked.Increment(ref cleaning) == 2)
                    cleanupsStarted.TrySetResult();

                // 在清理门闩释放前，服务不得提前返回最终汇总。
                await cleanup.WaitAsync(UiTestDefaults.Timeout);
                throw;
            }
        });
        var service = new ImageExportService(processor);
        var progress = new RecordingExportProgress();

        Task<ExportBatchSummary> export = service.ExportBatchAsync(
            CreateRequest(temp, "done.jpg", "bad.jpg", "hold-a.jpg", "hold-b.jpg", "queued.jpg"),
            progress,
            cancellation.Token);
        await holdsStarted.Task.WaitAsync(UiTestDefaults.Timeout);

        cancellation.Cancel();
        await cleanupsStarted.Task.WaitAsync(UiTestDefaults.Timeout);
        Assert.False(export.IsCompleted);

        cleanup.Release();
        ExportBatchSummary summary = await export.WaitAsync(UiTestDefaults.Timeout);

        Assert.Equal(5, summary.Total);
        Assert.Equal(1, summary.Succeeded);
        Assert.Equal(1, summary.Failed);
        Assert.Equal(3, summary.Cancelled);
        Assert.Equal(4, started);
        Assert.Equal(0, processor.Active);
        Assert.Equal(0, progress.Last.Active);
        Assert.Equal(0, progress.Last.Pending);
        Assert.Equal(summary.Total, summary.Succeeded + summary.Failed + summary.Cancelled);
    }

    [Fact]
    public async Task CancellationWithoutBatchTokenIsFailureRatherThanCancellation()
    {
        using var temp = new TemporaryDirectory();
        var processor = new ControllableExportImageProcessor((request, _) =>
            request.SourcePath.Contains("throw", StringComparison.OrdinalIgnoreCase)
                ? throw new OperationCanceledException("并非批次取消")
                : Task.FromResult(ExportItemResult.Cancel(request)));
        var service = new ImageExportService(processor);

        ExportBatchSummary summary = await service.ExportBatchAsync(
            CreateRequest(temp, "throw.jpg", "return-cancel.jpg"),
            null,
            CancellationToken.None).WaitAsync(UiTestDefaults.Timeout);

        Assert.Equal(2, summary.Failed);
        Assert.Equal(0, summary.Cancelled);
        Assert.All(summary.Results, result => Assert.False(string.IsNullOrWhiteSpace(result.Error)));
    }

    [Fact]
    public async Task ThreeConsecutiveBatchesStayBoundedAndEndWithNoActivity()
    {
        using var temp = new TemporaryDirectory();
        var processor = new ControllableExportImageProcessor(async (request, token) =>
        {
            // Task.Yield 只让出调度权以制造真实并发交错，不用固定延时猜测时序。
            await Task.Yield();
            token.ThrowIfCancellationRequested();
            return ExportItemResult.Success(request);
        });
        var service = new ImageExportService(processor);
        string[] paths = Enumerable.Range(0, 20).Select(index => $"image-{index:00}.jpg").ToArray();

        for (int batch = 0; batch < 3; batch++)
        {
            var progress = new RecordingExportProgress();
            ExportBatchSummary summary = await service.ExportBatchAsync(
                CreateRequest(temp, paths),
                progress,
                CancellationToken.None).WaitAsync(UiTestDefaults.Timeout);

            Assert.Equal(20, summary.Succeeded);
            Assert.Equal(0, summary.Failed);
            Assert.Equal(0, summary.Cancelled);
            Assert.Equal(0, progress.Last.Active);
            Assert.Equal(0, processor.Active);
            Assert.True(processor.MaximumActive <= ExportDefaults.MaxDegreeOfParallelism);
        }
    }

    [Fact]
    public async Task PlanningFailureIsVisibleAndStartsNoWorker()
    {
        using var temp = new TemporaryDirectory();
        var processor = new ControllableExportImageProcessor((request, _) =>
            Task.FromResult(ExportItemResult.Success(request)));
        var service = new ImageExportService(
            processor,
            _ => throw new IOException("无法安全分配目标"));
        var progress = new RecordingExportProgress();

        ExportBatchSummary summary = await service.ExportBatchAsync(
            CreateRequest(temp, "one.jpg", "two.jpg"),
            progress,
            CancellationToken.None).WaitAsync(UiTestDefaults.Timeout);

        Assert.Equal(2, summary.Failed);
        Assert.Equal(0, processor.Started);
        Assert.All(summary.Results, result => Assert.Contains("规划失败", result.Error));
        Assert.Equal(0, progress.Last.Active);
    }

    private static ExportBatchRequest CreateRequest(TemporaryDirectory temp, params string[] names)
    {
        var settings = new ExportSettingsSnapshot(
            ExportFormat.Jpeg,
            90,
            new ImageGenerateOption(0.89f));
        return new ExportBatchRequest(names.Select(temp.GetFilePath), temp.RootPath, settings);
    }
}
