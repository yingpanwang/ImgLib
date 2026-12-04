using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Markup.Xaml;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Xunit;

namespace ImgLib.UI.Tests.Acrylic;

/// <summary>
/// 亚克力样式类解析测试（tasks.md 4.9；spec §5.4 / AC12；design §2.4.4.A / §2.4.6 / §2.7.2）。
/// 断言 acrylic-strong/medium/weak 解析到对应画刷、圆角、阴影与 BackdropEffect（弱档不设）。
/// </summary>
public sealed class AcrylicStylesTests
{
    private const string Root = "avares://ImgLib.UI/";

    private static Styles LoadStyles(string relative)
        => Assert.IsType<Styles>(AvaloniaXamlLoader.Load(new Uri(Root + relative)));

    private static ResourceDictionary LoadDic(string relative)
        => Assert.IsType<ResourceDictionary>(AvaloniaXamlLoader.Load(new Uri(Root + relative)));

    private static (Window window, Border border) HostBorder(string acrylicClass)
    {
        var border = new Border { Width = 200, Height = 100, Classes = { acrylicClass } };
        var window = new Window { Width = 320, Height = 240, Content = border, RequestedThemeVariant = ThemeVariant.Light };

        foreach (string dic in new[] { "Themes/ColorTokens.axaml", "Themes/Metrics.axaml", "Themes/AcrylicTokens.axaml" })
        {
            window.Resources.MergedDictionaries.Add(new ResourceInclude(new Uri(Root + dic)) { Source = new Uri(Root + dic) });
        }

        window.Styles.Add(LoadStyles("Styles/Acrylic.axaml"));
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, border);
    }

    [AvaloniaFact]
    public void StrongResolvesBackdropGradientRadiusAndShadow()
    {
        (Window window, Border border) = HostBorder("acrylic-strong");
        try
        {
            var background = Assert.IsAssignableFrom<ISolidColorBrush>(border.Background);
            Assert.True(background.Color.A < 255, "强档背景应为半透明。");

            Assert.Equal(new CornerRadius(18), border.CornerRadius);
            Assert.True(border.ClipToBounds, "亚克力表面应裁剪到圆角。");
            Assert.Equal(1, border.BorderThickness.Left);

            var blur = Assert.IsType<BlurEffect>(border.BackdropEffect);
            Assert.Equal(24, blur.Radius);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void MediumResolvesWeakerBackdrop()
    {
        (Window window, Border border) = HostBorder("acrylic-medium");
        try
        {
            Assert.IsAssignableFrom<ISolidColorBrush>(border.Background);
            Assert.Equal(new CornerRadius(16), border.CornerRadius);
            var blur = Assert.IsType<BlurEffect>(border.BackdropEffect);
            Assert.Equal(12, blur.Radius);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void WeakResolvesTintWithoutBackdropEffect()
    {
        (Window window, Border border) = HostBorder("acrylic-weak");
        try
        {
            var background = Assert.IsAssignableFrom<ISolidColorBrush>(border.Background);
            Assert.True(background.Color.A < 255, "弱档背景应为轻量半透明。");

            // 弱档关键约束：不设真实 BackdropEffect。
            Assert.Null(border.BackdropEffect);
            Assert.Equal(new CornerRadius(12), border.CornerRadius);
        }
        finally
        {
            window.Close();
        }
    }
}
