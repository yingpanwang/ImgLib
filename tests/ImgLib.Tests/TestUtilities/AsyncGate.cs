namespace ImgLib.Tests.TestUtilities;

/// <summary>
/// 可精确控制完成时机的异步门闩；等待方始终有超时边界，避免缺陷导致测试永久挂起。
/// </summary>
public sealed class AsyncGate
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);
    private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Completion => _completion.Task;

    public bool IsCompleted => _completion.Task.IsCompleted;

    public bool Release() => _completion.TrySetResult();

    public bool Fail(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return _completion.TrySetException(exception);
    }

    public bool Cancel(CancellationToken cancellationToken = default)
    {
        return _completion.TrySetCanceled(cancellationToken);
    }

    public Task WaitAsync(TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        return _completion.Task.WaitAsync(timeout ?? DefaultTimeout, cancellationToken);
    }
}
