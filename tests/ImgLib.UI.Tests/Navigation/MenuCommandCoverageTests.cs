using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using ImgLib.UI.Tests.TestUtilities;

namespace ImgLib.UI.Tests.Navigation;

/// <summary>
/// 菜单/工具栏/导航命令覆盖比对框架（tasks.md 1.6；spec §5.9.2 / §7.5；design §2.4.1 / §2.7.1）。
/// <para>
/// 现状：真实菜单仍是旧结构（菜单/导入/导出），尚未包含 View/Window 菜单与工具栏。
/// 因此本文件先提供完整探测/比对框架，并以“合成标准菜单”验证 <see cref="MenuProbe.AssertStandardMenuStructure"/>
/// 的逻辑（Window 含最小化/缩放、View 含侧边栏显隐）；任务 4.1 落地后，把同一断言指向真实
/// <c>MainWindow</c> 菜单即可“转真”，无需改框架。另验证真实主窗口菜单可被安全探测。
/// </para>
/// </summary>
public sealed class MenuCommandCoverageTests
{
    [AvaloniaFact]
    public void FrameworkDetectsStandardMenuStructureIncludingWindowAndView()
    {
        var openCommand = new StubCommand();
        var sidebarCommand = new StubCommand();

        var windowMenu = new MenuItem { Header = "Window" };
        windowMenu.Items.Add(new MenuItem { Header = "最小化" });
        windowMenu.Items.Add(new MenuItem { Header = "缩放" });

        var viewMenu = new MenuItem { Header = "View" };
        viewMenu.Items.Add(new MenuItem { Header = "显示/隐藏侧边栏", Command = sidebarCommand });

        var fileMenu = new MenuItem { Header = "File" };
        fileMenu.Items.Add(new MenuItem { Header = "打开目录", Command = openCommand });

        var menu = new Menu();
        foreach (MenuItem topLevel in new[]
                 {
                     new MenuItem { Header = "App" }, fileMenu, new MenuItem { Header = "Edit" },
                     viewMenu, windowMenu, new MenuItem { Header = "Help" }
                 })
        {
            menu.Items.Add(topLevel);
        }

        // 验证任务 4 将复用的结构断言：顶层顺序齐全、Window 含最小化/缩放、View 含侧边栏显隐。
        MenuProbe.AssertStandardMenuStructure(menu);
    }

    [AvaloniaFact]
    public void CommandCoverageComparisonDetectsMissingSurfaceCommands()
    {
        var shared = new StubCommand();
        var onlyToolbar = new StubCommand();

        var menu = new Menu();
        var fileMenu = new MenuItem { Header = "File" };
        fileMenu.Items.Add(new MenuItem { Header = "打开目录", Command = shared });
        menu.Items.Add(fileMenu);

        // 工具栏含 shared（菜单有对应项）与 onlyToolbar（菜单缺失项）。
        ICommand[] toolbarCommands = [shared, onlyToolbar];
        ICommand?[] menuCommands = MenuProbe.CollectCommands(menu)
            .Select(entry => entry.Command)
            .ToArray();

        IReadOnlyList<ICommand> missing = CommandCoverage.ComputeMissing(toolbarCommands, menuCommands);

        // 比对框架应精确识别 onlyToolbar 为“菜单未覆盖”，shared 视为已覆盖。
        Assert.Single(missing);
        Assert.Same(onlyToolbar, missing[0]);
    }

