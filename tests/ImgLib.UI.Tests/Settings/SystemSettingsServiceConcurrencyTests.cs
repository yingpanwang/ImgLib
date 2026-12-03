using System.ComponentModel;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ImgLib.Services;
using ImgLib.Tests.TestUtilities;
using ImgLib.UI;
using ImgLib.UI.Models;
using ImgLib.UI.Services;
using ImgLib.UI.Tests.TestDoubles;
using ImgLib.UI.Tests.TestUtilities;
using ImgLib.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace ImgLib.UI.Tests.Settings;

/// <summary>
/// 设置相关测试会替换系统设置服务的进程级静态存储，因此声明为不可并行化的集合，
/// 避免与其它读取 <see cref="SystemSettingsService.Current"/> 的用例交叉污染。
/// </summary>
[CollectionDefinition("SystemSettingsIsolation", DisableParallelization = true)]
public sealed class SystemSettingsIsolationCollection
{
}

/// <summary>
/// B5-02 设置单例发布与保存失败通知测试：并发首次访问只发布一个完整实例、
/// 保存成功后才同步 Current、后台保存经 UI 调度更新绑定、保存失败不伪造状态并由 UI 通知。
/// </summary>
[Collection("SystemSettingsIsolation")]
public sealed class SystemSettingsServiceConcurrencyTests
{
    [Fact]
    public async Task ConcurrentFirstAccessPublishesSingleCompleteInstance()
    {
        using var temp = new TemporaryDirectory();
        var store = new SystemSettingsStore(
            temp.GetFilePath("new/SystemSettings.json"),
            temp.GetFilePath("old/SystemSettings.json"));
        store.Save(new SystemSettings { DefaultOutputFormatIndex = 1, JpegQuality = 77 });
        SystemSettingsService.ResetForTesting(store);

        try
        {
            const int workers = 32;
            var results = new SystemSettingsViewModel?[workers];
            using var start = new ManualResetEventSlim(false);
            Task[] tasks = Enumerable.Range(0, workers).Select(index => Task.Run(() =>
            {
                start.Wait(UiTestDefaults.Timeout);
                results[index] = SystemSettingsService.Current;
            })).ToArray();

            start.Set();
            await Task.WhenAll(tasks).WaitAsync(UiTestDefaults.Timeout);

            SystemSettingsViewModel first = Assert.IsType<SystemSettingsViewModel>(results[0]);
            Assert.All(results, item => Assert.Same(first, item));
            Assert.NotNull(first.PreviewSettings);
            Assert.Equal(77, first.JpegQuality);
            Assert.Equal(1, first.DefaultOutputFormatIndex);
        }
        finally
        {
            SystemSettingsService.ResetForTesting(SystemSettingsStore.CreateDefault());
        }
    }

    [AvaloniaFact]
    public void SavePersistsBeforeSynchronizingCurrent()
    {
        using var temp = new TemporaryDirectory();
        string primary = temp.GetFilePath("new/SystemSettings.json");
        var store = new SystemSettingsStore(primary, temp.GetFilePath("old/SystemSettings.json"));
        SystemSettingsService.ResetForTesting(store);

        try
        {
            SystemSettingsViewModel current = SystemSettingsService.Current;
            SystemSettingsService.Save(new SystemSettings { DefaultOutputFormatIndex = 1, JpegQuality = 66 });

            // 保存成功后 Current 视图模型与磁盘内容都反映规范值。
            Assert.Equal(1, current.DefaultOutputFormatIndex);
            Assert.Equal(66, current.JpegQuality);
            SystemSettings? persisted = JsonSerializer.Deserialize(
                File.ReadAllText(primary),
                ImgLibUIJsonContext.Default.SystemSettings);
            Assert.Equal(66, persisted!.JpegQuality);
        }
        finally
        {
            SystemSettingsService.ResetForTesting(SystemSettingsStore.CreateDefault());
        }
    }

    [AvaloniaFact]
    public async Task BackgroundSaveMarshalsBindingUpdateToUiThread()
    {
        using var temp = new TemporaryDirectory();
        var store = new SystemSettingsStore(
            temp.GetFilePath("new/SystemSettings.json"),
            temp.GetFilePath("old/SystemSettings.json"));
        SystemSettingsService.ResetForTesting(store);

        try
        {
            SystemSettingsViewModel current = SystemSettingsService.Current;

            // 以“属性变更事件”作为可观测完成条件，替代固定延时轮询：
            // 后台 Save 通过 Dispatcher.Post 编组回 UI 线程，事件触发即代表回调已执行。
            var updateApplied = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
            {
                if (e.PropertyName == nameof(SystemSettingsViewModel.JpegQuality)
                    && current.JpegQuality == 88)
                {
                    // 记录本次绑定更新实际发生在哪个线程，用于验证编组（marshal）行为。
                    updateApplied.TrySetResult(Dispatcher.UIThread.CheckAccess());
                }
            }

            current.PropertyChanged += OnPropertyChanged;
            try
            {
                await Task.Run(() => SystemSettingsService.Save(new SystemSettings { JpegQuality = 88 }))
                    .WaitAsync(UiTestDefaults.Timeout);

                // 主动排空 UI 调度队列：Post 在 Save 返回前已入队，RunJobs 同步执行到该回调即触发事件，
                // 无需任何固定延时；随后的 await 仅作为超时兜底。
                Dispatcher.UIThread.RunJobs();

                bool appliedOnUiThread = await updateApplied.Task.WaitAsync(UiTestDefaults.Timeout);
                Assert.True(appliedOnUiThread, "绑定更新必须在 UI 线程应用，禁止在后台线程直接修改绑定属性。");
                Assert.Equal(88, current.JpegQuality);
            }
            finally
            {
                current.PropertyChanged -= OnPropertyChanged;
            }
        }
        finally
        {
            SystemSettingsService.ResetForTesting(SystemSettingsStore.CreateDefault());
        }
    }

