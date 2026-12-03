using ImgLib.Services;
using ImgLib.Tests.TestUtilities;

namespace ImgLib.Tests.Exif;

/// <summary>
/// 串行执行 EXIF 配置服务相关用例：服务使用进程级静态缓存与路径覆盖，
/// 关闭该集合的并行执行可避免用例间互相污染。
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ExifFieldConfigCollection
{
    public const string Name = "ExifFieldConfigSerial";
}

/// <summary>
/// B5-03：AOT 源生成读取、来源顺序与故障回退诊断。
/// 所有配置文件均落在临时目录，不依赖开发者环境。
/// </summary>
[Collection(ExifFieldConfigCollection.Name)]
public sealed class ExifFieldConfigServiceTests
{
    private static void Configure(string userDirectory, string appBaseDirectory)
    {
        ExifFieldConfigService.ResetForTests();
        ExifFieldConfigService.UserConfigDirectoryOverride = userDirectory;
        ExifFieldConfigService.AppBaseDirectoryOverride = appBaseDirectory;
        ExifFieldConfigService.ClearCache();
    }

    private static void WriteConfig(string directory, string json)
        => File.WriteAllText(Path.Combine(directory, "ExifFieldMappings.json"), json);

    [Fact]
    public void UserConfigOverridesAppBaseConfig()
    {
        using var user = new TemporaryDirectory();
        using var appBase = new TemporaryDirectory();
        WriteConfig(user.RootPath, """{ "Model": "用户自定义型号" }""");
        WriteConfig(appBase.RootPath, """{ "Model": "应用基目录型号", "Make": "应用基目录厂商" }""");
        Configure(user.RootPath, appBase.RootPath);

        try
        {
            ExifFieldMappingResult result = ExifFieldConfigService.LoadMappingsWithDiagnostics();

            Assert.Equal(ExifFieldMappingSource.UserConfig, result.Source);
            Assert.Equal(ExifFieldMappingStatus.Loaded, result.Status);
            Assert.Equal("用户自定义型号", result.Mappings["Model"]);
            Assert.False(result.Mappings.ContainsKey("Make"));
            Assert.False(result.HasConfigProblem);
        }
        finally
        {
            ExifFieldConfigService.ResetForTests();
        }
    }

    [Fact]
    public void AppBaseConfigUsedWhenUserConfigMissing()
    {
        using var user = new TemporaryDirectory();
        using var appBase = new TemporaryDirectory();
        WriteConfig(appBase.RootPath, """{ "Model": "兼容文件型号" }""");
        Configure(user.RootPath, appBase.RootPath);

        try
        {
            ExifFieldMappingResult result = ExifFieldConfigService.LoadMappingsWithDiagnostics();

            Assert.Equal(ExifFieldMappingSource.AppBaseConfig, result.Source);
            Assert.Equal(ExifFieldMappingStatus.Loaded, result.Status);
            Assert.Equal("兼容文件型号", result.Mappings["Model"]);
        }
        finally
        {
            ExifFieldConfigService.ResetForTests();
        }
    }

    [Fact]
    public void MissingConfigFallsBackToDefaultsWithoutProblem()
    {
        using var user = new TemporaryDirectory();
        using var appBase = new TemporaryDirectory();
        Configure(user.RootPath, appBase.RootPath);

        try
        {
            ExifFieldMappingResult result = ExifFieldConfigService.LoadMappingsWithDiagnostics();
            Dictionary<string, string> mappings = ExifFieldConfigService.LoadMappings();

            Assert.Equal(ExifFieldMappingSource.Default, result.Source);
            Assert.Equal(ExifFieldMappingStatus.Missing, result.Status);
            Assert.True(result.IsFallbackToDefault);
            // 纯缺失属正常默认，不应触发 UI 提示。
            Assert.False(result.HasConfigProblem);
            Assert.Equal("相机型号", mappings["Model"]);
            Assert.Equal("快门次数", mappings["ShutterCount"]);
        }
        finally
        {
            ExifFieldConfigService.ResetForTests();
        }
    }

