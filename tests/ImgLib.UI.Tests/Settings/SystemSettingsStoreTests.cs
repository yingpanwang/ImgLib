using System.Text.Json;
using ImgLib.Tests.TestUtilities;
using ImgLib.UI;
using ImgLib.UI.Models;
using ImgLib.UI.Services;
using ImgLib.UI.Tests.TestDoubles;

namespace ImgLib.UI.Tests.Settings;

/// <summary>
/// B5-01 系统设置存储测试：新位置优先、旧位置只读迁移、非法 JSON 保留文件、规范化、
/// 原子保存与写入/替换故障注入，全程使用临时目录或内存替身，不写真实用户目录。
/// </summary>
public sealed class SystemSettingsStoreTests
{
    [Fact]
    public void NewLocationTakesPriorityOverLegacyFile()
    {
        using var temp = new TemporaryDirectory();
        string primary = temp.GetFilePath("new/SystemSettings.json");
        string legacy = temp.GetFilePath("old/SystemSettings.json");
        WriteSettings(primary, new SystemSettings { DefaultOutputFormatIndex = 0, JpegQuality = 70 });
        WriteSettings(legacy, new SystemSettings { DefaultOutputFormatIndex = 1, JpegQuality = 20 });

        var store = new SystemSettingsStore(primary, legacy);
        SystemSettingsLoadResult result = store.Load();

        Assert.Equal(SystemSettingsLoadSource.PrimaryFile, result.Source);
        Assert.Equal(70, result.Settings.JpegQuality);
        Assert.Equal(0, result.Settings.DefaultOutputFormatIndex);
        Assert.False(result.UsedLegacyFallback);
    }

    [Fact]
    public void LegacyFileIsReadOnlyFallbackAndMigratesOnNextSave()
    {
        using var temp = new TemporaryDirectory();
        string primary = temp.GetFilePath("new/SystemSettings.json");
        string legacy = temp.GetFilePath("old/SystemSettings.json");
        var legacyModel = new SystemSettings
        {
            DefaultOutputFormatIndex = 1,
            JpegQuality = 33,
            PreviewSettings = new PreviewSettings { ShowHistogram = true, AutoPreviewIntervalMs = 500 },
        };
        WriteSettings(legacy, legacyModel);
        string legacyContentBefore = File.ReadAllText(legacy);

        var store = new SystemSettingsStore(primary, legacy);
        SystemSettingsLoadResult result = store.Load();

        Assert.Equal(SystemSettingsLoadSource.LegacyFile, result.Source);
        Assert.True(result.UsedLegacyFallback);
        Assert.Equal(1, result.Settings.DefaultOutputFormatIndex);
        Assert.Equal(33, result.Settings.JpegQuality);
        Assert.True(result.Settings.PreviewSettings.ShowHistogram);
        Assert.Equal(500, result.Settings.PreviewSettings.AutoPreviewIntervalMs);

        // 读取阶段不得写入新位置，也不改动旧文件。
        Assert.False(File.Exists(primary));
        Assert.Equal(legacyContentBefore, File.ReadAllText(legacy));

        // 下一次显式保存才迁移到新位置，旧文件保持原样且永不被覆盖。
        store.Save(result.Settings);
        Assert.True(File.Exists(primary));
        Assert.Equal(legacyContentBefore, File.ReadAllText(legacy));

        SystemSettingsLoadResult reloaded = new SystemSettingsStore(primary, legacy).Load();
        Assert.Equal(SystemSettingsLoadSource.PrimaryFile, reloaded.Source);
        Assert.Equal(33, reloaded.Settings.JpegQuality);
        Assert.Equal(500, reloaded.Settings.PreviewSettings.AutoPreviewIntervalMs);
    }

    [Fact]
    public void CorruptPrimaryFileIsPreservedAndFallsBackToDefaults()
    {
        using var temp = new TemporaryDirectory();
        string primary = temp.GetFilePath("new/SystemSettings.json");
        string legacy = temp.GetFilePath("old/SystemSettings.json");
        Directory.CreateDirectory(Path.GetDirectoryName(primary)!);
        const string corrupt = "{ this is not valid json ";
        File.WriteAllText(primary, corrupt);

        var store = new SystemSettingsStore(primary, legacy);
        SystemSettingsLoadResult result = store.Load();

        Assert.Equal(SystemSettingsLoadSource.Default, result.Source);
        Assert.NotNull(result.Diagnostic);
        Assert.Equal(SystemSettings.Default.JpegQuality, result.Settings.JpegQuality);

        // 损坏的新文件必须原样保留，绝不自动用默认值覆盖。
        Assert.True(File.Exists(primary));
        Assert.Equal(corrupt, File.ReadAllText(primary));
    }

    [Fact]
    public void SaveRoundTripsThroughSourceGeneratedJsonAndLeavesNoTempFile()
    {
        using var temp = new TemporaryDirectory();
        string primary = temp.GetFilePath("new/SystemSettings.json");
        string legacy = temp.GetFilePath("old/SystemSettings.json");
        var store = new SystemSettingsStore(primary, legacy);

        store.Save(new SystemSettings
        {
            DefaultOutputFormatIndex = 1,
            JpegQuality = 82,
            PreviewSettings = new PreviewSettings { AutoPreview = true, PreviewMaxDimension = 800 },
        });

        string directory = Path.GetDirectoryName(primary)!;
        Assert.True(File.Exists(primary));
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"));

        // 直接使用源生成上下文反序列化磁盘内容，验证 AOT 安全类型信息契约。
        string json = File.ReadAllText(primary);
        SystemSettings? parsed = JsonSerializer.Deserialize(json, ImgLibUIJsonContext.Default.SystemSettings);
        Assert.NotNull(parsed);
        Assert.Equal(1, parsed!.DefaultOutputFormatIndex);
        Assert.Equal(82, parsed.JpegQuality);
        Assert.True(parsed.PreviewSettings.AutoPreview);
    }

