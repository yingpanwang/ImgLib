using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ImgLib.UI.Tests.TestDoubles;
using ImgLib.UI.Tests.TestUtilities;
using ImgLib.UI.ViewModels;
using ImgLib.UI.Views;
using Path = Avalonia.Controls.Shapes.Path;

namespace ImgLib.UI.Tests.BusinessViews;

/// <summary>
/// B3 业务视图重构 Headless 测试（tasks.md 任务组 5 / 5.8 集成验证）。
/// <para>
/// 覆盖 tasks.md 5.1–5.7 的可自动化验收点：宽度自适应（无固定 MinWidth）、空状态矢量图标、
/// 折叠/排序/文字按钮命中区、仅图标控件可访问名、字号无 &lt;10pt、emoji 已矢量化、文本截断属性。
/// </para>
/// <para>
/// 隔离策略：每个用例创建私有 Window，注入真实主题令牌字典与 Typography/Controls/Focus 样式，
/// 贴近生产 App.axaml 的样式作用域，不污染共享 Application（避免影响既有 300+ 用例）。
/// 人工视觉项（签名元素观感、深浅色）无法自动化，已在 B3 报告中单列记录。
/// </para>
/// </summary>
public sealed class BusinessViewRefactorTests
{
    private const string UiAssetRoot = "avares://ImgLib.UI/";

    // ───────────────────────── 5.1 图片列表 ─────────────────────────

    [AvaloniaFact]
    public void ImageListItemHasNoFixedMinWidthAndTrimsLongName()
    {
        TestResourcePalette.Ensure();
        TestResourcePalette.EnsureSemanticPalette();

        var item = new ImgListBoxItemViewCompat();
        using var host = new ViewHost(item);

        // 移除 MinWidth=380：卡片内不应存在 MinWidth≥380 的 Border（spec §5.11.2 / §7.9）。
        Border[] wideBorders = item.GetVisualDescendants().OfType<Border>()
            .Where(border => border.MinWidth >= 380)
            .ToArray();
        Assert.Empty(wideBorders);

        // 长文件名以 CharacterEllipsis 省略，不破坏布局（spec §5.11.1）。
        Assert.Contains(
            item.GetVisualDescendants().OfType<TextBlock>(),
            text => text.TextTrimming == TextTrimming.CharacterEllipsis);

        // 缩略图固定 100×82 宽高比占位（加载前用 ThumbPlaceholderBg 令牌）。
        Assert.Contains(
            item.GetVisualDescendants().OfType<Border>(),
            border => Math.Abs(border.Width - 100) < 0.5 && Math.Abs(border.Height - 82) < 0.5);
    }

    [AvaloniaFact]
    public void ImageListEmptyStateUsesVectorFolderIcon()
    {
        TestResourcePalette.Ensure();
        TestResourcePalette.EnsureSemanticPalette();

        var viewModel = new ImgListBoxViewModel(null!);
        var view = new ImgListBoxView { DataContext = viewModel };
        using var host = new ViewHost(view);

        // 空状态保留 ListBox:empty 语义：出现“暂无图片”提示与矢量图标，且不再含 emoji 📂。
        Assert.Contains(
            view.GetVisualDescendants().OfType<TextBlock>(),
            text => text.Text == "暂无图片");

        Assert.Contains(
            view.GetVisualDescendants().OfType<Path>(),
            path => path.Data is not null);

        Assert.DoesNotContain(
            view.GetVisualDescendants().OfType<TextBlock>(),
            text => text.Text is not null && text.Text.Contains("📂"));
    }

    [AvaloniaFact]
    public void SortDirectionButtonMeetsSizeAndHasAccessibleName()
    {
        TestResourcePalette.Ensure();
        TestResourcePalette.EnsureSemanticPalette();

        var view = new ImgListBoxView { DataContext = new ImgListBoxViewModel(null!) };
        using var host = new ViewHost(view);

        Button? sortButton = view.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(button => AutomationProperties.GetName(button) == "切换排序方向");

        Assert.NotNull(sortButton);
        // 排序方向按钮保持 28×28 命中区（spec §5.11.5 / §7.3）。
        VisualTreeTestHelpers.AssertMinimumHitTarget(sortButton!, 28, 28);
    }

    // ───────────────────────── 5.2 水印设计视图 ─────────────────────────

    [AvaloniaFact]
    public void WatermarkDesignCollapseButtonMeetsSizeAndIsNamed()
    {
        TestResourcePalette.Ensure();
        TestResourcePalette.EnsureSemanticPalette();

        WatermarkDesignViewModel design = PreviewTestFactory.CreateDesignViewModel();
        var view = new WatermarkDesignView { DataContext = design };
        using var host = new ViewHost(view, 480, 360);

        Button? collapseButton = view.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(button => AutomationProperties.GetName(button) == "切换设置面板");

        Assert.NotNull(collapseButton);
        VisualTreeTestHelpers.AssertMinimumHitTarget(collapseButton!, 28);

        // 设置面板内边距由离群 Padding=5 迁移为 Space12 栅格（design §2.4.4）。
        Border? settingsPanel = view.GetVisualDescendants().OfType<Border>()
            .FirstOrDefault(border => Math.Abs(border.Width - 380) < 0.5);
        Assert.NotNull(settingsPanel);
        Assert.Equal(12d, settingsPanel!.Padding.Left, 0.5);
        Assert.Equal(12d, settingsPanel.Padding.Top, 0.5);

        design.Dispose();
    }

