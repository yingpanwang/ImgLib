using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using ImgLib.Models;
using ImgLib.Tests.TestUtilities;
using ImgLib.UI.Tests.TestDoubles;
using ImgLib.UI.Tests.TestUtilities;
using ImgLib.UI.Services;
using ImgLib.UI.ViewModels;
using ImgLib.UI.ViewModels.Preview;

namespace ImgLib.UI.Tests.Preview;

public sealed class PreviewPipelineTests
{
    [AvaloniaFact]
    public async Task StaleRenderResultIsDiscardedAndReleasedOnce()
    {
        using var temp = new TemporaryDirectory();
        string path = TestImageAssetGenerator.CreateJpeg(temp.GetFilePath("render.jpg"));

        var entered = new AsyncGate();
        var releaseFirst = new AsyncGate();
        int renderCall = 0;
        TrackingRenderResult? staleResult = null;
        Bitmap? newestBitmap = null;

        var renderer = new DelegatingPreviewRenderer
        {
            Handler = async (_, _, _, _) =>
            {
                int call = Interlocked.Increment(ref renderCall);
                if (call == 1)
                {
                    entered.Release();
                    await releaseFirst.WaitAsync(UiTestDefaults.Timeout);
                    staleResult = new TrackingRenderResult(PreviewTestFactory.LoadBitmap(path));
                    return staleResult;
                }

                newestBitmap = PreviewTestFactory.LoadBitmap(path);
                return new TrackingRenderResult(newestBitmap);
            },
        };

        using var viewModel = PreviewTestFactory.CreateDesignViewModel(renderer: renderer);
        viewModel.PreviewFilePath = path;
        await viewModel.PendingPreviewLoad.WaitAsync(UiTestDefaults.Timeout);

        Task firstRender = viewModel.SetBackgroundWithPipeline();
        await entered.WaitAsync(UiTestDefaults.Timeout);

        // 第二个请求在第一个渲染返回前到达，第一个代次随即过期。
        await viewModel.SetBackgroundWithPipeline().WaitAsync(UiTestDefaults.Timeout);

        Assert.Same(newestBitmap, viewModel.PreviewImageSource);

        releaseFirst.Release();
        await firstRender.WaitAsync(UiTestDefaults.Timeout);

        Assert.NotNull(staleResult);
        Assert.Equal(1, staleResult!.DisposeCount);
        Assert.Same(newestBitmap, viewModel.PreviewImageSource);
    }

    [AvaloniaFact]
    public async Task CurrentRenderFailureEndsLoadingAndShowsNotification()
    {
        using var temp = new TemporaryDirectory();
        string path = TestImageAssetGenerator.CreateJpeg(temp.GetFilePath("failing.jpg"));

        var toastViewModel = new ToastViewModel();
        ToastService.Initialize(toastViewModel);

        var renderer = new DelegatingPreviewRenderer
        {
            Handler = (_, _, _, _) => throw new InvalidOperationException("模拟渲染失败"),
        };

        using var viewModel = PreviewTestFactory.CreateDesignViewModel(renderer: renderer);
        viewModel.PreviewFilePath = path;
        await viewModel.PendingPreviewLoad.WaitAsync(UiTestDefaults.Timeout);

        await viewModel.SetBackgroundWithPipeline().WaitAsync(UiTestDefaults.Timeout);

        Assert.False(viewModel.IsLoading);
        Assert.NotEmpty(toastViewModel.Messages);

        toastViewModel.Dispose();
    }

    [AvaloniaFact]
    public async Task LegacySetBackgroundCommandDelegatesToControlledFlow()
    {
        using var temp = new TemporaryDirectory();
        string path = TestImageAssetGenerator.CreateJpeg(temp.GetFilePath("legacy.jpg"));

        var renderer = new DelegatingPreviewRenderer
        {
            Handler = (_, _, _, _) => Task.FromResult<PreviewRenderResult>(
                new TrackingRenderResult(PreviewTestFactory.LoadBitmap(path))),
        };

        using var viewModel = PreviewTestFactory.CreateDesignViewModel(renderer: renderer);
        viewModel.PreviewFilePath = path;
        await viewModel.PendingPreviewLoad.WaitAsync(UiTestDefaults.Timeout);

#pragma warning disable CS0618 // 兼容入口测试需要调用旧命令
        await viewModel.SetBackground().WaitAsync(UiTestDefaults.Timeout);
#pragma warning restore CS0618

        Assert.NotNull(viewModel.PreviewImageSource);
        Assert.NotNull(viewModel.SetBackgroundCommand);
        Assert.False(viewModel.IsLoading);
    }
}