    [Fact]
    public void SaveNormalizesFormatQualityAndPreviewValues()
    {
        using var temp = new TemporaryDirectory();
        string primary = temp.GetFilePath("new/SystemSettings.json");
        string legacy = temp.GetFilePath("old/SystemSettings.json");
        var store = new SystemSettingsStore(primary, legacy);

        store.Save(new SystemSettings
        {
            DefaultOutputFormatIndex = 5,
            JpegQuality = 999,
            PreviewSettings = new PreviewSettings
            {
                AutoPreviewIntervalMs = 0,
                PreviewMaxDimension = -3,
                PreviewMaxPercent = 250f,
            },
        });

        SystemSettings reloaded = new SystemSettingsStore(primary, legacy).Load().Settings;
        Assert.Equal(0, reloaded.DefaultOutputFormatIndex);
        Assert.Equal(100, reloaded.JpegQuality);
        Assert.Equal(300, reloaded.PreviewSettings.AutoPreviewIntervalMs);
        Assert.Equal(1200, reloaded.PreviewSettings.PreviewMaxDimension);
        Assert.Equal(50f, reloaded.PreviewSettings.PreviewMaxPercent);
    }

    [Fact]
    public void SaveFailureKeepsExistingFileAndThrows()
    {
        var fileSystem = new InMemorySystemSettingsFileSystem { FailOnPublish = true };
        const string primary = "primary.json";
        const string legacy = "legacy.json";
        string oldJson = JsonSerializer.Serialize(
            new SystemSettings { JpegQuality = 42 },
            ImgLibUIJsonContext.Default.SystemSettings);
        fileSystem.Seed(primary, oldJson);

        var store = new SystemSettingsStore(primary, legacy, fileSystem);

        IOException exception = Assert.Throws<IOException>(
            () => store.Save(new SystemSettings { JpegQuality = 99 }));
        Assert.Contains("保存系统设置失败", exception.Message);

        // 旧正式文件内容保持不变且仍可解析。
        Assert.Equal(oldJson, fileSystem.Read(primary));
        SystemSettings? stillReadable = JsonSerializer.Deserialize(
            fileSystem.Read(primary)!,
            ImgLibUIJsonContext.Default.SystemSettings);
        Assert.Equal(42, stillReadable!.JpegQuality);

        // 失败后本次临时文件被清理，未残留半成品。
        Assert.DoesNotContain(fileSystem.Paths, path => path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));
        Assert.NotEmpty(fileSystem.DeletedPaths);
    }

    [Fact]
    public void TemplateWriteFailureIsDiagnosableAndCreatesNoFile()
    {
        var fileSystem = new InMemorySystemSettingsFileSystem { FailOnWrite = true };
        var store = new SystemSettingsStore("primary.json", "legacy.json", fileSystem);

        IOException exception = Assert.Throws<IOException>(
            () => store.Save(new SystemSettings { JpegQuality = 50 }));

        Assert.Contains("保存系统设置失败", exception.Message);
        Assert.False(fileSystem.Contains("primary.json"));
        Assert.DoesNotContain(fileSystem.Paths, path => path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CreateDirectoryFailureKeepsTargetFileUntouched()
    {
        using var temp = new TemporaryDirectory();
        // 让新位置的父路径是一个普通文件，Directory.CreateDirectory 将失败（跨平台稳定）。
        string blocker = temp.GetFilePath("blocker");
        File.WriteAllText(blocker, "occupied");
        string primary = Path.Combine(blocker, "SystemSettings.json");
        string legacy = temp.GetFilePath("old/SystemSettings.json");
        var store = new SystemSettingsStore(primary, legacy);

        Assert.Throws<IOException>(() => store.Save(new SystemSettings { JpegQuality = 60 }));

        // 阻塞文件不受影响、未被当作目录或配置覆盖。
        Assert.True(File.Exists(blocker));
        Assert.Equal("occupied", File.ReadAllText(blocker));
    }

    [Fact]
    public void MissingFilesReturnSafeDefaultsWithoutSideEffects()
    {
        using var temp = new TemporaryDirectory();
        string primary = temp.GetFilePath("new/SystemSettings.json");
        string legacy = temp.GetFilePath("old/SystemSettings.json");

        SystemSettingsLoadResult result = new SystemSettingsStore(primary, legacy).Load();

        Assert.Equal(SystemSettingsLoadSource.Default, result.Source);
        Assert.Null(result.Diagnostic);
        Assert.Equal(SystemSettings.Default.JpegQuality, result.Settings.JpegQuality);
        Assert.False(File.Exists(primary));
        Assert.False(File.Exists(legacy));
    }

    private static void WriteSettings(string path, SystemSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(settings, ImgLibUIJsonContext.Default.SystemSettings));
    }
}
