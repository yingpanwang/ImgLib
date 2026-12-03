using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ImgLib.Tests.TestUtilities;
using ImgLib.UI.Tests.TestUtilities;
using ImgLib.UI.ViewModels;
using SkiaSharp;

namespace ImgLib.UI.Tests.Histogram;

/// <summary>
/// B4-09：验证有界采样（不超过 1,000,000 像素）、RGB 峰位置正确、三通道共用归一化最大值，
/// 以及完整像素遍历不在 UI 线程执行。
/// </summary>
public sealed class HistogramSamplingTests
{
    [Fact]
    public void SolidColorProducesPeaksAtExactChannelValues()
    {
        using var temp = new TemporaryDirectory();
        string path = CreateSolidPng(temp.GetFilePath("solid.png"), 40, 30, new SKColor(10, 20, 30));

        var result = HistogramViewModel.ComputeHistogramCore(path, CancellationToken.None);

        Assert.Equal(40 * 30, result.SampleCount); // 小图无需降采样
        Assert.Equal(1, result.Step);
        Assert.Equal(1200, result.RHistogram[10]);
        Assert.Equal(1200, result.GHistogram[20]);
        Assert.Equal(1200, result.BHistogram[30]);
        Assert.Equal(0, result.RHistogram[0]);
        Assert.False(result.Data.IsEmpty);
    }

    [Fact]
    public void TwoColorImagePreservesPerChannelPeaksAndSharesNormalization()
    {
        using var temp = new TemporaryDirectory();
        string path = CreateTwoColorPng(temp.GetFilePath("two-color.png"), 40, 30,
            new SKColor(255, 0, 0), new SKColor(0, 0, 255));

        var result = HistogramViewModel.ComputeHistogramCore(path, CancellationToken.None);

        const int expected = 40 * 30 / 2; // 左右各一半
        Assert.Equal(expected, result.RHistogram[255]);
        Assert.Equal(expected, result.BHistogram[255]);
        Assert.Equal(40 * 30, result.GHistogram[0]); // 绿色通道全为 0

        // 三通道必须共用同一归一化最大值（所有通道计数综合最大值）
        int channelMax = Math.Max(result.RHistogram.Max(), Math.Max(result.GHistogram.Max(), result.BHistogram.Max()));
        Assert.Equal(HistogramViewModel.GenerateHistogramPath(result.RHistogram, channelMax), result.Data.RPath);
        Assert.Equal(HistogramViewModel.GenerateHistogramPath(result.GHistogram, channelMax), result.Data.GPath);
        Assert.Equal(HistogramViewModel.GenerateHistogramPath(result.BHistogram, channelMax), result.Data.BPath);
    }

    [Fact]
    public void HighResolutionImageStaysWithinSampleBudget()
    {
        using var temp = new TemporaryDirectory();
        string path = CreateSolidPng(temp.GetFilePath("huge.png"), 1600, 1600, new SKColor(20, 120, 200));

        var result = HistogramViewModel.ComputeHistogramCore(path, CancellationToken.None);

        Assert.True(result.SampleCount > 0);
        Assert.True(result.SampleCount <= HistogramViewModel.MaxSamplePixels,
            $"实际采样点数 {result.SampleCount} 超过上限。");
        Assert.True(result.Step >= 2); // 2.56M 像素必须降采样
        Assert.False(result.Data.IsEmpty);
        Assert.Equal(result.SampleCount, result.RHistogram[20]);
    }

    [Fact]
    public void EmptyHistogramIsNotNormalized()
    {
        // maxValue 为 0 时返回空路径，不进行错误归一化
        Assert.Equal(string.Empty, HistogramViewModel.GenerateHistogramPath(new int[256], 0));
    }

    [AvaloniaFact]
    public async Task PixelTraversalRunsOffUiThread()
    {
        using var temp = new TemporaryDirectory();
        string path = CreateSolidPng(temp.GetFilePath("thread.png"), 32, 24, new SKColor(1, 2, 3));

        int uiThreadId = Environment.CurrentManagedThreadId;
        int? computationThreadId = null;
        HistogramViewModel.ComputationThreadObserverForTests = id => computationThreadId = id;
        try
        {
            var viewModel = new HistogramViewModel { ImageFilePath = path };
            await viewModel.HistogramCompletionForTests.WaitAsync(UiTestDefaults.Timeout);
            await DrainUntilAsync(() => !viewModel.IsLoading);

            Assert.NotNull(computationThreadId);
            Assert.NotEqual(uiThreadId, computationThreadId);
        }
        finally
        {
            HistogramViewModel.ComputationThreadObserverForTests = null;
        }
    }

    private static string CreateSolidPng(string path, int width, int height, SKColor color)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        bitmap.Erase(color);
        return Encode(path, bitmap);
    }

    private static string CreateTwoColorPng(string path, int width, int height, SKColor left, SKColor right)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
                bitmap.SetPixel(x, y, x < width / 2 ? left : right);
        }

        return Encode(path, bitmap);
    }

    private static string Encode(string path, SKBitmap bitmap)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        if (data is null || data.Size == 0)
            throw new InvalidOperationException("测试图片编码失败。");

        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            data.SaveTo(stream);
            stream.Flush(flushToDisk: true);
        }

        return path;
    }

    private static async Task DrainUntilAsync(Func<bool> condition)
    {
        DateTime deadline = DateTime.UtcNow + UiTestDefaults.Timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("条件未在超时内满足。");

            await Dispatcher.UIThread.InvokeAsync(() => { });
            await Task.Delay(5);
        }
    }
}
