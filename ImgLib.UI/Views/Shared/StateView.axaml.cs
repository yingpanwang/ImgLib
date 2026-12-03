using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

namespace ImgLib.UI.Views.Shared;

/// <summary>
/// 统一状态视图的三种模式（空 / 加载 / 错误）。
/// </summary>
public enum StateMode
{
    /// <summary>空状态：邀请下一步（如打开目录 / 返回）。</summary>
    Empty,

    /// <summary>加载状态：即时出现、轻量且可退化为静态。</summary>
    Loading,

    /// <summary>错误状态：图标 + 文案 + 重试入口。</summary>
    Error
}

/// <summary>
/// 可复用的空 / 加载 / 错误状态视图。
/// <para>
/// 设计意图（spec §5.15.4 / design §2.3.10）：各列表与内容区引用同一控件，保证空、加载、错误
/// 三态的视觉语言一致；通过 <see cref="Mode"/> 参数切换，文案与引导动作由使用方按需传入。
/// </para>
/// <para>
/// 绑定：内部元素采用 <c>$parent[shared:StateView]</c> 绑定回本控件的 StyledProperty，
/// 故 DataContext 仍可继承外层 ViewModel（如导出对话框 VM），不改变外部数据上下文约定。
/// </para>
/// </summary>
public partial class StateView : UserControl
{
    /// <summary>当前状态模式，默认空状态。</summary>
    public static readonly StyledProperty<StateMode> ModeProperty =
        AvaloniaProperty.Register<StateView, StateMode>(nameof(Mode), StateMode.Empty);

    /// <summary>主文案（三态通用）。</summary>
    public static readonly StyledProperty<string?> PrimaryTextProperty =
        AvaloniaProperty.Register<StateView, string?>(nameof(PrimaryText));

    /// <summary>次文案（空/错误态展示，加载态可省略）。</summary>
    public static readonly StyledProperty<string?> SecondaryTextProperty =
        AvaloniaProperty.Register<StateView, string?>(nameof(SecondaryText));

    /// <summary>引导动作文案；为空时不显示动作按钮。</summary>
    public static readonly StyledProperty<string?> ActionTextProperty =
        AvaloniaProperty.Register<StateView, string?>(nameof(ActionText));

    /// <summary>引导动作命令（如重试 / 打开目录）；由使用方注入，缺失时按钮无行为但结构保留。</summary>
    public static readonly StyledProperty<ICommand?> ActionCommandProperty =
        AvaloniaProperty.Register<StateView, ICommand?>(nameof(ActionCommand));

    public StateMode Mode
    {
        get => GetValue(ModeProperty);
        set => SetValue(ModeProperty, value);
    }

    public string? PrimaryText
    {
        get => GetValue(PrimaryTextProperty);
        set => SetValue(PrimaryTextProperty, value);
    }

    public string? SecondaryText
    {
        get => GetValue(SecondaryTextProperty);
        set => SetValue(SecondaryTextProperty, value);
    }

    public string? ActionText
    {
        get => GetValue(ActionTextProperty);
        set => SetValue(ActionTextProperty, value);
    }

    public ICommand? ActionCommand
    {
        get => GetValue(ActionCommandProperty);
        set => SetValue(ActionCommandProperty, value);
    }

    public StateView()
    {
        InitializeComponent();
    }
}