    [AvaloniaFact]
    public void RealMainWindowMenuProbeReadsTopLevelStructure()
    {
        TestResourcePalette.Ensure();

        // MainWindow 构造即由 InitializeComponent 建立菜单逻辑子树，无需注入 ViewModel。
        var window = new MainWindow();
        try
        {
            Menu? menu = MenuProbe.FindMenu(window);
            Assert.NotNull(menu);

            IReadOnlyList<MenuItem> topLevel = MenuProbe.GetTopLevelItems(menu!);
            Assert.NotEmpty(topLevel);

            // 探测框架应能读出每个顶层菜单标题，标题非空且无重复。
            List<string> headers = topLevel.Select(MenuProbe.GetHeader).ToList();
            Assert.All(headers, header => Assert.False(string.IsNullOrWhiteSpace(header)));
            Assert.Equal(headers.Count, headers.Distinct().Count());

            // 命令绑定在无 DataContext 时可能为空，但探测必须安全返回，为任务 4 的命令比对提供输入。
            IReadOnlyList<(string Header, ICommand? Command)> commands = MenuProbe.CollectCommands(menu!);
            Assert.All(commands, entry => Assert.False(string.IsNullOrWhiteSpace(entry.Header)));
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// 任务 4.1 转真：真实主窗口菜单须符合桌面惯例顺序（App/File/Edit/View/[应用特定]/Window/Help），
    /// 且 Window 含最小化/缩放、View 含侧边栏与工具栏显隐项。
    /// </summary>
    [AvaloniaFact]
    public void RealMainWindowMenuFollowsConventionalOrderAndExposesWindowViewMenus()
    {
        TestResourcePalette.Ensure();

        var window = new MainWindow();
        try
        {
            Menu menu = MenuProbe.FindMenu(window) ?? throw new Xunit.Sdk.XunitException("未找到菜单。");
            List<string> headers = MenuProbe.GetTopLevelItems(menu).Select(MenuProbe.GetHeader).ToList();

            // 顶层顺序：应用菜单在最前，其余惯例菜单按序出现。
            Assert.True(headers.Count >= 6, "顶层菜单数量不足。");
            Assert.True(
                headers[0] is "App" or "ImgLib",
                $"首个菜单应为应用菜单，实际为「{headers[0]}」。");

            int indexFile = headers.IndexOf("File");
            int indexEdit = headers.IndexOf("Edit");
            int indexView = headers.IndexOf("View");
            int indexWindow = headers.IndexOf("Window");
            int indexHelp = headers.IndexOf("Help");
            Assert.True(indexFile >= 0 && indexEdit >= 0 && indexView >= 0 && indexWindow >= 0 && indexHelp >= 0,
                "缺少 File/Edit/View/Window/Help 之一。");
            Assert.True(indexFile < indexEdit && indexEdit < indexView && indexView < indexWindow && indexWindow < indexHelp,
                "菜单顺序不符合 App/File/Edit/View/…/Window/Help 惯例。");

            // Window 菜单：最小化 / 缩放。
            MenuItem windowMenu = MenuProbe.GetTopLevelItems(menu).First(item => MenuProbe.GetHeader(item) == "Window");
            List<string> windowChildren = MenuProbe.EnumerateItems(windowMenu).Select(MenuProbe.GetHeader).ToList();
            Assert.Contains("最小化", windowChildren);
            Assert.Contains("缩放", windowChildren);

            // View 菜单：侧边栏 + 工具栏显隐。
            MenuItem viewMenu = MenuProbe.GetTopLevelItems(menu).First(item => MenuProbe.GetHeader(item) == "View");
            List<string> viewChildren = MenuProbe.EnumerateItems(viewMenu).Select(MenuProbe.GetHeader).ToList();
            Assert.Contains(viewChildren, h => h.Contains("侧边栏", StringComparison.Ordinal));
            Assert.Contains(viewChildren, h => h.Contains("工具栏", StringComparison.Ordinal));
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// 任务 4.3/4.5/1.6 转真：工具栏每个命令都必须能在菜单栏找到对应项（一一覆盖，无孤立命令）。
    /// </summary>
    [AvaloniaFact]
    public void RealMainWindowToolbarCommandsAreAllCoveredByMenu()
    {
        TestResourcePalette.Ensure();

        var viewModel = MainWindowTestFactory.CreateViewModel();
        viewModel.InitializeNavigation();

        var window = new MainWindow { DataContext = viewModel, Width = 900, Height = 700 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.Measure(new Avalonia.Size(900, 700));
            window.Arrange(new Avalonia.Rect(0, 0, 900, 700));
            Dispatcher.UIThread.RunJobs();

            Menu menu = MenuProbe.FindMenu(window) ?? throw new Xunit.Sdk.XunitException("未找到菜单。");
            ICommand?[] menuCommands = MenuProbe.CollectCommands(menu)
                .Select(entry => entry.Command)
                .ToArray();

            var toolbar = window.FindControl<Border>("MainToolbar")
                ?? throw new Xunit.Sdk.XunitException("未找到工具栏。");
            ICommand[] toolbarCommands = toolbar.GetLogicalDescendants()
                .OfType<Button>()
                .Select(button => button.Command)
                .Where(command => command is not null)
                .Cast<ICommand>()
                .ToArray();

            Assert.NotEmpty(toolbarCommands);
            IReadOnlyList<ICommand> missing = CommandCoverage.ComputeMissing(toolbarCommands, menuCommands);
            Assert.True(
                missing.Count == 0,
                $"工具栏存在菜单未覆盖的命令：{string.Join(", ", missing.Select(c => c.GetType().Name))}");
        }
        finally
        {
            window.Close();
        }
    }
}

/// <summary>
/// 菜单探测工具：从菜单/窗口提取顶层菜单、递归枚举条目、收集命令绑定，
/// 并断言标准 macOS 惯例菜单结构（任务 4 落地后对真实 MainWindow 复用）。
/// </summary>
internal static class MenuProbe
{
    /// <summary>在窗口逻辑树中查找第一个 <see cref="Menu"/>。</summary>
    public static Menu? FindMenu(Visual root)
        => root.GetLogicalDescendants().OfType<Menu>().FirstOrDefault();

    /// <summary>取菜单顶层项（自动过滤 <see cref="Separator"/> 等非 MenuItem 元素）。</summary>
    public static IReadOnlyList<MenuItem> GetTopLevelItems(Menu menu)
        => menu.Items.OfType<MenuItem>().ToList();

    /// <summary>读取菜单项显示标题的字符串形式。</summary>
    public static string GetHeader(MenuItem item) => item.Header?.ToString() ?? string.Empty;

    /// <summary>递归枚举某菜单项下的全部子菜单项（深度优先）。</summary>
    public static IEnumerable<MenuItem> EnumerateItems(MenuItem parent)
    {
        foreach (object? child in parent.Items)
        {
            if (child is not MenuItem item)
                continue;

            yield return item;
            foreach (MenuItem descendant in EnumerateItems(item))
                yield return descendant;
        }
    }

    /// <summary>收集全部叶子菜单项（无子菜单的条目）及其命令绑定。</summary>
    public static IReadOnlyList<(string Header, ICommand? Command)> CollectCommands(Menu menu)
    {
        var entries = new List<(string Header, ICommand? Command)>();
        foreach (MenuItem topLevel in GetTopLevelItems(menu))
        {
            IEnumerable<MenuItem> leaves = EnumerateItems(topLevel).DefaultIfEmpty(topLevel)
                .Where(item => !item.Items.OfType<MenuItem>().Any());

            foreach (MenuItem leaf in leaves)
                entries.Add((GetHeader(leaf), leaf.Command));
        }

        return entries;
    }

    /// <summary>
    /// 断言标准菜单结构：顶层含 App/File/Edit/View/Window/Help；
    /// Window 菜单含“最小化”“缩放”；View 菜单含“侧边栏”显隐项。
    /// </summary>
    public static void AssertStandardMenuStructure(Menu menu)
    {
        string[] requiredTopLevel = ["App", "File", "Edit", "View", "Window", "Help"];
        List<string> headers = GetTopLevelItems(menu).Select(GetHeader).ToList();

        foreach (string required in requiredTopLevel)
            Assert.Contains(required, headers);

        MenuItem windowMenu = GetTopLevelItems(menu).First(item => GetHeader(item) == "Window");
        List<string> windowChildren = EnumerateItems(windowMenu).Select(GetHeader).ToList();
        Assert.Contains("最小化", windowChildren);
        Assert.Contains("缩放", windowChildren);

        MenuItem viewMenu = GetTopLevelItems(menu).First(item => GetHeader(item) == "View");
        List<string> viewChildren = EnumerateItems(viewMenu).Select(GetHeader).ToList();
        Assert.Contains(viewChildren, header => header.Contains("侧边栏", StringComparison.Ordinal));
    }
}

/// <summary>命令覆盖比对：计算“界面命令集合”中未被“菜单命令集合”覆盖的部分。</summary>
internal static class CommandCoverage
{
    /// <summary>
    /// 返回 surfaceCommands 中未出现在 menuCommands 里的命令（按引用相等判定，
    /// 因为同一 ViewModel 命令在各处绑定得到的是同一实例）。null 命令忽略。
    /// </summary>
    public static IReadOnlyList<ICommand> ComputeMissing(
        IEnumerable<ICommand?> surfaceCommands,
        IEnumerable<ICommand?> menuCommands)
    {
        var menuSet = new HashSet<ICommand>();
        foreach (ICommand? command in menuCommands)
        {
            if (command is not null)
                menuSet.Add(command);
        }

        var missing = new List<ICommand>();
        foreach (ICommand? command in surfaceCommands)
        {
            if (command is not null && !menuSet.Contains(command))
                missing.Add(command);
        }

        return missing;
    }
}

/// <summary>测试用命令替身，仅用于比对引用相等性。</summary>
internal sealed class StubCommand : ICommand
{
    public event EventHandler? CanExecuteChanged
    {
        add { }
        remove { }
    }

    public bool CanExecute(object? parameter) => true;

    public void Execute(object? parameter)
    {
    }
}