    // ───────────────────────── 5.3 水印设置面板 ─────────────────────────

    [AvaloniaFact]
    public void WatermarkSettingsHasNoSubTenFontAndTextButtonsMeetSize()
    {
        TestResourcePalette.Ensure();
        TestResourcePalette.EnsureSemanticPalette();

        var viewModel = new WatermarkSettingsViewModel();
        var view = new WatermarkSettingsView { DataContext = viewModel };
        using var host = new ViewHost(view);

        // 无任何 <10pt 文本（spec §7.2）；使用逻辑树避免把控件模板内部文本计入。
        TextBlock[] tooSmall = view.GetLogicalDescendants().OfType<TextBlock>()
            .Where(text => text.FontSize < 10 - 0.01)
            .ToArray();
        Assert.Empty(tooSmall);

        // 「保存水印设置」改为 secondary 次要样式。
        Button? saveButton = view.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(button => Equals(button.Content, "保存水印设置"));
        Assert.NotNull(saveButton);
        Assert.Contains("secondary", saveButton!.Classes);

        // 切到「水印文本」页以实化文字次按钮，验证命中区 ≥28（spec §5.6.3 / §7.3）。
        TabControl? tabControl = view.GetLogicalDescendants().OfType<TabControl>().FirstOrDefault();
        Assert.NotNull(tabControl);
        tabControl!.SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();

        Button? addButton = view.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(button => button.Content is string content && content.Contains("添加"));
        Assert.NotNull(addButton);
        Assert.Contains("secondary", addButton!.Classes);
        VisualTreeTestHelpers.AssertMinimumHitTarget(addButton, 28, 28);

        viewModel.Dispose();
    }

    // ───────────────────────── 5.4 直方图 ─────────────────────────

    [AvaloniaFact]
    public void HistogramLoadingUsesStandardIndicatorAndLegendIsAtLeastTenPt()
    {
        TestResourcePalette.Ensure();
        TestResourcePalette.EnsureSemanticPalette();

        var viewModel = new HistogramViewModel { IsLoading = true };
        // 注入有效路径数据：空字符串路径在 Stretch=Fill 下测量可能返回无效尺寸（非本任务引入的基线行为）。
        viewModel.HistogramData = new HistogramData
        {
            RPath = "M0,10 L10,10 L10,0 Z",
            GPath = "M0,10 L10,10 L10,2 Z",
            BPath = "M0,10 L10,10 L10,4 Z"
        };
        var view = new HistogramView { DataContext = viewModel };
        // 按产品实际用法（水印设计视图中的 200×140 固定浮层）用固定尺寸 Border 包裹，
        // 避免直方图 Stretch=Fill 路径在无约束测量下产生无效尺寸。
        var container = new Border { Width = 200, Height = 140, Child = view };
        using var host = new ViewHost(container);

        // 加载态以矢量图标 + 标准 loading-state 文案呈现（替代原白色旋转菱形）。
        TextBlock? loadingText = view.GetVisualDescendants().OfType<TextBlock>()
            .FirstOrDefault(text => text.Text == "加载中...");
        Assert.NotNull(loadingText);

        Border? loadingBorder = loadingText!.GetVisualAncestors().OfType<Border>().FirstOrDefault();
        Assert.NotNull(loadingBorder);
        Assert.Contains(
            loadingBorder!.GetVisualDescendants().OfType<Path>(),
            path => path.Data is not null);
        // 原“白色旋转菱形”已移除：加载子树内不应再出现 RotateTransform。
        Assert.DoesNotContain(
            loadingBorder.GetVisualDescendants().OfType<Visual>(),
            visual => visual.RenderTransform is RotateTransform);

        // 图例 R/G/B 字号归入 Caption（10pt，≥10 下限）。
        TextBlock[] legend = view.GetVisualDescendants().OfType<TextBlock>()
            .Where(text => text.Text is "R" or "G" or "B")
            .ToArray();
        Assert.NotEmpty(legend);
        Assert.All(legend, text => Assert.True(text.FontSize >= 10 - 0.01, $"图例字号 {text.FontSize} <10。"));
    }

    // ───────────────────────── 5.5 图片信息 ─────────────────────────