    [Fact]
    public void MalformedJsonFallsBackToDefaultWithProblem()
    {
        using var user = new TemporaryDirectory();
        using var appBase = new TemporaryDirectory();
        WriteConfig(user.RootPath, "{ this is not valid json ");
        Configure(user.RootPath, appBase.RootPath);

        try
        {
            ExifFieldMappingResult result = ExifFieldConfigService.LoadMappingsWithDiagnostics();

            Assert.Equal(ExifFieldMappingSource.Default, result.Source);
            Assert.Equal(ExifFieldMappingStatus.MalformedJson, result.Status);
            Assert.True(result.HasConfigProblem);
            Assert.False(string.IsNullOrWhiteSpace(result.DiagnosticMessage));
            // 回退后默认字段仍完整可用。
            Assert.Equal("相机型号", result.Mappings["Model"]);
        }
        finally
        {
            ExifFieldConfigService.ResetForTests();
        }
    }

    [Fact]
    public void EmptyMappingFallsBackToDefaultWithProblem()
    {
        using var user = new TemporaryDirectory();
        using var appBase = new TemporaryDirectory();
        WriteConfig(user.RootPath, "{}");
        Configure(user.RootPath, appBase.RootPath);

        try
        {
            ExifFieldMappingResult result = ExifFieldConfigService.LoadMappingsWithDiagnostics();

            Assert.Equal(ExifFieldMappingStatus.EmptyMapping, result.Status);
            Assert.Equal(ExifFieldMappingSource.Default, result.Source);
            Assert.True(result.HasConfigProblem);
            Assert.NotEmpty(result.Mappings);
            Assert.Equal("焦距", result.Mappings["FocalLength"]);
        }
        finally
        {
            ExifFieldConfigService.ResetForTests();
        }
    }

    [Fact]
    public void ArrayRootIsReportedAsStructureError()
    {
        using var user = new TemporaryDirectory();
        using var appBase = new TemporaryDirectory();
        WriteConfig(user.RootPath, """[ "Model", "Make" ]""");
        Configure(user.RootPath, appBase.RootPath);

        try
        {
            ExifFieldMappingResult result = ExifFieldConfigService.LoadMappingsWithDiagnostics();

            Assert.Equal(ExifFieldMappingStatus.StructureError, result.Status);
            Assert.Equal(ExifFieldMappingSource.Default, result.Source);
            Assert.True(result.HasConfigProblem);
            Assert.Equal("制造商", result.Mappings["Make"]);
        }
        finally
        {
            ExifFieldConfigService.ResetForTests();
        }
    }

    [Fact]
    public void NonStringValueIsReportedAsStructureError()
    {
        using var user = new TemporaryDirectory();
        using var appBase = new TemporaryDirectory();
        WriteConfig(user.RootPath, """{ "Model": 123 }""");
        Configure(user.RootPath, appBase.RootPath);

        try
        {
            ExifFieldMappingResult result = ExifFieldConfigService.LoadMappingsWithDiagnostics();

            Assert.Equal(ExifFieldMappingStatus.StructureError, result.Status);
            Assert.True(result.HasConfigProblem);
        }
        finally
        {
            ExifFieldConfigService.ResetForTests();
        }
    }

    [Fact]
    public void InvalidUserConfigFallsBackToValidAppBaseConfig()
    {
        using var user = new TemporaryDirectory();
        using var appBase = new TemporaryDirectory();
        WriteConfig(user.RootPath, "{ broken ");
        WriteConfig(appBase.RootPath, """{ "Model": "兼容回退型号" }""");
        Configure(user.RootPath, appBase.RootPath);

        try
        {
            ExifFieldMappingResult result = ExifFieldConfigService.LoadMappingsWithDiagnostics();

            // 用户文件损坏时继续尝试下一来源，最终采用应用基目录的有效文件。
            Assert.Equal(ExifFieldMappingSource.AppBaseConfig, result.Source);
            Assert.Equal(ExifFieldMappingStatus.Loaded, result.Status);
            Assert.Equal("兼容回退型号", result.Mappings["Model"]);
            Assert.False(result.HasConfigProblem);
        }
        finally
        {
            ExifFieldConfigService.ResetForTests();
        }
    }

    [Fact]
    public void LoadMappingsReturnsFullyUsableDictionary()
    {
        using var user = new TemporaryDirectory();
        using var appBase = new TemporaryDirectory();
        WriteConfig(user.RootPath, """{ "Model": "源生成读取型号", "Make": "源生成厂商" }""");
        Configure(user.RootPath, appBase.RootPath);

        try
        {
            Dictionary<string, string> mappings = ExifFieldConfigService.LoadMappings();

            Assert.Equal(2, mappings.Count);
            Assert.Equal("源生成读取型号", mappings["Model"]);
            Assert.Equal("源生成厂商", mappings["Make"]);
        }
        finally
        {
            ExifFieldConfigService.ResetForTests();
        }
    }
}
