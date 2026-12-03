using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Shapes;
using Avalonia.Headless.XUnit;
using Avalonia.Markup.Xaml;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ImgLib.UI.Tests.TestUtilities;
using Path = Avalonia.Controls.Shapes.Path;

namespace ImgLib.UI.Tests.ControlStyles;

/// <summary>
/// 基础控件样式 Headless 测试（tasks.md 任务组 3；spec §5.6 / §7.3、§7.4、§7.6）。
/// <para>
/// 覆盖内容：
/// 1) <c>Styles/Controls.axaml</c> 与 <c>Styles/Focus.axaml</c> 可被加载为合法 Styles；
/// 2) 按钮统一高度 28、图标按钮固定 28×28（1.5 尺寸断言）；
/// 3) 输入控件应用模板且高度达标、存在 PART_BorderElement 模板部件；
/// 4) 焦点基座：可交互控件具备 FocusAdorner（统一 2px 焦点环）；
/// 5) 新增悬停/选中语义令牌在 Light/Dark 双套可解析，且焦点环颜色与强调色可区分。
/// </para>
/// <para>
/// 隔离策略：样式与资源注入到<b>每个测试私有的 Window</b>（window.Styles / window.Resources），
/// 不污染整个测试程序集共享的 <see cref="Application"/>，避免影响既有 300+ 用例。
/// </para>
/// </summary>
public sealed class ControlStylesTests
{
    private const string UiAssetRoot = "avares://ImgLib.UI/";

    [AvaloniaFact]
    public void StyleFilesLoadAsValidStyles()
    {
        var controls = LoadStyles("Styles/Controls.axaml");
        var focus = LoadStyles("Styles/Focus.axaml");

        Assert.True(controls.Count > 0, "Controls.axaml 未包含任何样式。");
        Assert.True(focus.Count > 0, "Focus.axaml 未包含任何焦点环样式。");
    }

    [AvaloniaFact]
    public void ButtonsShareHeight28AndIconButtonIs28x28()
    {
        var panel = new StackPanel { Spacing = 8 };
        var primary = new Button { Content = "确定", Classes = { "primary" } };
        var secondary = new Button { Content = "取消", Classes = { "secondary" } };
        var icon = new Button { Content = CreateIcon(), Classes = { "icon-button" } };
        panel.Children.Add(primary);
        panel.Children.Add(secondary);
        panel.Children.Add(icon);

        using var host = new StyleHostWindow(panel);
        host.ShowAndLayout();

        // 统一高度 28：主/次按钮高 ≥28（含图标按钮 28×28 命中区，spec §5.6 / §7.3）。
        VisualTreeTestHelpers.AssertMinimumHitTarget(primary, VisualTreeTestHelpers.MinimumControlSize, 28);
        VisualTreeTestHelpers.AssertMinimumHitTarget(secondary, VisualTreeTestHelpers.MinimumControlSize, 28);
        VisualTreeTestHelpers.AssertMinimumHitTarget(icon, 28, 28);

        Assert.True(icon.Bounds.Width >= 27.5, $"图标按钮宽度应为 28，实际 {icon.Bounds.Width:0.#}。");
    }

    [AvaloniaFact]
    public void TextBoxUsesTemplateAndMeetsHeight()
    {
        var panel = new StackPanel();
        var textBox = new TextBox { Text = "示例", Width = 200 };
        panel.Children.Add(textBox);

        using var host = new StyleHostWindow(panel);
        host.ShowAndLayout();

        Assert.True(textBox.Bounds.Height >= 27.5, $"文本框高度应 ≥28，实际 {textBox.Bounds.Height:0.#}。");

        // 输入控件应用 SurfaceSunken 底 + BorderStrong 边框（design §2.3.6 统一外观）。
        var tokens = LoadDictionary("Themes/ColorTokens.axaml");
        Assert.True(tokens.TryGetResource("SurfaceSunkenBrush", ThemeVariant.Light, out object? sunkenValue));
        Assert.True(tokens.TryGetResource("BorderStrongBrush", ThemeVariant.Light, out object? borderValue));

        var expectedBackground = Assert.IsAssignableFrom<ISolidColorBrush>(sunkenValue).Color;
        var expectedBorder = Assert.IsAssignableFrom<ISolidColorBrush>(borderValue).Color;

        var actualBackground = Assert.IsAssignableFrom<ISolidColorBrush>(textBox.Background).Color;
        var actualBorder = Assert.IsAssignableFrom<ISolidColorBrush>(textBox.BorderBrush).Color;
        Assert.Equal(expectedBackground, actualBackground);
        Assert.Equal(expectedBorder, actualBorder);

        // 模板已实例化（存在 Border 视觉后代），说明未破坏 FluentTheme 模板约定。
        Assert.NotEmpty(textBox.GetVisualDescendants().OfType<Border>());
    }