    [AvaloniaFact]
    public void ImageInfoUsesVectorIconsAndContainsNoEmoji()
    {
        TestResourcePalette.Ensure();
        TestResourcePalette.EnsureSemanticPalette();

        var view = new ImgFileDescView { DataContext = new ImgFileDescViewModel() };
        using var host = new ViewHost(view);

        // 5 个语义图标（目录/尺寸/大小/创建/修改）均以矢量 Path 呈现。
        Path[] icons = view.GetVisualDescendants().OfType<Path>().Where(path => path.Data is not null).ToArray();
        Assert.True(icons.Length >= 5, $"矢量图标数量应为 5，实际 {icons.Length}。");

        // 原 emoji 已移除。
        string[] emojis = ["📁", "🖼", "📦", "📅", "🕐"];
        foreach (TextBlock text in view.GetVisualDescendants().OfType<TextBlock>())
        {
            if (text.Text is null)
                continue;
            Assert.DoesNotContain(emojis, emoji => text.Text.Contains(emoji));
        }
    }

    // ───────────────────────── 5.6 Gallery ─────────────────────────

    [AvaloniaFact]
    public void GalleryUsesLargeTitleAndDropsEmoji()
    {
        TestResourcePalette.Ensure();
        TestResourcePalette.EnsureSemanticPalette();

        var view = new GalleryView { DataContext = new GalleryViewModel() };
        using var host = new ViewHost(view);

        TextBlock? title = view.GetVisualDescendants().OfType<TextBlock>()
            .FirstOrDefault(text => text.Text == "图片浏览");
        Assert.NotNull(title);
        // 标题 28pt → LargeTitle（26）（design §2.4.7）。
        Assert.Equal(26d, title!.FontSize, 0.5);

        Assert.DoesNotContain(
            view.GetVisualDescendants().OfType<TextBlock>(),
            text => text.Text is not null && text.Text.Contains("👈"));
    }

    // ───────────────────────── 5.7 Debug ─────────────────────────

    [AvaloniaFact]
    public void DebugLinkUsesSharedStyleAndTokenColors()
    {
        TestResourcePalette.Ensure();
        TestResourcePalette.EnsureSemanticPalette();

        var view = new DebugView { DataContext = new DebugViewModel() };
        using var host = new ViewHost(view);

        // link 按钮复用 B1 统一 Button.link 样式类（不再局部重定义）。
        Button? link = view.GetVisualDescendants().OfType<Button>()
            .FirstOrDefault(button => button.Classes.Contains("link"));
        Assert.NotNull(link);

        // link 前景色来自 AccentBrush 语义令牌（浅色 #4F6BED），颜色随令牌而非裸值。
        var accent = LoadColorToken("AccentBrush", ThemeVariant.Light);
        var linkBrush = Assert.IsAssignableFrom<ISolidColorBrush>(link!.Foreground);
        Assert.Equal(accent, linkBrush.Color);
    }

    // ───────────────────────── 辅助 ─────────────────────────

    private static Color LoadColorToken(string key, ThemeVariant variant)
    {
        var dictionary = Assert.IsType<ResourceDictionary>(
            AvaloniaXamlLoader.Load(new Uri(UiAssetRoot + "Themes/ColorTokens.axaml")));
        Assert.True(dictionary.TryGetResource(key, variant, out object? value), $"缺少颜色令牌 {key}。");
        return Assert.IsAssignableFrom<ISolidColorBrush>(value).Color;
    }

    private static Styles LoadStyles(string relativePath)
        => Assert.IsType<Styles>(AvaloniaXamlLoader.Load(new Uri(UiAssetRoot + relativePath)));

    /// <summary>
    /// 私有测试宿主窗口：注入真实主题令牌字典 + Typography/Controls/Focus 样式，
    /// 固定浅色外观保证颜色/字号断言确定；FluentTheme 仅在共享 Application 安装一次以提供控件模板。
    /// </summary>
    private sealed class ViewHost : IDisposable
    {
        private static readonly object ThemeSync = new();
        private readonly Window _window;

        public ViewHost(Control content, double width = 900, double height = 700)
        {
            EnsureFluentTheme();

            _window = new Window
            {
                Width = width,
                Height = height,
                Content = content,
                RequestedThemeVariant = ThemeVariant.Light
            };

            foreach (string dictionary in new[]
                     {
                         "Themes/ColorTokens.axaml", "Themes/Metrics.axaml",
                         "Themes/Icons.axaml", "Themes/LegacyAliases.axaml"
                     })
            {
                var uri = new Uri(UiAssetRoot + dictionary);
                _window.Resources.MergedDictionaries.Add(new ResourceInclude(uri) { Source = uri });
            }

            _window.Styles.Add(LoadStyles("Themes/Typography.axaml"));
            _window.Styles.Add(LoadStyles("Styles/Controls.axaml"));
            _window.Styles.Add(LoadStyles("Styles/Focus.axaml"));

            _window.Show();
            Dispatcher.UIThread.RunJobs();
        }

        private static void EnsureFluentTheme()
        {
            if (Application.Current is not { } application)
                return;

            lock (ThemeSync)
            {
                if (application.Styles.OfType<FluentTheme>().Any())
                    return;
                application.Styles.Add(new FluentTheme());
            }
        }

        public void Dispose() => _window.Close();
    }
}
