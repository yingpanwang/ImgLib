using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using ImgLib.Tests.TestUtilities;
using ImgLib.UI.Tests.TestUtilities;
using ImgLib.UI.ViewModels;

namespace ImgLib.UI.Tests.ImageList;

/// <summary>
/// B4-07：验证排序与分页复用目录代次/CTS，旧页全部释放，且计数与加载终态只在当前代次提交。
/// </summary>
public sealed class DirectoryPagingTests
{
    [AvaloniaFact]
    public async Task LoadNextPageAppendsSecondPageUsingCurrentRequest()
    {
        using var temp = new TemporaryDirectory();
        List<string> paths = CreateImages(temp, 35);

        var viewModel = CreateViewModel(paths);
        viewModel.Path = "root";
        await viewModel.LoadCompletionForTests.WaitAsync(UiTestDefaults.Timeout);

        Assert.Equal(30, viewModel.LoadedCount);
        Assert.Equal(30, viewModel.ImgListItems!.Count);
        Assert.True(viewModel.HasMoreItems);

        await viewModel.LoadNextPageAsync().WaitAsync(UiTestDefaults.Timeout);

        Assert.Equal(35, viewModel.LoadedCount);
        Assert.Equal(35, viewModel.ImgListItems!.Count);
        Assert.False(viewModel.HasMoreItems);
        Assert.False(viewModel.IsLoading);
    }

    [AvaloniaFact]
    public async Task SortDirectionReloadsFirstPageInNewOrder()
    {
        using var temp = new TemporaryDirectory();
        List<string> paths = CreateImages(temp, 35);

        var viewModel = CreateViewModel(paths);
        viewModel.Path = "root";
        await viewModel.LoadCompletionForTests.WaitAsync(UiTestDefaults.Timeout);

        Assert.Equal("img000.png", Path.GetFileName(viewModel.ImgListItems![0].FilePath));

        // 排序变化视作新请求：取消旧请求、递增代次、释放旧项、重载首页
        viewModel.SortAscending = false;
        await viewModel.LoadCompletionForTests.WaitAsync(UiTestDefaults.Timeout);

        Assert.Equal(30, viewModel.LoadedCount);
        Assert.Equal(30, viewModel.ImgListItems!.Count);
        Assert.Equal("img034.png", Path.GetFileName(viewModel.ImgListItems[0].FilePath));
        Assert.False(viewModel.IsLoading);
    }

    [AvaloniaFact]
    public async Task SortDuringPagingDiscardsAndDisposesStalePage()
    {
        using var temp = new TemporaryDirectory();
        List<string> paths = CreateImages(temp, 65);

        int call = 0;
        var gate = new AsyncGate();
        var staleItems = new List<ImgListItemViewModel>();
        var staleLoads = new List<Task<Bitmap?>>();

        var viewModel = new ImgListBoxViewModel(null!)
        {
            PathEnumerationForTests = (_, _) => Task.FromResult<IReadOnlyList<string>>(paths),
            PageBuilderForTests = async (batch, _) =>
            {
                int invocation = Interlocked.Increment(ref call);
                var items = batch.Select(ImgListItemViewModel.CreateFromPath).ToList();
                if (invocation == 2)
                {
                    // 第二页在途：触发缩略图加载后等待门闩，模拟晚于排序完成
                    foreach (var item in items)
                        staleLoads.Add(item.ImageSource);
                    staleItems.AddRange(items);
                    await gate.WaitAsync(UiTestDefaults.Timeout);
                }

                return items;
            },
        };

        viewModel.Path = "root";
        await viewModel.LoadCompletionForTests.WaitAsync(UiTestDefaults.Timeout);
        Assert.Equal(30, viewModel.LoadedCount);

        Task pageTask = viewModel.LoadNextPageAsync();

        // 分页在途时切换排序：取消旧请求并重载首页
        viewModel.SortAscending = false;
        await viewModel.LoadCompletionForTests.WaitAsync(UiTestDefaults.Timeout);

        gate.Release();
        await pageTask.WaitAsync(UiTestDefaults.Timeout);
        await DrainUntilAsync(() => staleLoads.All(task => task.IsCompleted));

        // 旧页不得追加到新排序结果，计数保持首页规模
        Assert.Equal(30, viewModel.LoadedCount);
        Assert.Equal(30, viewModel.ImgListItems!.Count);
        Assert.DoesNotContain(staleItems[0], viewModel.ImgListItems);
        Assert.False(viewModel.IsLoading);

        // 旧页项必须被释放：已完成的位图应已释放，晚完成则结果为空
        foreach (var load in staleLoads)
        {
            Bitmap? bitmap = await load;
            if (bitmap is not null)
                Assert.True(IsDisposed(bitmap));
        }
    }

    [AvaloniaFact]
    public async Task PathChangeDuringPagingDiscardsStalePage()
    {
        using var tempA = new TemporaryDirectory();
        List<string> pathsA = CreateImages(tempA, 65, "a");
        using var tempB = new TemporaryDirectory();
        List<string> pathsB = CreateImages(tempB, 5, "b");

        int call = 0;
        var gate = new AsyncGate();

        var viewModel = new ImgListBoxViewModel(null!)
        {
            PathEnumerationForTests = (path, _) =>
                Task.FromResult<IReadOnlyList<string>>(path == "A" ? pathsA : pathsB),
            PageBuilderForTests = async (batch, _) =>
            {
                int invocation = Interlocked.Increment(ref call);
                var items = batch.Select(ImgListItemViewModel.CreateFromPath).ToList();
                if (invocation == 2)
                    await gate.WaitAsync(UiTestDefaults.Timeout);
                return items;
            },
        };

        viewModel.Path = "A";
        await viewModel.LoadCompletionForTests.WaitAsync(UiTestDefaults.Timeout);
        Assert.Equal(30, viewModel.LoadedCount);

        Task pageTask = viewModel.LoadNextPageAsync();

        // 分页在途时切换到新目录：旧请求被取消，旧页结果不得混入新列表
        viewModel.Path = "B";
        await viewModel.LoadCompletionForTests.WaitAsync(UiTestDefaults.Timeout);

        gate.Release();
        await pageTask.WaitAsync(UiTestDefaults.Timeout);

        Assert.Equal(5, viewModel.LoadedCount);
        Assert.Equal(5, viewModel.ImgListItems!.Count);
        Assert.False(viewModel.HasMoreItems);
        Assert.False(viewModel.IsLoading);
        Assert.All(viewModel.ImgListItems, item => Assert.StartsWith(pathsB[0][..tempB.RootPath.Length], item.FilePath));
    }

    private static ImgListBoxViewModel CreateViewModel(List<string> paths)
        => new(null!)
        {
            PathEnumerationForTests = (_, _) => Task.FromResult<IReadOnlyList<string>>(paths),
        };

    private static List<string> CreateImages(TemporaryDirectory temp, int count, string prefix = "img")
    {
        var list = new List<string>(count);
        for (int i = 0; i < count; i++)
            list.Add(TestImageAssetGenerator.CreatePng(temp.GetFilePath($"{prefix}{i:D3}.png")));
        return list;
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

    private static bool IsDisposed(Bitmap bitmap)
    {
        try
        {
            using var stream = new MemoryStream();
            bitmap.Save(stream, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            return false;
        }
        catch
        {
            return true;
        }
    }
}
