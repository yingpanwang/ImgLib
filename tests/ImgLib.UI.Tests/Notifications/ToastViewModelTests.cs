using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ImgLib.UI.Tests.TestUtilities;
using ImgLib.UI.ViewModels;

namespace ImgLib.UI.Tests.Notifications;

public sealed class ToastViewModelTests
{
    [AvaloniaFact]
    public async Task BackgroundConcurrencyOfOneHundredToastsStaysOnUiThread()
    {
        var viewModel = new ToastViewModel();
        const int count = 100;

        await Task.WhenAll(Enumerable.Range(0, count)
            .Select(index => Task.Run(() =>
                viewModel.ShowMessage($"后台通知 {index}", ToastType.Info, durationMs: 0))));

        await DrainAsync();

        Assert.Equal(count, viewModel.Messages.Count);

        viewModel.Dispose();
        Assert.Empty(viewModel.Messages);
    }

    [AvaloniaFact]
    public async Task ManualCloseIsIdempotentAndRemovesExactlyOnce()
    {
        var viewModel = new ToastViewModel();
        viewModel.ShowMessage("手动关闭", ToastType.Warning, durationMs: 0);

        ToastMessage message = Assert.Single(viewModel.Messages);
        viewModel.RequestClose(message);
        viewModel.RequestClose(message);

        Assert.True(message.IsCloseRequested);
        Assert.True(message.IsClosing);

        await WaitUntilAsync(() => viewModel.Messages.Count == 0);
        Assert.Empty(viewModel.Messages);

        viewModel.Dispose();
    }

    [AvaloniaFact]
    public async Task AutoCloseRemovesMessageAfterAnimation()
    {
        var viewModel = new ToastViewModel();
        viewModel.ShowMessage("自动关闭", ToastType.Success, durationMs: 1);
        Assert.Single(viewModel.Messages);

        await WaitUntilAsync(() => viewModel.Messages.Count == 0);
        Assert.Empty(viewModel.Messages);

        viewModel.Dispose();
    }

    [AvaloniaFact]
    public async Task DisposeCancelsAllTimersAndPreventsLateCallbacks()
    {
        var viewModel = new ToastViewModel();
        viewModel.ShowMessage("长时间通知", ToastType.Info, durationMs: 100_000);
        Assert.Single(viewModel.Messages);

        viewModel.Dispose();
        Assert.Empty(viewModel.Messages);

        await Task.Delay(20);
        await DrainAsync();

        Assert.Empty(viewModel.Messages);
    }

    private static async Task WaitUntilAsync(Func<bool> predicate)
    {
        DateTime deadline = DateTime.UtcNow + UiTestDefaults.Timeout;
        while (DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            if (predicate())
                return;

            await Task.Delay(10);
        }

        Dispatcher.UIThread.RunJobs();
        Assert.True(predicate(), "等待 Toast 终态超时。");
    }

    private static async Task DrainAsync()
    {
        for (int i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Yield();
        }
    }
}
