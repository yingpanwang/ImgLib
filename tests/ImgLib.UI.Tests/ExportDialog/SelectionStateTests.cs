using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using ImgLib.Tests.TestUtilities;
using ImgLib.UI.Tests.TestUtilities;
using ImgLib.UI.ViewModels;

namespace ImgLib.UI.Tests.ExportDialogTests;

/// <summary>
/// B4-04：导出选择对话框的唯一订阅、批量更新作用域与 O(1) 增量计数回归测试。
/// 关键断言：重复初始化不累积处理器；初始化/全选只刷新派生状态常数次（无 O(N²)）；
/// 单项切换按 +1/-1 精确更新；SelectedPaths 仅在确认时枚举一次；Dispose 幂等并解除旧项回调。
/// </summary>
public sealed class SelectionStateTests
{
    [AvaloniaFact]
    public void RepeatedInitializationSubscribesItemExactlyOnce()
    {
        var viewModel = new ExportDialogViewModel();

        // 重复初始化 20 次，每次都会重建集合；旧项必须被退订、新项只订阅一次。
        for (int i = 0; i < 20; i++)
            viewModel.Initialize(["photo.jpg"]);

        Assert.Single(viewModel.Items);
        ExportDialogItemViewModel item = viewModel.Items[0];
        Assert.True(item.IsSelected);
        Assert.Equal(1, viewModel.SelectedCount);

        int refreshBefore = viewModel.DerivedStateRefreshCount;

        // 若存在重复处理器，单次切换会被应用多次增量，导致计数错误或刷新多次。
        item.IsSelected = false;

        Assert.Equal(0, viewModel.SelectedCount);
        Assert.False(viewModel.IsAllSelected);
        Assert.Equal("已选 0 / 1 张", viewModel.StatusText);
        Assert.Equal(refreshBefore + 1, viewModel.DerivedStateRefreshCount);
    }

    [AvaloniaFact]
    public void InitializationDefaultsToSelectAll()
    {
        var viewModel = new ExportDialogViewModel();

        int refreshBefore = viewModel.DerivedStateRefreshCount;
        viewModel.Initialize(["a.jpg", "b.png", "c.bmp"]);

        Assert.Equal(3, viewModel.TotalCount);
        Assert.Equal(3, viewModel.SelectedCount);
        Assert.True(viewModel.IsAllSelected);
        Assert.Equal("已选 3 / 3 张", viewModel.StatusText);
        Assert.True(viewModel.Items.All(i => i.IsSelected));

        // 初始化整批只刷新派生状态一次，而不是逐项刷新。
        Assert.Equal(refreshBefore + 1, viewModel.DerivedStateRefreshCount);
    }

    [AvaloniaFact]
    public void EmptyCollectionHasCorrectState()
    {
        var viewModel = new ExportDialogViewModel();
        viewModel.Initialize([]);

        Assert.Empty(viewModel.Items);
        Assert.Equal(0, viewModel.TotalCount);
        Assert.Equal(0, viewModel.SelectedCount);
        Assert.False(viewModel.IsAllSelected);
        Assert.Equal("已选 0 / 0 张", viewModel.StatusText);

        // 空集合切换全选不产生条目，也不进入全选态。
        viewModel.ToggleSelectAll();
        Assert.Equal(0, viewModel.SelectedCount);
        Assert.False(viewModel.IsAllSelected);
    }

    [AvaloniaFact]
    public void ThousandItemsSelectAllAndClearAllAreLinear()
    {
        var viewModel = new ExportDialogViewModel();
        viewModel.Initialize(CreateFakePaths(1000));

        Assert.Equal(1000, viewModel.TotalCount);
        Assert.Equal(1000, viewModel.SelectedCount);
        Assert.True(viewModel.IsAllSelected);
        Assert.Equal("已选 1000 / 1000 张", viewModel.StatusText);

        int refreshBefore = viewModel.DerivedStateRefreshCount;

        // 取消全选：逐项只改状态，结束一次刷新。
        viewModel.ToggleSelectAll();
        Assert.Equal(0, viewModel.SelectedCount);
        Assert.False(viewModel.IsAllSelected);
        Assert.Equal("已选 0 / 1000 张", viewModel.StatusText);

        // 再全选。
        viewModel.ToggleSelectAll();
        Assert.Equal(1000, viewModel.SelectedCount);
        Assert.True(viewModel.IsAllSelected);
        Assert.Equal("已选 1000 / 1000 张", viewModel.StatusText);

        // 两次批量操作只带来 2 次派生状态刷新，证明不是逐项 O(N) 重算（否则为 ~2000 次）。
        Assert.Equal(refreshBefore + 2, viewModel.DerivedStateRefreshCount);
    }

