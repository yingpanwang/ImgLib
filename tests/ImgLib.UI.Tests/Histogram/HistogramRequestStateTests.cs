using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ImgLib.Tests.TestUtilities;
using ImgLib.UI.Services;
using ImgLib.UI.Tests.TestUtilities;
using ImgLib.UI.ViewModels;

namespace ImgLib.UI.Tests.Histogram;

/// <summary>
/// B3-09：验证直方图请求的局部取消、代次提交、失败与取消终态。
/// </summary>
public sealed class HistogramRequestStateTests
{
    [AvaloniaFact]
    public async Task OlderCompletionDoesNotOverwriteNewerDataOrLoadingState()
    {
        using var temp = new TemporaryDirectory();
        string pathA = TestImageAssetGenerator.CreatePng(temp.GetFilePath("a.png"));
        string pathB = TestImageAssetGenerator.CreatePng(temp.GetFilePath("b.png"));

        var viewModel = new HistogramViewModel();
        var gateA = new AsyncGate();
        var dataA = new HistogramData { RPath = "A" };
        var dataB = new HistogramData { RPath = "B" };
        viewModel.HistogramComputerForTests = async (path, _) =>
        {
            if (path == pathA)
            {
                // 忽略取消，模拟晚于 B 完成的旧任务
                await gateA.WaitAsync(UiTestDefaults.Timeout);
                return dataA;
            }

            return dataB;
        };

        viewModel.ImageFilePath = pathA;
        Task taskA = viewModel.HistogramCompletionForTests;

        viewModel.ImageFilePath = pathB;
        Task taskB = viewModel.HistogramCompletionForTests;

        await taskB.WaitAsync(UiTestDefaults.Timeout);
        await DrainUntilAsync(() => ReferenceEquals(viewModel.HistogramData, dataB) && !viewModel.IsLoading);

        gateA.Release();
        await AwaitIgnoringCancellationAsync(taskA);
        await DrainDispatcherAsync();

        // A 晚于 B 完成：不得覆盖 B 的数据或加载状态
        Assert.Same(dataB, viewModel.HistogramData);
        Assert.False(viewModel.IsLoading);
    }

    [AvaloniaFact]
    public async Task CurrentFailureClearsDataAndEndsLoading()
    {
        using var temp = new TemporaryDirectory();
        string path = TestImageAssetGenerator.CreatePng(temp.GetFilePath("fail.png"));

        var toast = new ToastViewModel();
        ToastService.Initialize(toast);
        try
        {
            var viewModel = new HistogramViewModel
            {
                HistogramComputerForTests = (_, _) =>
                    Task.FromException<HistogramData>(new InvalidDataException("坏图")),
            };

            viewModel.ImageFilePath = path;
            await viewModel.HistogramCompletionForTests.WaitAsync(UiTestDefaults.Timeout);
            await DrainUntilAsync(() => !viewModel.IsLoading && viewModel.HistogramData.IsEmpty);

            Assert.True(viewModel.HistogramData.IsEmpty);
            Assert.False(viewModel.IsLoading);
            Assert.Contains(toast.Messages, m => m.Type == ToastType.Error && m.Message.Contains("直方图计算失败"));
        }
        finally
        {
            ToastService.Initialize(null!);
        }
    }

    [AvaloniaFact]
    public async Task CorruptionIsReportedAsFailureTerminal()
    {
        using var temp = new TemporaryDirectory();
        string corrupt = TestImageAssetGenerator.CreateCorruptImage(temp.GetFilePath("corrupt.jpg"));

        var viewModel = new HistogramViewModel();
        viewModel.ImageFilePath = corrupt;

        await viewModel.HistogramCompletionForTests.WaitAsync(UiTestDefaults.Timeout);
        await DrainUntilAsync(() => !viewModel.IsLoading);

        Assert.True(viewModel.HistogramData.IsEmpty);
        Assert.False(viewModel.IsLoading);
    }

    [AvaloniaFact]
    public async Task EmptyPathCancelsPreviousRequestAndEndsLoading()
    {
        using var temp = new TemporaryDirectory();
        string path = TestImageAssetGenerator.CreatePng(temp.GetFilePath("empty.png"));

        var viewModel = new HistogramViewModel();
        var gate = new AsyncGate();
        viewModel.HistogramComputerForTests = async (_, ct) =>
        {
            await gate.WaitAsync(UiTestDefaults.Timeout, ct);
            return new HistogramData { RPath = "A" };
        };

        viewModel.ImageFilePath = path;
        Task task = viewModel.HistogramCompletionForTests;
        Assert.True(viewModel.IsLoading);

        viewModel.ImageFilePath = null;

        Assert.False(viewModel.IsLoading);
        Assert.True(viewModel.HistogramData.IsEmpty);

        gate.Release();
        await AwaitIgnoringCancellationAsync(task);
        await DrainDispatcherAsync();

        Assert.True(viewModel.HistogramData.IsEmpty);
        Assert.False(viewModel.IsLoading);
    }

    [AvaloniaFact]
    public async Task CancellationIsNotReportedAsFailure()
    {
        using var temp = new TemporaryDirectory();
        string pathA = TestImageAssetGenerator.CreatePng(temp.GetFilePath("cancel-a.png"));
        string pathB = TestImageAssetGenerator.CreatePng(temp.GetFilePath("cancel-b.png"));

        var toast = new ToastViewModel();
        ToastService.Initialize(toast);
        try
        {
            var viewModel = new HistogramViewModel();
            var gate = new AsyncGate();
            var dataB = new HistogramData { RPath = "B" };
            viewModel.HistogramComputerForTests = async (path, ct) =>
            {
                if (path == pathA)
                {
                    // 响应取消：新请求会取消旧 token
                    await gate.WaitAsync(UiTestDefaults.Timeout, ct);
                    return new HistogramData { RPath = "A" };
                }

                return dataB;
            };

            viewModel.ImageFilePath = pathA;
            Task taskA = viewModel.HistogramCompletionForTests;

            viewModel.ImageFilePath = pathB;
            Task taskB = viewModel.HistogramCompletionForTests;

            await taskB.WaitAsync(UiTestDefaults.Timeout);
            await DrainUntilAsync(() => ReferenceEquals(viewModel.HistogramData, dataB) && !viewModel.IsLoading);

            gate.Release();
            await AwaitIgnoringCancellationAsync(taskA);
            await DrainDispatcherAsync();

            // 取消不是失败：不得产生错误通知
            Assert.DoesNotContain(toast.Messages, m => m.Type == ToastType.Error);
            Assert.Same(dataB, viewModel.HistogramData);
            Assert.False(viewModel.IsLoading);
        }
        finally
        {
            ToastService.Initialize(null!);
        }
    }

    /// <summary>
    /// 等待后台请求结束；请求可能在启动前就被取消，取消属于预期结果，不应导致测试失败。
    /// </summary>
    private static async Task AwaitIgnoringCancellationAsync(Task task)
    {
        try
        {
            await task.WaitAsync(UiTestDefaults.Timeout);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static async Task DrainUntilAsync(Func<bool> condition)
    {
        DateTime deadline = DateTime.UtcNow + UiTestDefaults.Timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("条件未在超时内满足。");

            await DrainDispatcherAsync();
            await Task.Delay(5);
        }
    }

    private static async Task DrainDispatcherAsync()
        => await Dispatcher.UIThread.InvokeAsync(() => { });
}
