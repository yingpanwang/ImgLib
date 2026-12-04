using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace ImgLib.UI.Services.Acrylic;

/// <summary>
/// 亚克力表面预算报告：强表面计数、被降级数量、诊断信息。
/// </summary>
internal readonly record struct AcrylicBudgetReport(
    int StrongCount,
    int DowngradedCount,
    IReadOnlyList<string> Diagnostics);

/// <summary>
/// 运行时“强亚克力同屏 ≤3”与“玻璃不叠玻璃”校验器（design §2.4.6；spec §4.1.4 / §5.4.1 / AC8）。
/// <para>
/// 与静态扫描（tests/Scripts/AcrylicSurfaceScan.ps1，B4 引入）形成双保障：
/// · 第 4 个及以后的强表面自动降级为 <c>acrylic-medium</c>，并记录诊断日志（不弹窗、不崩溃）；
/// · 任一挂 <c>acrylic-*</c> 的元素，其可视树后代不得再出现 <c>acrylic-*</c>（嵌套即记录诊断）。
/// </para>
/// 纯可视树遍历，可在 Headless 下确定性地构造与断言。
/// </summary>
internal sealed class AcrylicSurfaceBudget
{
    /// <summary>前缀：所有亚克力样式类均以 acrylic- 开头。</summary>
    private const string AcrylicPrefix = "acrylic-";

    /// <summary>强表面样式类名。</summary>
    private const string StrongClass = "acrylic-strong";

    /// <summary>强表面降级目标样式类名。</summary>
    private const string MediumClass = "acrylic-medium";

    /// <summary>强亚克力同屏上限（默认 3）。</summary>
    public int MaxStrongSurfaces { get; init; } = 3;

    /// <summary>
    /// 扫描并强约束给定可视树根：降级超预算的强表面、记录嵌套违规。
    /// 返回本次扫描的诊断报告（不改变非亚克力元素）。
    /// </summary>
    public AcrylicBudgetReport Enforce(Visual root)
    {
        var diagnostics = new List<string>();
        if (root is null)
        {
            return new AcrylicBudgetReport(0, 0, diagnostics);
        }

        List<Control> controls = EnumerateControls(root).ToList();

        // 1) 嵌套检查：“玻璃不叠玻璃”。
        foreach (Control control in controls)
        {
            if (!IsAcrylic(control))
            {
                continue;
            }

            Visual? parent = control.GetVisualParent();
            while (parent is not null)
            {
                if (parent is Control ancestor && IsAcrylic(ancestor))
                {
                    string message = $"检测到嵌套亚克力：{Describe(control)} 位于 {Describe(ancestor)} 之内（禁止玻璃叠玻璃）。";
                    diagnostics.Add(message);
                    Debug.WriteLine($"[Acrylic] {message}");
                    break;
                }

                parent = parent.GetVisualParent();
            }
        }

        // 2) 强表面预算：保留前 MaxStrongSurfaces 个，其余降级为 medium。
        List<Control> strongSurfaces = controls.Where(IsStrong).ToList();
        int strongCount = strongSurfaces.Count;
        int downgraded = 0;
        for (int i = MaxStrongSurfaces; i < strongSurfaces.Count; i++)
        {
            Control control = strongSurfaces[i];
            control.Classes.Remove(StrongClass);
            if (!control.Classes.Contains(MediumClass))
            {
                control.Classes.Add(MediumClass);
            }

            downgraded++;
            string message = $"强亚克力超预算（>{MaxStrongSurfaces}）：{Describe(control)} 已自动降级为 medium。";
            diagnostics.Add(message);
            Debug.WriteLine($"[Acrylic] {message}");
        }

        return new AcrylicBudgetReport(strongCount, downgraded, diagnostics);
    }

    /// <summary>元素是否挂有任一亚克力样式类。</summary>
    internal static bool IsAcrylic(Control control)
        => control.Classes.Any(c => c.StartsWith(AcrylicPrefix, StringComparison.Ordinal));

    /// <summary>元素是否为强亚克力。</summary>
    internal static bool IsStrong(Control control) => control.Classes.Contains(StrongClass);

    private static IEnumerable<Control> EnumerateControls(Visual root)
    {
        if (root is Control self)
        {
            yield return self;
        }

        foreach (Visual child in root.GetVisualChildren())
        {
            foreach (Control descendant in EnumerateControls(child))
            {
                yield return descendant;
            }
        }
    }

    private static string Describe(Control control)
    {
        string name = control.Name ?? "<unnamed>";
        return $"{control.GetType().Name}({name})";
    }
}
