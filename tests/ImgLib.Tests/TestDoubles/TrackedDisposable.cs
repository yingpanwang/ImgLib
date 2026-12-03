namespace ImgLib.Tests.TestDoubles;

/// <summary>
/// 记录释放语义而非模拟业务行为；重复释放只计一次，便于断言所有权恰好转移一次。
/// </summary>
public sealed class TrackedDisposable : IDisposable
{
    private int _disposeCount;

    public int DisposeCount => Volatile.Read(ref _disposeCount);

    public bool IsDisposed => DisposeCount != 0;

    public void Dispose()
    {
        Interlocked.CompareExchange(ref _disposeCount, 1, 0);
    }
}
