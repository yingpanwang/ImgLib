using System.Reflection;
using System.Text.RegularExpressions;
using Avalonia.Headless.XUnit;
using ImgLib.UI;
using ImgLib.UI.ViewModels;
using ImgLib.UI.ViewModels.Design;

namespace ImgLib.UI.Tests;

/// <summary>
/// 设计时可移植性回归测试：确保设计时视图模型不依赖开发者本机绝对路径，
/// 并且拼写修正后的新类型与旧公共兼容类型同时可用。
/// </summary>
public sealed class DesignTimePortabilityTests
{
    [Fact]
    public void CorrectlySpelledDesignTypeExistsAndLegacyTypeStaysPublic()
    {
        Assembly assembly = typeof(App).Assembly;
        Type? corrected = assembly.GetType(
            "ImgLib.UI.ViewModels.Design.Design_MainWindowViewModel",
            throwOnError: false);

        Assert.NotNull(corrected);
        Assert.True(typeof(MainWindowViewModel).IsAssignableFrom(corrected));

        Assert.True(typeof(Deisgn_MainWindowViewModel).IsPublic);
        Assert.True(typeof(MainWindowViewModel).IsAssignableFrom(typeof(Deisgn_MainWindowViewModel)));
    }

    [AvaloniaFact]
    public void DesignImgListBoxViewModelStartsWithEmptyCollectionAndNoPath()
    {
        // 使用与 AXAML 设计时数据源一致的无参构造函数，验证真实设计器路径。
        var vm = new Design_ImgListBoxViewModel();

        // 设计时列表不设置目录、不枚举磁盘，因此路径为空且集合为空。
        Assert.True(string.IsNullOrEmpty(vm.Path));
        Assert.NotNull(vm.ImgListItems);
        Assert.Empty(vm.ImgListItems!);
    }

    [AvaloniaFact]
    public void DesignImgListBoxItemUsesProjectRelativePlaceholder()
    {
        using var item = new Design_ImgListBoxItemViewCompatViewModel();

        // 占位路径必须是相对路径，不能指向任何开发者本机绝对路径。
        Assert.False(System.IO.Path.IsPathRooted(item.FilePath));
        Assert.Equal("design-placeholder.png", item.FileName);
        Assert.Equal(".png", item.FileExtension);
    }

    [Fact]
    public void DesignTimeSourcesContainNoAbsolutePaths()
    {
        // 设计时视图模型允许使用空集合/相对占位资源，但绝不能再出现任何驱动器绝对路径或用户主目录。
        string designDirectory = System.IO.Path.Combine(
            FindRepositoryRoot(), "ImgLib.UI", "ViewModels", "Design");
        string[] absolutePathPatterns =
        [
            @"[A-Za-z]:[\\/]",
            @"(^|[\\/])Users[\\/]"
        ];

        var offenders = System.IO.Directory
            .EnumerateFiles(designDirectory, "*.cs", SearchOption.TopDirectoryOnly)
            .Where(file =>
            {
                string text = System.IO.File.ReadAllText(file);
                return absolutePathPatterns.Any(pattern => Regex.IsMatch(text, pattern));
            })
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void RepositoryContainsNoDeveloperSpecificAdministratorPaths()
    {
        // 回归原缺陷：仅针对泄漏的具体开发者用户目录，不误伤通用示例或测试数据。
        string root = FindRepositoryRoot();
        string[] sourceDirectories = ["ImgLib", "ImgLib.UI", Path.Combine("tests", "ImgLib.UI.Tests")];
        var offenders = new List<string>();

        foreach (string sourceDirectory in sourceDirectories)
        {
            string absoluteDirectory = System.IO.Path.Combine(root, sourceDirectory);
            if (!System.IO.Directory.Exists(absoluteDirectory))
                continue;

            offenders.AddRange(System.IO.Directory
                .EnumerateFiles(absoluteDirectory, "*.*", SearchOption.AllDirectories)
                .Where(file => !IsUnderBuildOutput(file))
                .Where(file => file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                    || file.EndsWith(".axaml", StringComparison.OrdinalIgnoreCase))
                .Where(file => Regex.IsMatch(
                    System.IO.File.ReadAllText(file),
                    @"Users[\\/]Administrator",
                    RegexOptions.IgnoreCase)));
        }

        Assert.Empty(offenders);
    }

    private static bool IsUnderBuildOutput(string file)
    {
        string separator = System.IO.Path.DirectorySeparatorChar.ToString();
        return file.Contains($"{separator}bin{separator}", StringComparison.OrdinalIgnoreCase)
            || file.Contains($"{separator}obj{separator}", StringComparison.OrdinalIgnoreCase);
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null
            && !System.IO.File.Exists(System.IO.Path.Combine(directory.FullName, "ImgLib.sln")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return directory!.FullName;
    }
}
