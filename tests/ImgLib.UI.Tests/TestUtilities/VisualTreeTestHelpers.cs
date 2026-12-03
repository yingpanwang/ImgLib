using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace ImgLib.UI.Tests.TestUtilities;

/// <summary>
/// 可视树遍历与控件尺寸/可访问名称断言工具。
/// <para>
/// 用途：
/// 1) 枚举可视树中的交互控件；
/// 2) 读取 <see cref="AutomationProperties.NameProperty"/> 可访问名称；
/// 3) 以 <c>Measure(∞,∞)</c> 触发布局并断言命中区尺寸（≥20×20，默认期望 28×28）。
/// </para>
/// <para>
/// 说明：Headless 平台可执行真实布局测量（既有 <c>HeadlessDiscoveryTests</c> 已验证），
/// 但无法替代真机可访问性检查——本工具保证“尺寸/命名结构”层面的自动门禁。
/// </para>
/// </summary>
public static class VisualTreeTestHelpers
{
    /// <summary>常规控件默认命中区尺寸（spec §6.5 / §7.3）。</summary>
    public const double DefaultControlSize = 28;

    /// <summary>交互控件最小命中区尺寸（spec §6.5 / §7.3）。</summary>
    public const double MinimumControlSize = 20;

    /// <summary>枚举可视树中的全部控件。</summary>
    public static IReadOnlyList<Control> GetVisualControls(Visual root)
        => root.GetVisualDescendants().OfType<Control>().ToList();

    /// <summary>枚举可视树中的交互控件（按钮/输入/选择类），包含 root 自身（若其本身可交互）。</summary>
    public static IReadOnlyList<Control> GetInteractiveControls(Visual root)
    {
        var controls = new List<Control>();

        // 合成控件（如直接 new Button）常作为遍历起点传入，需纳入 root 自身。
        if (root is Control { } rootControl && IsInteractive(rootControl))
            controls.Add(rootControl);

        controls.AddRange(GetVisualControls(root).Where(IsInteractive));
        return controls;
    }

    /// <summary>判断控件是否为交互控件。</summary>
    public static bool IsInteractive(Control control)
        => control is Button or TextBox or ComboBox or ComboBoxItem or CheckBox or RadioButton
            or ToggleSwitch or ListBoxItem or Slider or MenuItem;

    /// <summary>
    /// 以无限尺寸测量并立即按期望尺寸排布，使 <see cref="Control.Bounds"/> 反映真实测量结果。
    /// 对未挂载到窗口的 UserControl/控件可用；对 Window 请改用 <see cref="EnsureWindowLaidOut"/>。
    /// </summary>
    public static void MeasureInfinite(Control control)
    {
        control.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        control.Arrange(new Rect(control.DesiredSize));
    }

    /// <summary>若为窗口则显示并跑一次布局队列，使模板与可视子树就绪；供窗口级视图测量使用。</summary>
    public static void EnsureWindowLaidOut(Window window)
    {
        if (!window.IsVisible)
            window.Show();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>读取控件的可访问名称（AutomationProperties.Name）。</summary>
    public static string? GetAccessibleName(Control control)
        => AutomationProperties.GetName(control);

    /// <summary>
    /// 判断控件是否为“仅图标”交互控件：不含任何可读文字（字母/数字），
    /// 例如只有 Path 几何图标或只有 emoji 的按钮。
    /// </summary>
    public static bool IsIconOnly(Control control)
    {
        if (control is ContentControl { Content: string content } && HasReadableText(content))
            return false;

        foreach (TextBlock textBlock in control.GetVisualDescendants().OfType<TextBlock>())
        {
            if (HasReadableText(textBlock.Text))
                return false;
        }

        return true;
    }

    /// <summary>
    /// 断言交互控件命中区不小于最小尺寸；可选地校验默认期望尺寸。
    /// 会先执行 <see cref="MeasureInfinite"/>，因此可直接对已实例化的视图控件调用。
    /// </summary>
    public static void AssertMinimumHitTarget(
        Control control,
        double minimum = MinimumControlSize,
        double? expected = null)
    {
        MeasureInfinite(control);

        double width = control.Bounds.Width;
        double height = control.Bounds.Height;

        Assert.True(
            width >= minimum - 0.5 && height >= minimum - 0.5,
            $"{control.GetType().Name} 命中区 {width:0.#}×{height:0.#} 小于最小要求 {minimum:0.#}×{minimum:0.#}。");

        if (expected is { } expectedSize)
        {
            Assert.True(
                width >= expectedSize - 0.5 && height >= expectedSize - 0.5,
                $"{control.GetType().Name} 命中区 {width:0.#}×{height:0.#} 未达到默认期望 {expectedSize:0.#}×{expectedSize:0.#}。");
        }
    }

    /// <summary>断言可视树中所有仅图标交互控件都具备非空可访问名称（spec §5.5.3 / §7.3）。</summary>
    public static void AssertIconOnlyControlsHaveAccessibleName(Visual root)
    {
        var offenders = new List<string>();
        foreach (Control control in GetInteractiveControls(root))
        {
            if (!IsIconOnly(control))
                continue;

            if (string.IsNullOrWhiteSpace(GetAccessibleName(control)))
                offenders.Add(control.GetType().Name);
        }

        Assert.True(
            offenders.Count == 0,
            $"以下仅图标控件缺少 AutomationProperties.Name：{string.Join(", ", offenders)}");
    }

    private static bool HasReadableText(string? value)
        => !string.IsNullOrWhiteSpace(value) && value.Any(char.IsLetterOrDigit);
}