    [AvaloniaFact]
    public void IndividualToggleUpdatesCountIncrementally()
    {
        var viewModel = new ExportDialogViewModel();
        viewModel.Initialize(["a.jpg", "b.jpg", "c.jpg"]);

        int refreshBefore = viewModel.DerivedStateRefreshCount;

        // 取消一项：3 → 2，进入部分选中态。
        viewModel.Items[1].IsSelected = false;
        Assert.Equal(2, viewModel.SelectedCount);
        Assert.Null(viewModel.IsAllSelected);
        Assert.Equal("已选 2 / 3 张", viewModel.StatusText);

        // 再取消一项：2 → 1。
        viewModel.Items[0].IsSelected = false;
        Assert.Equal(1, viewModel.SelectedCount);
        Assert.Null(viewModel.IsAllSelected);

        // 取消最后一项：1 → 0，非全选。
        viewModel.Items[2].IsSelected = false;
        Assert.Equal(0, viewModel.SelectedCount);
        Assert.False(viewModel.IsAllSelected);

        // 逐项恢复，最后回到全选。
        viewModel.Items[0].IsSelected = true;
        viewModel.Items[1].IsSelected = true;
        viewModel.Items[2].IsSelected = true;
        Assert.Equal(3, viewModel.SelectedCount);
        Assert.True(viewModel.IsAllSelected);

        // 每次单项切换恰好刷新一次派生状态。
        Assert.Equal(refreshBefore + 6, viewModel.DerivedStateRefreshCount);
    }

    [AvaloniaFact]
    public void ConfirmFreezesSelectedPathsOnce()
    {
        var viewModel = new ExportDialogViewModel();
        viewModel.Initialize(["a.jpg", "b.jpg", "c.jpg"]);

        // 未确认前不暴露选择，浏览期间不做线性枚举。
        Assert.Empty(viewModel.SelectedPaths);

        viewModel.Items[1].IsSelected = false;
        viewModel.Confirm();

        Assert.True(viewModel.Confirmed);
        Assert.Equal(new[] { "a.jpg", "c.jpg" }, viewModel.SelectedPaths);

        // 确认后即使再改选择，快照保持不变。
        viewModel.Items[0].IsSelected = false;
        Assert.Equal(new[] { "a.jpg", "c.jpg" }, viewModel.SelectedPaths);

        // 取消清空快照。
        viewModel.Cancel();
        Assert.False(viewModel.Confirmed);
        Assert.Empty(viewModel.SelectedPaths);
    }

    [AvaloniaFact]
    public void DisposeIsIdempotentAndStopsOldItemCallbacks()
    {
        var viewModel = new ExportDialogViewModel();
        viewModel.Initialize(["a.jpg", "b.jpg"]);
        ExportDialogItemViewModel staleItem = viewModel.Items[0];
        int refreshBefore = viewModel.DerivedStateRefreshCount;

        viewModel.Dispose();
        viewModel.Dispose();

        Assert.Empty(viewModel.Items);
        Assert.Equal(0, viewModel.TotalCount);
        Assert.Equal(0, viewModel.SelectedCount);
        Assert.Equal(string.Empty, viewModel.StatusText);

        // 已释放窗口的旧项不得再触发回调或刷新。
        staleItem.IsSelected = false;
        Assert.Equal(refreshBefore, viewModel.DerivedStateRefreshCount);
        Assert.Equal(0, viewModel.SelectedCount);
    }

    [AvaloniaFact]
    public async Task ReinitializationDisposesReplacedItemBitmaps()
    {
        using var temp = new TemporaryDirectory();
        string firstPath = TestImageAssetGenerator.CreatePng(temp.GetFilePath("first.png"));
        Bitmap produced = NewBitmap(firstPath);

        var viewModel = new ExportDialogViewModel();
        var item = new ExportDialogItemViewModel(firstPath, _ => Task.FromResult<Bitmap?>(produced));
        viewModel.Items.Add(item);

        Bitmap? result = await item.Thumbnail.WaitAsync(UiTestDefaults.Timeout);
        Assert.Same(produced, result);
        Assert.False(IsDisposed(produced));

        // 重新初始化必须释放并移除旧项：位图被释放，旧项不再保留。
        viewModel.Initialize(["second.jpg"]);

        Assert.True(IsDisposed(produced));
        Assert.Single(viewModel.Items);
        viewModel.Dispose();
    }

    private static IReadOnlyList<string> CreateFakePaths(int count)
    {
        var paths = new string[count];
        for (int i = 0; i < count; i++)
            paths[i] = $"fake-img-{i}.jpg";
        return paths;
    }

    private static Bitmap NewBitmap(string path)
    {
        using var stream = File.OpenRead(path);
        return new Bitmap(stream);
    }

    /// <summary>
    /// Avalonia Bitmap 释放后再编码会抛异常；以此判断位图是否已被释放（与 B3-06 测试同一判据）。
    /// </summary>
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
