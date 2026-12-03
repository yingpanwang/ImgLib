using System.Windows.Input;

namespace ImgLib.UI.ViewModels;

public enum ToastType
{
    Info,
    Success,
    Warning,
    Error
}

/// <summary>
/// Toast 集合与生命周期管理。所有对绑定集合和关闭状态的修改都必须发生在 UI 线程；
/// 后台调用只 Post 强类型请求到 UI 线程，避免跨线程集合访问。
/// </summary>
public sealed partial class ToastViewModel : ViewModelBase
{
    /// <summary>关闭动画时长；与视图淡出动画保持一致。</summary>
    internal static readonly TimeSpan CloseAnimationDuration = TimeSpan.FromMilliseconds(300);

    public ObservableCollection<ToastMessage> Messages { get; } = new();

    public ICommand CloseCommand { get; }

    public ToastViewModel()
    {
        CloseCommand = new RelayCommand<ToastMessage>(CloseMessage);
    }

    /// <summary>
    /// 显示一条通知。可在任意线程调用：非 UI 线程只会把强类型请求 Post 到 UI 线程，
    /// 实际的 Messages.Add 永远发生在 UI 上下文。
    /// </summary>
    public void ShowMessage(string message, ToastType type = ToastType.Info, int durationMs = 3000)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            ShowMessageCore(message, type, durationMs);
            return;
        }

        Dispatcher.UIThread.Post(() => ShowMessageCore(message, type, durationMs));
    }

    /// <summary>必须在 UI 线程执行：创建消息、加入集合并按需启动独立的自动关闭计时器。</summary>
    private void ShowMessageCore(string message, ToastType type, int durationMs)
    {
        var toastMessage = new ToastMessage
        {
            Message = message,
            Type = type,
            Id = Guid.NewGuid(),
        };

        Messages.Add(toastMessage);

        if (durationMs > 0)
        {
            var autoCloseCancellation = new CancellationTokenSource();
            toastMessage.AutoCloseCancellation = autoCloseCancellation;
            _ = AutoCloseAsync(toastMessage, durationMs, autoCloseCancellation);
        }
    }

    /// <summary>自动关闭延迟；预期取消被吸收，其他异常只记录诊断。</summary>
    private async Task AutoCloseAsync(
        ToastMessage message,
        int durationMs,
        CancellationTokenSource cancellation)
    {
        try
        {
            await Task.Delay(durationMs, cancellation.Token).ConfigureAwait(false);
            await Dispatcher.UIThread.InvokeAsync(() => RequestClose(message));
        }
        catch (OperationCanceledException)
        {
            // 手动关闭或 ViewModel 释放导致的预期取消。
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[ToastViewModel] 自动关闭失败: {ex.Message}");
        }
    }

    /// <summary>关闭命令入口，可能是非 UI 线程调用。</summary>
    private void CloseMessage(ToastMessage? message)
    {
        if (message == null)
            return;

        if (Dispatcher.UIThread.CheckAccess())
        {
            RequestClose(message);
            return;
        }

        Dispatcher.UIThread.Post(() => RequestClose(message));
    }

    /// <summary>
    /// 必须在 UI 线程执行：按消息 Id 幂等关闭。首次请求标记关闭状态、取消自动计时并启动
    /// 300ms 动画；后续重复请求直接返回，避免重复移除。
    /// </summary>
    internal void RequestClose(ToastMessage message)
    {
        if (message.IsCloseRequested || !Messages.Contains(message))
            return;

        message.IsCloseRequested = true;
        message.AutoCloseCancellation?.Cancel();
        message.IsClosing = true;

        var animationCancellation = new CancellationTokenSource();
        message.CloseAnimationCancellation = animationCancellation;
        _ = RemoveAfterAnimationAsync(message, animationCancellation);
    }

    /// <summary>等待关闭动画后按 Id 移除一次；动画延迟可被 Dispose 取消。</summary>
    private async Task RemoveAfterAnimationAsync(
        ToastMessage message,
        CancellationTokenSource animationCancellation)
    {
        try
        {
            await Task.Delay(CloseAnimationDuration, animationCancellation.Token).ConfigureAwait(false);
            await Dispatcher.UIThread.InvokeAsync(() => RemoveMessage(message));
        }
        catch (OperationCanceledException)
        {
            // ViewModel 释放导致动画中止，无需再移除。
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[ToastViewModel] 移除通知失败: {ex.Message}");
        }
    }

    /// <summary>必须在 UI 线程执行：移除消息并释放其计时器，重复移除是安全的。</summary>
    private void RemoveMessage(ToastMessage message)
    {
        if (!Messages.Remove(message))
            return;

        message.AutoCloseCancellation?.Dispose();
        message.AutoCloseCancellation = null;
        message.CloseAnimationCancellation?.Dispose();
        message.CloseAnimationCancellation = null;
    }

    /// <summary>
    /// 释放全部计时器并在 UI 上下文清空集合。为避免破坏公共 API 基线，此方法保持 internal；
    /// 重复调用安全，释放后不再有回调可修改集合。
    /// </summary>
    internal void Dispose()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(Dispose);
            return;
        }

        foreach (var message in Messages.ToArray())
        {
            message.AutoCloseCancellation?.Cancel();
            message.CloseAnimationCancellation?.Cancel();
            message.AutoCloseCancellation?.Dispose();
            message.AutoCloseCancellation = null;
            message.CloseAnimationCancellation?.Dispose();
            message.CloseAnimationCancellation = null;
        }

        Messages.Clear();
    }
}

public sealed partial class ToastMessage : ObservableObject
{
    public Guid Id { get; init; }

    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    [ObservableProperty]
    public partial ToastType Type { get; set; } = ToastType.Info;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Opacity))]
    public partial bool IsClosing { get; set; }

    public double Opacity => IsClosing ? 0 : 1;

    /// <summary>自动关闭计时器的独立取消源；内部状态不进入公共 API。</summary>
    internal CancellationTokenSource? AutoCloseCancellation { get; set; }

    /// <summary>关闭动画延迟的独立取消源。</summary>
    internal CancellationTokenSource? CloseAnimationCancellation { get; set; }

    /// <summary>是否已请求关闭，用于手动/自动关闭竞争的幂等判定。</summary>
    internal bool IsCloseRequested { get; set; }

    public string Icon => Type switch
    {
        ToastType.Success => "✓",
        ToastType.Warning => "⚠",
        ToastType.Error => "✕",
        _ => "ℹ"
    };

    public string TypeColor => Type switch
    {
        ToastType.Success => "#10B981",
        ToastType.Warning => "#F59E0B",
        ToastType.Error => "#EF4444",
        _ => "#3B82F6"
    };
}
