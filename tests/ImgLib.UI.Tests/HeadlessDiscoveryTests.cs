using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Headless.XUnit;
using ImgLib.UI.Tests.TestDoubles;
using ImgLib.UI.ViewModels;
using ImgLib.UI.ViewModels.Design;

namespace ImgLib.UI.Tests;

public sealed class HeadlessDiscoveryTests
{
    [AvaloniaFact]
    public void HeadlessWindowExecutesLayoutAndUpdatesACompiledStyleBinding()
    {
        var source = new BindableText { Text = "初始文本" };
        var textBlock = new TextBlock();
        using IDisposable binding = textBlock.Bind(
            TextBlock.TextProperty,
            new Binding(nameof(BindableText.Text)) { Source = source });
        var window = new Window
        {
            Width = 200,
            Height = 100,
            Content = textBlock
        };

        try
        {
            window.Show();
            textBlock.Measure(new Size(200, 100));

            Assert.True(textBlock.DesiredSize.Width > 0, "Headless 平台未执行真实文本测量。");
            Assert.Equal("初始文本", textBlock.Text);

            source.Text = "已更新文本";
            Assert.Equal("已更新文本", textBlock.Text);
        }
        finally
        {
            // 断言失败也关闭平台窗口，避免句柄泄漏影响同进程的其他 Headless 用例。
            window.Close();
        }
    }

    [Fact]
    public void LegacyCommandAndDesignTimeTypeRemainPublic()
    {
        PropertyInfo? legacyCommand = typeof(WatermarkSettingsViewModel).GetProperty(
            "SaveWartermarkSettingsCommand",
            BindingFlags.Instance | BindingFlags.Public);

        Assert.NotNull(legacyCommand);
        Assert.True(typeof(Deisgn_MainWindowViewModel).IsPublic);
    }

    [Fact]
    public void UiInternalsAreExposedOnlyToDeclaredTestAssemblies()
    {
        string[] actual = typeof(App).Assembly
            .GetCustomAttributes(typeof(InternalsVisibleToAttribute), inherit: false)
            .Cast<InternalsVisibleToAttribute>()
            .Select(attribute => attribute.AssemblyName)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        // 除两个测试程序集外，仅独立非产品的 AOT Smoke 宿主可访问内部实现。
        Assert.Equal(["ImgLib.AotSmoke", "ImgLib.Tests", "ImgLib.UI.Tests"], actual);
    }
}
