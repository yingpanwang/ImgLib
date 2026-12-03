using ImgLib.Services;

namespace ImgLib.AotSmoke;

/// <summary>
/// 场景 1：验证 EXIF 自定义映射在运行时真实生效，且非法配置回退默认并给出诊断。
/// 对应 REQ-META-002（AOT 自定义映射）与 REQ-META-003（失败可见可回退）。
/// </summary>
internal static class ExifMappingScenario
{
    public static Task RunAsync(string root)
    {
        string userDir = Path.Combine(root, "exif-user");
        string appDir = Path.Combine(root, "exif-app");
        Directory.CreateDirectory(userDir);
        Directory.CreateDirectory(appDir);

        // 通过测试注入点指向临时目录，避免读写真实用户配置。
        ExifFieldConfigService.UserConfigDirectoryOverride = userDir;
        ExifFieldConfigService.AppBaseDirectoryOverride = appDir;

        try
        {
            // ── 1a. 有效自定义映射：覆盖一个字段，断言映射结果确实显示覆盖名。 ──
            string userFile = Path.Combine(userDir, "ExifFieldMappings.json");
            File.WriteAllText(userFile, "{\"Make\":\"自定义制造商A\"}");
            ExifFieldConfigService.ClearCache();

            ExifFieldMappingResult loaded = ExifFieldConfigService.LoadMappingsWithDiagnostics();
            SmokeRunner.Require(
                loaded.Source == ExifFieldMappingSource.UserConfig,
                $"有效自定义映射来源应为 UserConfig，实际为 {loaded.Source}。");
            SmokeRunner.Require(
                loaded.Status == ExifFieldMappingStatus.Loaded,
                $"有效自定义映射状态应为 Loaded，实际为 {loaded.Status}。");

            Dictionary<string, string> mappings = ExifFieldConfigService.LoadMappings();
            SmokeRunner.Require(
                mappings.TryGetValue("Make", out string? custom) && custom == "自定义制造商A",
                $"自定义映射未生效：Make={custom ?? "<缺失>"}");

            Console.WriteLine($"[信息] 自定义映射已生效：Make -> {custom}");

            // ── 1b. 非法 JSON：断言回退内置默认且有可诊断警告，不抛异常。 ──
            File.WriteAllText(userFile, "{ 这不是合法 JSON ");
            ExifFieldConfigService.ClearCache();

            ExifFieldMappingResult malformed = ExifFieldConfigService.LoadMappingsWithDiagnostics();
            SmokeRunner.Require(
                malformed.Source == ExifFieldMappingSource.Default,
                $"非法 JSON 应回退 Default，实际来源 {malformed.Source}。");
            SmokeRunner.Require(
                malformed.Status == ExifFieldMappingStatus.MalformedJson,
                $"非法 JSON 应被分类为 MalformedJson，实际 {malformed.Status}。");
            SmokeRunner.Require(malformed.HasConfigProblem, "非法 JSON 应标记为配置问题以触发 UI 警告。");
            SmokeRunner.RequireNotEmpty(malformed.DiagnosticMessage, "非法 JSON 应提供诊断信息。");
            SmokeRunner.Require(
                malformed.Mappings.TryGetValue("Make", out string? defaultName) && defaultName == "制造商",
                "非法 JSON 回退后默认映射 Make 应仍为“制造商”。");

            Console.WriteLine($"[信息] 非法 JSON 已回退默认并给出诊断：{malformed.DiagnosticMessage}");

            // ── 1c. 空对象：断言回退默认且分类为 EmptyMapping。 ──
            File.WriteAllText(userFile, "{}");
            ExifFieldConfigService.ClearCache();
            ExifFieldMappingResult empty = ExifFieldConfigService.LoadMappingsWithDiagnostics();
            SmokeRunner.Require(
                empty.Source == ExifFieldMappingSource.Default
                    && empty.Status == ExifFieldMappingStatus.EmptyMapping
                    && empty.HasConfigProblem,
                $"空映射应回退 Default 且分类为 EmptyMapping，实际 {empty.Source}/{empty.Status}。");

            Console.WriteLine("[信息] 空映射回退默认并标记配置问题。");
        }
        finally
        {
            ExifFieldConfigService.ResetForTests();
        }

        return Task.CompletedTask;
    }
}
