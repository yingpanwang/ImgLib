using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using ImgLib.Tests.TestUtilities;
using ImgLib.UI.Services;
using ImgLib.UI.Tests.TestUtilities;
using ImgLib.UI.ViewModels;

namespace ImgLib.UI.Tests.ImageList;

/// <summary>
/// B3-08：验证目录加载的代次、局部取消与当前代次失败终态。
/// </summary>
public sealed class DirectoryLoadStateTests
{
    [AvaloniaFact]
    public async Task MissingDirectoryEndsLoadingWithVisibleFailure()
    {
        var toast = new ToastViewModel();
        ToastService.Initialize(toast);
        try
        {
            var viewModel = new ImgListBoxViewModel(null!);
            string missing = Path.Combine(Path.GetTempPath(), "ImgLib.Missing." + Guid.NewGuid().ToString("N"));

            viewModel.Path = missing;
            await viewModel.LoadCompletionForTests.WaitAsync(UiTestDefaults.Timeout);

            Assert.False(viewModel.IsLoading);
            Assert.Empty(viewModel.ImgListItems!);
            Assert.Equal(0, viewModel.LoadedCount);
            Assert.Contains(toast.Messages, m => m.Type == ToastType.Error && m.Message.Contains("目录加载失败"));
        }
        finally
        {
            ToastService.Initialize(null!);
        }
    }

    [AvaloniaFact]
    public async Task UnauthorizedDirectoryEndsLoadingWithVisibleFailure()
    {
        var toast = new ToastViewModel();
        ToastService.Initialize(toast);
        try
        {
            var viewModel = new ImgListBoxViewModel(null!)
            {
                PathEnumerationForTests = (_, _) =>
                    Task.FromException<IReadOnlyList<string>>(new UnauthorizedAccessException("拒绝访问")),
            };

            viewModel.Path = "root";
            await viewModel.LoadCompletionForTests.WaitAsync(UiTestDefaults.Timeout);

            Assert.False(viewModel.IsLoading);
            Assert.Empty(viewModel.ImgListItems!);
            Assert.Contains(toast.Messages, m => m.Type == ToastType.Error && m.Message.Contains("拒绝访问"));
        }
        finally
        {
            ToastService.Initialize(null!);
        }
    }

    [AvaloniaFact]
    public async Task RapidSwitchKeepsOnlyLatestDirectoryAndDiscardsLateResults()
    {
        using var temp = new TemporaryDirectory();
        string lateFile = TestImageAssetGenerator.CreatePng(temp.GetFilePath("late.png"));
        string latestFile = TestImageAssetGenerator.CreatePng(temp.GetFilePath("latest.png"));

        var gate = new AsyncGate();
        var viewModel = new ImgListBoxViewModel(null!);
        viewModel.PathEnumerationForTests = async (path, _) =>
        {
            if (path == "old-root")
            {
                // 忽略取消，模拟晚于新目录完成的旧枚举
                await gate.WaitAsync(UiTestDefaults.Timeout);
                return [lateFile];
            }

            return [latestFile];
        };

        viewModel.Path = "old-root";
        Task oldTask = viewModel.LoadCompletionForTests;

        viewModel.Path = "new-root";
        Task newTask = viewModel.LoadCompletionForTests;

        await newTask.WaitAsync(UiTestDefaults.Timeout);
        gate.Release();
        await oldTask.WaitAsync(UiTestDefaults.Timeout);

        // 只显示当前来源，旧结果不得混入，也不产生重复页
        Assert.Single(viewModel.ImgListItems!);
        Assert.Equal(latestFile, viewModel.ImgListItems![0].FilePath);
        Assert.Equal(1, viewModel.LoadedCount);
        Assert.False(viewModel.IsLoading);
    }

    [AvaloniaFact]
    public async Task SwitchingPathDisposesPreviousItemsAndClearsCollection()
    {
        using var temp = new TemporaryDirectory();
        string oldFile = TestImageAssetGenerator.CreatePng(temp.GetFilePath("old.png"));
        var oldItem = ImgListItemViewModel.CreateFromPath(oldFile);
        Bitmap? oldBitmap = await oldItem.ImageSource.WaitAsync(UiTestDefaults.Timeout);
        Assert.NotNull(oldBitmap);

        var viewModel = new ImgListBoxViewModel(null!);
        viewModel.ImgListItems!.Add(oldItem);
        viewModel.PathEnumerationForTests = (_, _) => Task.FromResult<IReadOnlyList<string>>([]);

        viewModel.Path = "new-root";
        await viewModel.LoadCompletionForTests.WaitAsync(UiTestDefaults.Timeout);

        // 切换目录后旧项被释放，位图不再被界面持有
        Assert.Empty(viewModel.ImgListItems!);
        Assert.True(IsDisposed(oldBitmap!));
        Assert.False(viewModel.IsLoading);
    }

    [AvaloniaFact]
    public async Task ClearingPathCancelsLoadingAndEmptiesList()
    {
        using var temp = new TemporaryDirectory();
        string file = TestImageAssetGenerator.CreatePng(temp.GetFilePath("keep.png"));
        var viewModel = new ImgListBoxViewModel(null!)
        {
            PathEnumerationForTests = (_, _) => Task.FromResult<IReadOnlyList<string>>([file]),
        };

        viewModel.Path = "root";
        await viewModel.LoadCompletionForTests.WaitAsync(UiTestDefaults.Timeout);
        Assert.Single(viewModel.ImgListItems!);

        viewModel.Path = null;

        Assert.Empty(viewModel.ImgListItems!);
        Assert.Null(viewModel.AllFilePaths);
        Assert.False(viewModel.IsLoading);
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
