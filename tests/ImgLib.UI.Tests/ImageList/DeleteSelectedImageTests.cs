using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using ImgLib.Services;
using ImgLib.Tests.TestUtilities;
using ImgLib.UI.Services;
using ImgLib.UI.Tests.TestDoubles;
using ImgLib.UI.Tests.TestUtilities;
using ImgLib.UI.ViewModels;

namespace ImgLib.UI.Tests.ImageList;

/// <summary>
/// B4-08：验证删除操作按「目标对象身份」完成，await 期间的选择/目录变化不污染结果，
/// 且单项缓存失效只影响目标来源。用例共享 <see cref="ThumbnailCacheService"/> 静态测试配置，
/// 与缩略图加载用例串行执行，避免目录/容量覆盖互相污染。
/// </summary>
[Collection("ThumbnailCacheUi")]
public sealed class DeleteSelectedImageTests
{
    /// <summary>
    /// 删除 A 的等待期间用户改选 B：只删除并移除 A，B 的文件、列表项与预览都必须保留，
    /// 且目标项恰好释放一次、新选择的 B 不被释放。
    /// </summary>
    [AvaloniaFact]
    public async Task DeletingAWhileSelectingBKeepsBFileListAndPreview()
    {
        using var temp = new TemporaryDirectory();
        using var cacheScope = ThumbnailCacheService.UseTestConfiguration(temp.GetFilePath("cache"));

        string pathA = TestImageAssetGenerator.CreatePng(temp.GetFilePath("a.png"));
        string pathB = TestImageAssetGenerator.CreatePng(temp.GetFilePath("b.png"));

        using var designVm = PreviewTestFactory.CreateDesignViewModel();
        var started = new AsyncGate();
        var gate = new AsyncGate();

        var vm = CreateViewModel(designVm, [pathA, pathB]);
        // 可控删除：先发出「已开始」信号，再在门闩处挂起，模拟删除在途
        vm.DeleteForTests = async path =>
        {
            started.Release();
            await gate.WaitAsync(UiTestDefaults.Timeout);
            ThumbnailCacheService.Remove(path);
            File.Delete(path);
        };

        vm.Path = "root";
        await vm.LoadCompletionForTests.WaitAsync(UiTestDefaults.Timeout);

        var itemA = vm.ImgListItems!.Single(i => i.FilePath == pathA);
        var itemB = vm.ImgListItems!.Single(i => i.FilePath == pathB);

        // 先选中 A 并等待其预览就绪，再发起删除
        vm.SelectedImgItem = itemA;
        await designVm.PendingPreviewLoad.WaitAsync(UiTestDefaults.Timeout);

        Task deleteTask = vm.DeleteSelectedImageCommand.ExecuteAsync(null);
        await started.WaitAsync(UiTestDefaults.Timeout);

        // 删除在途期间改选 B：B 的预览加载完成
        vm.SelectedImgItem = itemB;
        await designVm.PendingPreviewLoad.WaitAsync(UiTestDefaults.Timeout);
        Bitmap? previewB = designVm.PreviewImageSource;
        Assert.NotNull(previewB);

        gate.Release();
        await deleteTask.WaitAsync(UiTestDefaults.Timeout);

        // 只删除 A：A 文件消失、B 文件保留
        Assert.False(File.Exists(pathA));
        Assert.True(File.Exists(pathB));

        // 列表只移除 A，B 仍在且仍是当前选择
        Assert.DoesNotContain(itemA, vm.ImgListItems!);
        Assert.Contains(itemB, vm.ImgListItems!);
        Assert.Same(itemB, vm.SelectedImgItem);

        // B 的预览保留，未被误清空或替换
        Assert.Equal(pathB, designVm.PreviewFilePath);
        Assert.Same(previewB, designVm.PreviewImageSource);

        // 目标项恰好释放一次；新选择的 B 不受影响
        Assert.Equal(1, itemA.DisposeCount);
        Assert.Equal(0, itemB.DisposeCount);
    }

