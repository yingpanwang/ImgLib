using Avalonia;
using Avalonia.Controls.PanAndZoom;
using Avalonia.Xaml.Interactivity;

namespace ImgLib.UI.Behaviors;

internal class ResetOnSourceChangedBehavior : Behavior<ZoomBorder>
{
    public static readonly StyledProperty<object?> SourceProperty =
                    AvaloniaProperty.Register<ResetOnSourceChangedBehavior, object?>(nameof(Source));

    /// <summary>
    /// 当前源属性订阅句柄。必须保存下来，OnDetaching 时释放，避免 Behavior 被移除后仍接收回调。
    /// </summary>
    private IDisposable? _sourceSubscription;

    /// <summary>
    /// Gets or sets the IsCapable property. This StyledProperty
    /// indicates ....
    /// </summary>
    public object? Source
    {
        get => this.GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>测试可见：当前是否持有有效订阅，用于验证 attach/detach 成对释放。</summary>
    internal bool HasActiveSubscription => _sourceSubscription is not null;

    /// <summary>测试可见：源变化回调累计次数，用于验证同一事件只触发当前有效订阅一次。</summary>
    internal int CallbackCount { get; private set; }

    protected override void OnAttached()
    {
        base.OnAttached();

        // 重新 attach 前先释放旧句柄，防止重复订阅导致同一源事件触发多次。
        _sourceSubscription?.Dispose();
        _sourceSubscription = this.GetObservable(SourceProperty)
            .Subscribe(_ =>
            {
                CallbackCount++;
                if (AssociatedObject != null)
                {
                    AssociatedObject.ResetMatrix();
                }
            });
    }

    protected override void OnDetaching()
    {
        // 与 OnAttached 成对释放订阅并置空，保证 detach 后不再收到任何回调。
        _sourceSubscription?.Dispose();
        _sourceSubscription = null;
        base.OnDetaching();
    }
}
