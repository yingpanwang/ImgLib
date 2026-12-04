using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless.XUnit;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace ImgLib.UI.Tests.Theme;

/// <summary>
/// B2 任务 3.3 回归：自定义样式依赖的模板部件在 Fluent 12.2 下仍存在。
/// <para>
/// <c>Styles/Controls.axaml</c>、<c>Styles/Focus.axaml</c> 通过 <c>/template/</c> 选择器命名部件
/// （<c>PART_ContentPresenter</c> / <c>PART_BorderElement</c> / <c>PART_HeaderPresenter</c> / <c>PART_SelectedPipe</c>）。
/// 若 Fluent 12.2 重命名模板部件，这些样式会“静默失效”（不报错、不生效）。本测试在真实 FluentTheme 下实例化控件，
/// 断言目标部件真实存在于模板中，从而把该契约固化为可回归的断言。
/// </para>
/// <para>
/// 审计记录：Fluent 的 <see cref="ComboBox"/> 模板实际边框部件为 <c>Border#Background</c>/<c>HighlightBackground</c>，
/// 并不存在 <c>PART_BorderElement</c>（11.3/12.2 均如此），故 Controls.axaml 中 ComboBox 的
/// <c>PART_BorderElement</c> 选择器属于历史遗留空转，并非 12.2 回归；B2 不改动该样式以避免引入升级前不存在的焦点描边，
/// 留待 B4/B5 样式复核统一处理。本测试仅锁定 ComboBox 实际的 <c>Background</c> 边框部件存在。
/// </para>
/// </summary>
public sealed class TemplatePartRegressionTests
{
    [AvaloniaFact]
    public void TemplatePartsReferencedByCustomStylesExist()
    {
        EnsureFluentTheme();

        var button = new Button { Content = "确定" };
        var textBox = new TextBox { Text = "x" };
        var numeric = new NumericUpDown { Value = 1 };
        var listBox = new ListBox { ItemsSource = new[] { "A", "B" } };
        var menuItem = new MenuItem { Header = "菜单" };
        var tabItem = new TabItem { Header = "标签" };
        var menu = new Menu { ItemsSource = new[] { menuItem } };
        var tab = new TabControl { ItemsSource = new[] { tabItem } };

        var panel = new StackPanel();
        panel.Children.Add(button);
        panel.Children.Add(textBox);
        panel.Children.Add(numeric);
        panel.Children.Add(listBox);
        panel.Children.Add(menu);
        panel.Children.Add(tab);

        var window = new Window { Width = 600, Height = 500, Content = panel };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Assert.NotNull(FindNamed<ContentPresenter>(button, "PART_ContentPresenter"));
            Assert.NotNull(FindNamed<Border>(textBox, "PART_BorderElement"));
            Assert.NotNull(FindNamed<Border>(numeric, "PART_BorderElement"));
            Assert.NotNull(FindNamed<ContentPresenter>(menuItem, "PART_HeaderPresenter"));
            Assert.NotNull(FindNamed<Border>(tabItem, "PART_SelectedPipe"));

            ListBoxItem? item = listBox.GetVisualDescendants().OfType<ListBoxItem>().FirstOrDefault();
            Assert.NotNull(item);
            Assert.NotNull(FindNamed<ContentPresenter>(item!, "PART_ContentPresenter"));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void ComboBoxTemplateExposesBackgroundBorderPart()
    {
        EnsureFluentTheme();

        var comboBox = new ComboBox { ItemsSource = new[] { "A", "B" } };
        var window = new Window { Width = 300, Height = 200, Content = comboBox };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            // Fluent ComboBox 的真实边框部件是 Border#Background（见类型审计），而非 PART_BorderElement。
            Assert.NotNull(FindNamed<Border>(comboBox, "Background"));
        }
        finally
        {
            window.Close();
        }
    }

    private static T? FindNamed<T>(Visual root, string name) where T : Control
        => root.GetVisualDescendants().OfType<T>().FirstOrDefault(control => control.Name == name);

    private static void EnsureFluentTheme()
    {
        if (Application.Current is not { } application)
            return;

        if (!application.Styles.OfType<FluentTheme>().Any())
            application.Styles.Add(new FluentTheme());
    }
}
