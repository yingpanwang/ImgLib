using ImgLib.UI.Models;
using ImgLib.UI.Services;

namespace ImgLib.AotSmoke;

/// <summary>
/// 场景 9：验证系统设置在"只读安装目录"下仍可保存到用户可写位置，并能从旧位置只读迁移；
/// 保存失败时旧配置不被损坏。对应 REQ-SETTINGS-001—003。
/// </summary>
internal static class SettingsScenario
{
    public static Task RunAsync(string root)
    {
        string settingsRoot = Path.Combine(root, "settings");
        string userDir = Path.Combine(settingsRoot, "user");
        string appDir = Path.Combine(settingsRoot, "app");
        Directory.CreateDirectory(userDir);
        Directory.CreateDirectory(appDir);

        string primaryPath = Path.Combine(userDir, "SystemSettings.json");
        string legacyPath = Path.Combine(appDir, "SystemSettings.json");

        // 旧位置写入有效设置（模拟历史版本残留在安装目录）。
        const string legacyJson =
            "{\"DefaultOutputFormatIndex\":1,\"JpegQuality\":77," +
            "\"PreviewSettings\":{\"AutoPreviewIntervalMs\":123,\"PreviewMaxDimension\":800,\"PreviewMaxPercent\":40}}";
        File.WriteAllText(legacyPath, legacyJson);

        // ── 9a. 新位置缺失时只读回退旧位置，且值完整保留。 ──
        var store = new SystemSettingsStore(primaryPath, legacyPath);
        SystemSettingsLoadResult firstLoad = store.Load();
        SmokeRunner.Require(
            firstLoad.Source == SystemSettingsLoadSource.LegacyFile,
            $"仅存在旧配置时应从 LegacyFile 只读回退，实际 {firstLoad.Source}。");
        SmokeRunner.Require(firstLoad.Settings.DefaultOutputFormatIndex == 1, "旧配置输出格式(1=PNG)未保留。");
        SmokeRunner.Require(firstLoad.Settings.JpegQuality == 77, "旧配置 JPEG 质量(77)未保留。");
        SmokeRunner.Require(
            firstLoad.Settings.PreviewSettings.AutoPreviewIntervalMs == 123
                && firstLoad.Settings.PreviewSettings.PreviewMaxDimension == 800,
            "旧配置预览设置未保留。");
        Console.WriteLine("[信息] 仅旧配置时正确只读回退，格式/质量/预览均保留。");

        // ── 9b. 模拟安装目录只读（旧文件设为只读），保存/迁移仍成功写入用户目录。 ──
        FileAttributes originalLegacyAttributes = File.GetAttributes(legacyPath);
        try
        {
            File.SetAttributes(legacyPath, originalLegacyAttributes | FileAttributes.ReadOnly);

            var newSettings = new SystemSettings
            {
                DefaultOutputFormatIndex = 0,
                JpegQuality = 42,
                PreviewSettings = new PreviewSettings
                {
                    AutoPreviewIntervalMs = 500,
                    PreviewMaxDimension = 640,
                    PreviewMaxPercent = 25f,
                },
            };

            SystemSettings persisted = store.Save(newSettings);
            SmokeRunner.Require(persisted.JpegQuality == 42, "保存返回的规范化质量应为 42。");
            SmokeRunner.Require(File.Exists(primaryPath), "只读安装目录下应成功写入用户目录新设置文件。");

            // 旧文件内容不得被修改（只读迁移：读旧、写新）。
            string legacyAfterSave = File.ReadAllText(legacyPath);
            SmokeRunner.Require(
                legacyAfterSave == legacyJson,
                "迁移保存不应修改只读安装目录中的旧配置内容。");

            Console.WriteLine("[信息] 只读安装目录下保存成功：新设置写入用户目录，旧配置未被修改。");
        }
        finally
        {
            // 恢复属性以允许后续读取与清理。
            File.SetAttributes(legacyPath, originalLegacyAttributes & ~FileAttributes.ReadOnly);
        }

        // ── 9c. 重启（新存储实例）后应从用户目录读取迁移后的设置。 ──
        var reloaded = new SystemSettingsStore(primaryPath, legacyPath);
        SystemSettingsLoadResult secondLoad = reloaded.Load();
        SmokeRunner.Require(
            secondLoad.Source == SystemSettingsLoadSource.PrimaryFile,
            $"迁移后应优先读取 PrimaryFile，实际 {secondLoad.Source}。");
        SmokeRunner.Require(secondLoad.Settings.JpegQuality == 42, "迁移后质量应为 42。");
        SmokeRunner.Require(secondLoad.Settings.DefaultOutputFormatIndex == 0, "迁移后输出格式应为 JPEG(0)。");
        SmokeRunner.Require(
            secondLoad.Settings.PreviewSettings.PreviewMaxDimension == 640,
            "迁移后预览设置应完整保留。");
        Console.WriteLine("[信息] 重启后从用户目录读取到迁移后的完整设置。");

        // ── 9d. 保存失败：用户目录不可用时抛出可诊断异常，且旧配置仍可读、不被损坏。 ──
        string blockedParent = Path.Combine(settingsRoot, "blocked-file");
        File.WriteAllText(blockedParent, "此文件用于阻挡目录创建，模拟保存失败。");
        string failingPrimary = Path.Combine(blockedParent, "SystemSettings.json");

        var failingStore = new SystemSettingsStore(failingPrimary, legacyPath);
        bool threw = false;
        try
        {
            failingStore.Save(new SystemSettings { JpegQuality = 55 });
        }
        catch (IOException)
        {
            threw = true;
        }

        SmokeRunner.Require(threw, "保存到不可用目录时应抛出 IOException 供调用方感知失败。");

        // 旧配置仍可读且内容与初始一致，证明失败未损坏唯一旧副本。
        SystemSettingsLoadResult afterFailure = failingStore.Load();
        SmokeRunner.Require(
            afterFailure.Source == SystemSettingsLoadSource.LegacyFile,
            $"保存失败后旧配置应仍可读，实际来源 {afterFailure.Source}。");
        SmokeRunner.Require(afterFailure.Settings.JpegQuality == 77, "保存失败后旧配置质量应仍为 77（未被覆盖）。");
        Console.WriteLine("[信息] 保存失败已抛出异常，旧配置保持可读且未被损坏。");

        return Task.CompletedTask;
    }
}
