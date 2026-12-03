using System.Collections.Concurrent;
using ImgLib.Services;
using ImgLib.Tests.TestUtilities;

namespace ImgLib.Tests.Exif;

/// <summary>
/// B5-04：以锁内完整快照保护 LoadMappings、ClearCache 与内部只读使用。
/// 覆盖并发读取/ClearCache/修改返回字典的稳定性，以及快照与诊断同代次。
/// </summary>
[Collection(ExifFieldConfigCollection.Name)]
public sealed class ExifFieldConfigConcurrencyTests
{
    private static void Configure(string userDirectory, string appBaseDirectory)
    {
        ExifFieldConfigService.ResetForTests();
        ExifFieldConfigService.UserConfigDirectoryOverride = userDirectory;
        ExifFieldConfigService.AppBaseDirectoryOverride = appBaseDirectory;
        ExifFieldConfigService.ClearCache();
    }

    [Fact]
    public void LoadMappingsReturnsDefensiveCopyEachCall()
    {
        using var user = new TemporaryDirectory();
        using var appBase = new TemporaryDirectory();
        File.WriteAllText(
            Path.Combine(user.RootPath, "ExifFieldMappings.json"),
            """{ "Model": "原始型号" }""");
        Configure(user.RootPath, appBase.RootPath);

        try
        {
            Dictionary<string, string> first = ExifFieldConfigService.LoadMappings();
            // 调用方恶意修改返回字典：不得污染缓存。
            first["Model"] = "被污染";
            first["Injected"] = "注入项";

            Dictionary<string, string> second = ExifFieldConfigService.LoadMappings();

            Assert.NotSame(first, second);
            Assert.Equal("原始型号", second["Model"]);
            Assert.False(second.ContainsKey("Injected"));
            Assert.Single(second);
        }
        finally
        {
            ExifFieldConfigService.ResetForTests();
        }
    }

    [Fact]
    public void SnapshotAndDiagnosticsShareSameGenerationUntilClearCache()
    {
        using var user = new TemporaryDirectory();
        using var appBase = new TemporaryDirectory();
        string path = Path.Combine(user.RootPath, "ExifFieldMappings.json");
        File.WriteAllText(path, """{ "Model": "第一代" }""");
        Configure(user.RootPath, appBase.RootPath);

        try
        {
            ExifFieldMappingResult first = ExifFieldConfigService.LoadMappingsWithDiagnostics();
            ExifFieldMappingResult again = ExifFieldConfigService.LoadMappingsWithDiagnostics();

            // 未 ClearCache 前多次读取应复用同一只读快照实例（无复制、同代次）。
            Assert.Same(first.Mappings, again.Mappings);
            Assert.Equal(ExifFieldMappingSource.UserConfig, again.Source);

            // 修改文件并清理缓存后进入新一代次：映射与来源一起更新。
            File.WriteAllText(path, """{ "Make": "第二代" }""");
            ExifFieldConfigService.ClearCache();

            ExifFieldMappingResult second = ExifFieldConfigService.LoadMappingsWithDiagnostics();
            Assert.NotSame(first.Mappings, second.Mappings);
            Assert.True(second.Mappings.ContainsKey("Make"));
            Assert.False(second.Mappings.ContainsKey("Model"));
        }
        finally
        {
            ExifFieldConfigService.ResetForTests();
        }
    }

    [Fact]
    public async Task ConcurrentReadClearAndMutateRemainsConsistent()
    {
        using var user = new TemporaryDirectory();
        using var appBase = new TemporaryDirectory();
        File.WriteAllText(
            Path.Combine(user.RootPath, "ExifFieldMappings.json"),
            """{ "Make": "并发厂商", "Model": "并发型号" }""");
        Configure(user.RootPath, appBase.RootPath);

        try
        {
            const int workerCount = 8;
            const int iterations = 300;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var errors = new ConcurrentQueue<Exception>();
            var tasks = new Task[workerCount];

            for (int worker = 0; worker < workerCount; worker++)
            {
                int seed = worker;
                tasks[worker] = Task.Run(() =>
                {
                    try
                    {
                        for (int i = 0; i < iterations && !timeout.IsCancellationRequested; i++)
                        {
                            // 1 号线程周期性清理缓存，制造与其他读取的并发竞争。
                            if (seed == 0 && i % 7 == 0)
                            {
                                ExifFieldConfigService.ClearCache();
                                continue;
                            }

                            Dictionary<string, string> snapshot = ExifFieldConfigService.LoadMappings();

                            // 快照必须是完整字典（不出现半初始化）。
                            Assert.Equal(2, snapshot.Count);
                            Assert.Equal("并发厂商", snapshot["Make"]);
                            Assert.Equal("并发型号", snapshot["Model"]);

                            // 修改自己的返回副本不得影响共享缓存。
                            snapshot["Make"] = $"污染-{seed}-{i}";
                            snapshot["Extra"] = "x";

                            ExifFieldMappingResult diagnostics = ExifFieldConfigService.LoadMappingsWithDiagnostics();
                            Assert.Equal(2, diagnostics.Mappings.Count);
                            Assert.Equal("并发型号", diagnostics.Mappings["Model"]);
                        }
                    }
                    catch (Exception ex)
                    {
                        errors.Enqueue(ex);
                    }
                });
            }

            await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(35));
            Assert.Empty(errors);

            // 压力结束后缓存仍应返回完整正确内容。
            Dictionary<string, string> finalMappings = ExifFieldConfigService.LoadMappings();
            Assert.Equal("并发厂商", finalMappings["Make"]);
        }
        finally
        {
            ExifFieldConfigService.ResetForTests();
        }
    }

    [Fact]
    public async Task ClearCacheWhileConcurrentReadersObserveNoPartialState()
    {
        using var user = new TemporaryDirectory();
        using var appBase = new TemporaryDirectory();
        File.WriteAllText(
            Path.Combine(user.RootPath, "ExifFieldMappings.json"),
            """{ "Make": "稳定厂商", "Model": "稳定型号", "ISO": "ISO" }""");
        Configure(user.RootPath, appBase.RootPath);

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var errors = new ConcurrentQueue<Exception>();
            Task[] tasks = Enumerable.Range(0, 6).Select(worker => Task.Run(() =>
            {
                try
                {
                    int i = 0;
                    while (!timeout.IsCancellationRequested && i++ < 500)
                    {
                        if (worker % 2 == 0)
                        {
                            ExifFieldConfigService.ClearCache();
                        }
                        else
                        {
                            Dictionary<string, string> snapshot = ExifFieldConfigService.LoadMappings();
                            Assert.Equal(3, snapshot.Count);
                        }
                    }
                }
                catch (Exception ex)
                {
                    errors.Enqueue(ex);
                }
            })).ToArray();

            await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(25));
            Assert.Empty(errors);
        }
        finally
        {
            ExifFieldConfigService.ResetForTests();
        }
    }
}
