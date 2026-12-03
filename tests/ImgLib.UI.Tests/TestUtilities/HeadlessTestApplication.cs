using Avalonia;
using Avalonia.Headless;

// 整个 UI 测试程序集共用同一 Headless 应用，避免测试间重复初始化平台服务。
[assembly: AvaloniaTestApplication(typeof(ImgLib.UI.Tests.TestUtilities.HeadlessTestApplicationBuilder))]

namespace ImgLib.UI.Tests.TestUtilities;

public sealed class HeadlessTestApplication : Application
{
}

public static class HeadlessTestApplicationBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<HeadlessTestApplication>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions
            {
                UseHeadlessDrawing = true
            });
    }
}