    /// <summary>
    /// 走真实生产删除路径（不注入门闩）：A 文件被删除、A 列表项被移除，
    /// 但 B 的文件与其缓存内容都保持不变，验证单项缓存失效隔离。
    /// </summary>
    [AvaloniaFact]
    public async Task RealDeleteInvalidatesOnlyTargetCacheAndKeepsOtherItems()
    {
        using var temp = new TemporaryDirectory();
        using var cacheScope = ThumbnailCacheService.UseTestConfiguration(temp.GetFilePath("cache"));

        string pathA = TestImageAssetGenerator.CreatePng(temp.GetFilePath("a.png"));
        string pathB = TestImageAssetGenerator.CreatePng(temp.GetFilePath("b.png"));

        // 预置 A、B 的缓存项
        SaveCache(pathA);
        SaveCache(pathB);

        DateTime lastWriteA = File.GetLastWriteTimeUtc(pathA);
        DateTime lastWriteB = File.GetLastWriteTimeUtc(pathB);
        string cacheB = ThumbnailCacheService.GetCacheFilePath(
            pathB, lastWriteB, new FileInfo(pathB).Length, "default", 0, 0);
        Assert.True(File.Exists(cacheB));
        byte[] cacheBContentBefore = File.ReadAllBytes(cacheB);

        using var designVm = PreviewTestFactory.CreateDesignViewModel();
        var vm = CreateViewModel(designVm, [pathA, pathB]);

        vm.Path = "root";
        await vm.LoadCompletionForTests.WaitAsync(UiTestDefaults.Timeout);

        var itemA = vm.ImgListItems!.Single(i => i.FilePath == pathA);
        vm.SelectedImgItem = itemA;
        await designVm.PendingPreviewLoad.WaitAsync(UiTestDefaults.Timeout);

        // 生产路径：DeleteForTests 为 null，内部在后台删除文件并失效缓存
        await vm.DeleteSelectedImageCommand.ExecuteAsync(null).WaitAsync(UiTestDefaults.Timeout);

        Assert.False(File.Exists(pathA));
        Assert.True(File.Exists(pathB));
        Assert.DoesNotContain(itemA, vm.ImgListItems!);

        // A 缓存不可命中；B 缓存仍可命中且内容逐字节不变
        Assert.Null(ThumbnailCacheService.TryGet(pathA, lastWriteA));
        string? cacheBAfter = ThumbnailCacheService.TryGet(pathB, lastWriteB);
        Assert.NotNull(cacheBAfter);
        Assert.Equal(cacheBContentBefore, File.ReadAllBytes(cacheBAfter!));

        Assert.Equal(1, itemA.DisposeCount);
    }

    /// <summary>
    /// 目标文件已不存在：应移除已确认的旧列表项并给出「已不存在」的明确提示，而不是静默成功。
    /// </summary>
    [AvaloniaFact]
    public async Task MissingTargetRemovesItemAndShowsExplicitNotice()
    {
        using var temp = new TemporaryDirectory();
        // 目标路径从始至终未创建：枚举仍把其作为一项列出，模拟文件已不存在
        string missingPath = temp.GetFilePath("missing.png");
        string pathB = TestImageAssetGenerator.CreatePng(temp.GetFilePath("b.png"));

        var toast = new ToastViewModel();
        ToastService.Initialize(toast);
        try
        {
            using var designVm = PreviewTestFactory.CreateDesignViewModel();
            var vm = CreateViewModel(designVm, [missingPath, pathB]);
            vm.Path = "root";
            await vm.LoadCompletionForTests.WaitAsync(UiTestDefaults.Timeout);

            var missingItem = vm.ImgListItems!.Single(i => i.FilePath == missingPath);
            vm.SelectedImgItem = missingItem;
            // 目标文件不存在，预览可能失败；此处只等其结束，不关心结果
            try { await designVm.PendingPreviewLoad.WaitAsync(UiTestDefaults.Timeout); }
            catch { /* 目标不存在时预览失败属预期 */ }

            await vm.DeleteSelectedImageCommand.ExecuteAsync(null).WaitAsync(UiTestDefaults.Timeout);

            Assert.DoesNotContain(missingItem, vm.ImgListItems!);
            Assert.Equal(1, missingItem.DisposeCount);
            Assert.Contains(toast.Messages,
                m => m.Type == ToastType.Error && m.Message.Contains("不存在"));
        }
        finally
        {
            ToastService.Initialize(null!);
        }
    }