    [Fact]
    public void SaveFailureDoesNotFakePersistedState()
    {
        var fileSystem = new InMemorySystemSettingsFileSystem { FailOnPublish = true };
        string oldJson = JsonSerializer.Serialize(
            new SystemSettings { JpegQuality = 42 },
            ImgLibUIJsonContext.Default.SystemSettings);
        fileSystem.Seed("primary.json", oldJson);
        var store = new SystemSettingsStore("primary.json", "legacy.json", fileSystem);
        SystemSettingsService.ResetForTesting(store);

        try
        {
            SystemSettingsViewModel current = SystemSettingsService.Current;
            Assert.Equal(42, current.JpegQuality);

            Assert.Throws<IOException>(() => SystemSettingsService.Save(new SystemSettings { JpegQuality = 99 }));

            // 持久化失败后 Current 与磁盘都仍为旧值，绝不伪造“已保存”。
            Assert.Equal(42, SystemSettingsService.Current.JpegQuality);
            Assert.Equal(42, SystemSettingsService.Load().JpegQuality);
        }
        finally
        {
            SystemSettingsService.ResetForTesting(SystemSettingsStore.CreateDefault());
        }
    }

    [AvaloniaFact]
    public void SaveFailureNotifiesUserAndRetainsInput()
    {
        using var temp = new TemporaryDirectory();
        var fileSystem = new InMemorySystemSettingsFileSystem { FailOnPublish = true };
        var store = new SystemSettingsStore("primary.json", "legacy.json", fileSystem);
        SystemSettingsService.ResetForTesting(store);

        var toast = new ToastViewModel();
        ToastService.Initialize(toast);

        try
        {
            using var cacheScope = ThumbnailCacheService.UseTestConfiguration(temp.GetFilePath("cache"));
            var main = new MainWindowViewModel(
                null!,
                new ServiceCollection().BuildServiceProvider(),
                null!,
                toast,
                null!,
                null!,
                null!,
                null!);
            var settingsWindow = new SettingsWindowViewModel
            {
                SystemSettings =
                {
                    DefaultOutputFormatIndex = 1,
                    JpegQuality = 55,
                },
            };

            main.SaveSettings(settingsWindow);
            Dispatcher.UIThread.RunJobs();

            // 失败必须显示错误且绝不显示成功。
            Assert.Contains(toast.Messages, message => message.Type == ToastType.Error);
            Assert.DoesNotContain(toast.Messages, message => message.Type == ToastType.Success);

            // 用户刚输入的值得以保留，可直接重试。
            Assert.Equal(1, settingsWindow.SystemSettings.DefaultOutputFormatIndex);
            Assert.Equal(55, settingsWindow.SystemSettings.JpegQuality);
        }
        finally
        {
            toast.Dispose();
            SystemSettingsService.ResetForTesting(SystemSettingsStore.CreateDefault());
        }
    }

    [AvaloniaFact]
    public void SaveSuccessNotifiesUserAndUpdatesCurrent()
    {
        using var temp = new TemporaryDirectory();
        var store = new SystemSettingsStore(
            temp.GetFilePath("new/SystemSettings.json"),
            temp.GetFilePath("old/SystemSettings.json"));
        SystemSettingsService.ResetForTesting(store);

        var toast = new ToastViewModel();
        ToastService.Initialize(toast);

        try
        {
            using var cacheScope = ThumbnailCacheService.UseTestConfiguration(temp.GetFilePath("cache"));
            var main = new MainWindowViewModel(
                null!,
                new ServiceCollection().BuildServiceProvider(),
                null!,
                toast,
                null!,
                null!,
                null!,
                null!);
            var settingsWindow = new SettingsWindowViewModel
            {
                SystemSettings = { JpegQuality = 72 },
            };

            main.SaveSettings(settingsWindow);
            Dispatcher.UIThread.RunJobs();

            Assert.Contains(toast.Messages, message => message.Type == ToastType.Success);
            Assert.DoesNotContain(toast.Messages, message => message.Type == ToastType.Error);
            Assert.Equal(72, SystemSettingsService.Current.JpegQuality);
        }
        finally
        {
            toast.Dispose();
            SystemSettingsService.ResetForTesting(SystemSettingsStore.CreateDefault());
        }
    }

    [Fact]
    public void OldPublicSignaturesRemainAvailable()
    {
        // 编译期即证明 Current/Load/Save 三个公共签名仍存在且形状不变。
        Func<SystemSettingsViewModel> current = () => SystemSettingsService.Current;
        Func<SystemSettings> load = SystemSettingsService.Load;
        Action<SystemSettings> save = SystemSettingsService.Save;

        Assert.NotNull(current);
        Assert.NotNull(load);
        Assert.NotNull(save);
    }
}