    [AvaloniaFact]
    public void InteractiveControlsExposeFocusAdorner()
    {
        var panel = new StackPanel { Spacing = 8 };
        var button = new Button { Content = "确定", Classes = { "primary" } };
        var textBox = new TextBox { Width = 160 };
        var listBox = new ListBox { ItemsSource = new[] { "A", "B" } };
        panel.Children.Add(button);
        panel.Children.Add(textBox);
        panel.Children.Add(listBox);

        using var host = new StyleHostWindow(panel);
        host.ShowAndLayout();

        // Focus.axaml 为可聚焦控件注入统一的 FocusAdorner（2px 焦点环），键盘 Tab 时可见。
        Assert.NotNull(button.FocusAdorner);
        Assert.NotNull(textBox.FocusAdorner);

        ListBoxItem? item = listBox.GetVisualDescendants().OfType<ListBoxItem>().FirstOrDefault();
        Assert.NotNull(item);
        Assert.NotNull(item!.FocusAdorner);
    }

    [AvaloniaFact]
    public void SemanticHoverAndSelectedBrushesExistInBothVariants()
    {
        var tokens = LoadDictionary("Themes/ColorTokens.axaml");

        foreach (ThemeVariant variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            foreach (string key in new[] { "SurfaceHoverBrush", "SurfaceSelectedBrush" })
            {
                Assert.True(
                    tokens.TryGetResource(key, variant, out object? value),
                    $"ColorTokens 在 {variant} 下缺少交互态语义键 {key}。");
                Assert.IsAssignableFrom<IBrush>(value);
            }
        }
    }

    [AvaloniaFact]
    public void FocusRingColorDiffersFromAccent()
    {
        var tokens = LoadDictionary("Themes/ColorTokens.axaml");
        var metrics = LoadDictionary("Themes/Metrics.axaml");

        Assert.True(tokens.TryGetResource("AccentBrush", ThemeVariant.Light, out object? accentValue));
        Assert.True(metrics.TryGetResource("FocusRingBrush", ThemeVariant.Default, out object? focusValue));

        Color accent = Assert.IsAssignableFrom<ISolidColorBrush>(accentValue).Color;
        Color focus = Assert.IsAssignableFrom<ISolidColorBrush>(focusValue).Color;

        // 焦点环与强调色需可区分（spec §5.7.2 / §7.4：焦点环与强调色区分且可见）。
        Assert.NotEqual(accent, focus);
    }

    private static Path CreateIcon()
        => new() { Data = Geometry.Parse("M0,0 L10,10 L0,10 Z"), Width = 16, Height = 16 };

    private static Styles LoadStyles(string relativePath)
        => Assert.IsType<Styles>(AvaloniaXamlLoader.Load(new Uri(UiAssetRoot + relativePath)));

    private static ResourceDictionary LoadDictionary(string relativePath)
        => Assert.IsType<ResourceDictionary>(AvaloniaXamlLoader.Load(new Uri(UiAssetRoot + relativePath)));

    /// <summary>
    /// 每个用例独立的样式宿主窗口：把真实主题令牌与 B1 控件/焦点样式注入到该窗口，
    /// 提供真实模板测量环境。FluentTheme 必须安装在 Application 级才能提供控件 ControlTheme
    /// （模板），故此处仅安装一次到共享 Application（贴近生产 App.axaml 行为，不影响断言语义）；
    /// 而 B1 控件/焦点样式与令牌字典始终作用域限定到本窗口，避免污染其它用例。
    /// </summary>
    private sealed class StyleHostWindow : IDisposable
    {
        private static readonly object ThemeSync = new();

        private readonly Window _window;

        public StyleHostWindow(Control content)
        {
            EnsureFluentTheme();

            _window = new Window
            {
                Width = 420,
                Height = 460,
                Content = content
            };

            // 主题变体固定为浅色，保证测量/颜色断言的确定性。
            _window.RequestedThemeVariant = ThemeVariant.Light;

            // 合并真实令牌字典（与生产 App.axaml 一致）。
            foreach (string dictionary in new[]
                     {
                         "Themes/ColorTokens.axaml", "Themes/Metrics.axaml",
                         "Themes/Icons.axaml", "Themes/LegacyAliases.axaml"
                     })
            {
                var uri = new Uri(UiAssetRoot + dictionary);
                _window.Resources.MergedDictionaries.Add(new ResourceInclude(uri) { Source = uri });
            }

            // B1 控件样式与焦点环作用域到本窗口（覆盖 Fluent 默认）。
            _window.Styles.Add(LoadStyles("Styles/Controls.axaml"));
            _window.Styles.Add(LoadStyles("Styles/Focus.axaml"));
        }

        private static void EnsureFluentTheme()
        {
            if (Application.Current is not { } application)
                return;

            // Avalonia Headless 可能在每个用例重建 Application，故按当前实例检测而非静态标志，
            // 避免后续用例拿到没有 FluentTheme（因而无控件模板）的新 Application。
            lock (ThemeSync)
            {
                if (application.Styles.OfType<FluentTheme>().Any())
                    return;

                application.Styles.Add(new FluentTheme());
            }
        }

        public void ShowAndLayout()
        {
            _window.Show();
            Dispatcher.UIThread.RunJobs();
        }

        public void Dispose() => _window.Close();
    }
}