    /// <summary>
    /// 其他删除异常：列表与目标项都应保留，仅提示失败，不破坏浏览状态。
    /// </summary>
    [AvaloniaFact]
    public async Task GenericFailureKeepsListAndTargetItem()
    {
        using var temp = new TemporaryDirectory();
        string pathA = TestImageAssetGenerator.CreatePng(temp.GetFilePath("a.png"));
        string pathB = TestImageAssetGenerator.CreatePng(temp.GetFilePath("b.png"));

        var toast = new ToastViewModel();
        ToastService.Initialize(toast);
        try
        {
            using var designVm = PreviewTestFactory.CreateDesignViewModel();
            var vm = CreateViewModel(designVm, [pathA, pathB]);
            // 注入一个非「文件不存在」的异常，验证列表保留
            vm.DeleteForTests = _ => Task.FromException(new IOException("设备忙"));

            vm.Path = "root";
            await vm.LoadCompletionForTests.WaitAsync(UiTestDefaults.Timeout);

            var itemA = vm.ImgListItems!.Single(i => i.FilePath == pathA);
            vm.SelectedImgItem = itemA;
            await designVm.PendingPreviewLoad.WaitAsync(UiTestDefaults.Timeout);

            await vm.DeleteSelectedImageCommand.ExecuteAsync(null).WaitAsync(UiTestDefaults.Timeout);

            // 异常时保留列表与目标项，且不释放目标
            Assert.Contains(itemA, vm.ImgListItems!);
            Assert.True(File.Exists(pathA));
            Assert.Equal(0, itemA.DisposeCount);
            Assert.Contains(toast.Messages,
                m => m.Type == ToastType.Error && m.Message.Contains("删除失败"));
        }
        finally
        {
            ToastService.Initialize(null!);
        }
    }

    /// <summary>
    /// 删除在途期间目录被切换：只完成原目标文件操作，不向新目录列表追加/移除旧结果，
    /// 目标项恰好释放一次。
    /// </summary>
    [AvaloniaFact]
    public async Task DirectorySwitchDuringDeleteDoesNotPolluteNewList()
    {
        using var tempA = new TemporaryDirectory();
        using var tempB = new TemporaryDirectory();
        using var cacheScope = ThumbnailCacheService.UseTestConfiguration(tempA.GetFilePath("cache"));

        string pathA = TestImageAssetGenerator.CreatePng(tempA.GetFilePath("a.png"));
        string pathB2 = TestImageAssetGenerator.CreatePng(tempB.GetFilePath("c.png"));

        using var designVm = PreviewTestFactory.CreateDesignViewModel();
        var started = new AsyncGate();
        var gate = new AsyncGate();

        var vm = new ImgListBoxViewModel(designVm)
        {
            PathEnumerationForTests = (path, _) => Task.FromResult<IReadOnlyList<string>>(
                path == "A" ? [pathA] : [pathB2]),
        };
        vm.DeleteForTests = async path =>
        {
            started.Release();
            await gate.WaitAsync(UiTestDefaults.Timeout);
            ThumbnailCacheService.Remove(path);
            File.Delete(path);
        };

        vm.Path = "A";
        await vm.LoadCompletionForTests.WaitAsync(UiTestDefaults.Timeout);

        var itemA = vm.ImgListItems!.Single();
        vm.SelectedImgItem = itemA;
        await designVm.PendingPreviewLoad.WaitAsync(UiTestDefaults.Timeout);

        Task deleteTask = vm.DeleteSelectedImageCommand.ExecuteAsync(null);
        await started.WaitAsync(UiTestDefaults.Timeout);

        // 删除在途期间切换目录
        vm.Path = "B";
        await vm.LoadCompletionForTests.WaitAsync(UiTestDefaults.Timeout);
        Assert.Single(vm.ImgListItems!);

        gate.Release();
        await deleteTask.WaitAsync(UiTestDefaults.Timeout);

        // 新目录列表不被旧删除结果污染：仍只有 B2，且不含 A
        Assert.Single(vm.ImgListItems!);
        Assert.Equal(pathB2, vm.ImgListItems![0].FilePath);
        Assert.DoesNotContain(itemA, vm.ImgListItems);

        // 旧目标 A 仍只释放一次（目录切换释放一次，删除收尾的幂等 Dispose 不再增加）
        Assert.Equal(1, itemA.DisposeCount);
        Assert.False(File.Exists(pathA));
    }

    private static ImgListBoxViewModel CreateViewModel(
        WatermarkDesignViewModel designVm, List<string> paths)
        => new(designVm)
        {
            PathEnumerationForTests = (_, _) => Task.FromResult<IReadOnlyList<string>>(paths),
        };

    private static void SaveCache(string sourcePath)
    {
        byte[] png = File.ReadAllBytes(sourcePath);
        ThumbnailCacheService.Save(sourcePath, File.GetLastWriteTimeUtc(sourcePath), png);
    }
}
