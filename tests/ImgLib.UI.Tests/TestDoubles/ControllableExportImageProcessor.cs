using ImgLib.UI.Services.Export;

namespace ImgLib.UI.Tests.TestDoubles;

/// <summary>可控处理器替身；活动计数包含测试 handler 的完整异步生命周期。</summary>
internal sealed class ControllableExportImageProcessor : IExportImageProcessor
{
    private readonly Func<ExportItemRequest, CancellationToken, Task<ExportItemResult>> _handler;
    private readonly object _sync = new();
    private int _active;
    private int _maximumActive;
    private int _started;

    internal ControllableExportImageProcessor(
        Func<ExportItemRequest, CancellationToken, Task<ExportItemResult>> handler)
    {
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
    }

    internal int Started => Volatile.Read(ref _started);
    internal int Active => Volatile.Read(ref _active);

    internal int MaximumActive
    {
        get
        {
            lock (_sync)
                return _maximumActive;
        }
    }

    public async Task<ExportItemResult> ProcessAsync(
        ExportItemRequest request,
        CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _started);
        int current = Interlocked.Increment(ref _active);
        lock (_sync)
            _maximumActive = Math.Max(_maximumActive, current);

        try
        {
            return await _handler(request, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Decrement(ref _active);
        }
    }
}

/// <summary>同步记录服务进度，避免 Progress<T> 的线程池发布隐藏最终快照。</summary>
internal sealed class RecordingExportProgress : IProgress<ExportProgressSnapshot>
{
    private readonly List<ExportProgressSnapshot> _snapshots = [];

    internal IReadOnlyList<ExportProgressSnapshot> Snapshots
    {
        get
        {
            lock (_snapshots)
                return _snapshots.ToArray();
        }
    }

    internal ExportProgressSnapshot Last
    {
        get
        {
            lock (_snapshots)
                return _snapshots[^1];
        }
    }

    public void Report(ExportProgressSnapshot value)
    {
        lock (_snapshots)
            _snapshots.Add(value);
    }
}
