namespace ImgLib.UI.Services.Export;

/// <summary>
/// 统一负责路径预规划、有界调度、逐项互斥终态与计数守恒；服务实例不保存任何跨批结果。
/// </summary>
internal sealed class ImageExportService : IImageExportService
{
    private readonly IExportImageProcessor _processor;
    private readonly Func<ExportBatchRequest, IReadOnlyList<ExportItemRequest>> _plan;

    // DI 仅枚举公共构造；类型本身仍为 internal，不增加程序集公共 API。
    public ImageExportService(IExportImageProcessor processor)
        : this(processor, null)
    {
    }

    internal ImageExportService(
        IExportImageProcessor processor,
        Func<ExportBatchRequest, IReadOnlyList<ExportItemRequest>>? planner)
    {
        _processor = processor ?? throw new ArgumentNullException(nameof(processor));
        _plan = planner ?? (request => new OutputPathPlanner().Plan(request));
    }

    public async Task<ExportItemResult> ExportOneAsync(
        ExportItemRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (cancellationToken.IsCancellationRequested)
            return ExportItemResult.Cancel(request);

        try
        {
            ExportItemResult result = await _processor
                .ProcessAsync(request, cancellationToken)
                .ConfigureAwait(false);
            return NormalizeResult(request, result, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return ExportItemResult.Cancel(request);
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[Export] 单张处理器异常：{ex}");
            return ExportItemResult.Failure(request, ex.Message);
        }
    }

    public async Task<ExportBatchSummary> ExportBatchAsync(
        ExportBatchRequest request,
        IProgress<ExportProgressSnapshot>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (cancellationToken.IsCancellationRequested)
        {
            var cancelledSummary = new ExportBatchSummary(request.Sources.Select(
                source => ExportItemResult.Cancel(source.SourcePath)));
            Report(progress, cancelledSummary.ToProgress());
            return cancelledSummary;
        }

        IReadOnlyList<ExportItemRequest> planned;
        try
        {
            // 每批使用独立规划器；任何 worker 启动前必须完成全批次唯一命名。
            planned = _plan(request);
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[Export] 输出路径规划失败：{ex}");
            var failedSummary = new ExportBatchSummary(request.Sources.Select(source =>
                ExportItemResult.Failure(source.SourcePath, null, $"输出路径规划失败：{ex.Message}")));
            Report(progress, failedSummary.ToProgress());
            return failedSummary;
        }

        var results = new ExportItemResult?[planned.Count];
        var terminalFlags = new int[planned.Count];
        int succeeded = 0;
        int failed = 0;
        int cancelled = 0;
        int active = 0;

        void ReportCurrent()
        {
            Report(progress, new ExportProgressSnapshot(
                planned.Count,
                Volatile.Read(ref succeeded),
                Volatile.Read(ref failed),
                Volatile.Read(ref cancelled),
                Volatile.Read(ref active)));
        }

        void Commit(int index, ExportItemResult result)
        {
            // 即使处理器错误或重复回调，也只有一个调用方能提交该项终态。
            if (Interlocked.CompareExchange(ref terminalFlags[index], 1, 0) != 0)
                return;

            ExportItemResult normalized = NormalizeResult(planned[index], result, cancellationToken);
            results[index] = normalized;
            switch (normalized.Status)
            {
                case ExportItemStatus.Succeeded:
                    Interlocked.Increment(ref succeeded);
                    break;
                case ExportItemStatus.Failed:
                    Interlocked.Increment(ref failed);
                    break;
                case ExportItemStatus.Cancelled:
                    Interlocked.Increment(ref cancelled);
                    break;
            }
        }

        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = ExportDefaults.MaxDegreeOfParallelism,
            CancellationToken = cancellationToken,
        };

        ReportCurrent();
        try
        {
            await Parallel.ForEachAsync(
                Enumerable.Range(0, planned.Count),
                parallelOptions,
                async (index, token) =>
                {
                    // 已取消时不得把排队项标记为活动，也不得进入处理器。
                    token.ThrowIfCancellationRequested();
                    Interlocked.Increment(ref active);
                    ReportCurrent();

                    try
                    {
                        token.ThrowIfCancellationRequested();
                        ExportItemResult result = await _processor
                            .ProcessAsync(planned[index], token)
                            .ConfigureAwait(false);
                        Commit(index, result);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        Commit(index, ExportItemResult.Cancel(planned[index]));
                    }
                    catch (Exception ex)
                    {
                        Trace.WriteLine($"[Export] 批量处理器异常：{planned[index].SourcePath}，{ex}");
                        Commit(index, ExportItemResult.Failure(planned[index], ex.Message));
                    }
                    finally
                    {
                        Interlocked.Decrement(ref active);
                        ReportCurrent();
                    }
                }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // ForEachAsync 在抛出前会等待已开始的 worker 退出；随后统一结算未启动项。
        }
        catch (Exception ex)
        {
            // 调度本身的普通异常不能消失，也不能被改记为用户取消。
            Trace.WriteLine($"[Export] 批量调度失败：{ex}");
        }

        for (int index = 0; index < planned.Count; index++)
        {
            if (results[index] is not null)
                continue;

            Commit(index, cancellationToken.IsCancellationRequested
                ? ExportItemResult.Cancel(planned[index])
                : ExportItemResult.Failure(planned[index], "处理器未提交终态。"));
        }

        // 到这里所有已开始项均已退出；终态进度必须显式显示活动数为零。
        Volatile.Write(ref active, 0);
        var summary = new ExportBatchSummary(results.Select(result => result!));
        Report(progress, summary.ToProgress());
        return summary;
    }

    private static ExportItemResult NormalizeResult(
        ExportItemRequest request,
        ExportItemResult result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(result);

        // 不信任替身或未来处理器返回的可变/错配路径，来源和目标始终以冻结请求为准。
        return result.Status switch
        {
            ExportItemStatus.Succeeded => ExportItemResult.Success(request),
            ExportItemStatus.Cancelled when cancellationToken.IsCancellationRequested
                => ExportItemResult.Cancel(request),
            ExportItemStatus.Cancelled => ExportItemResult.Failure(
                request,
                "处理器在批次令牌未取消时返回了取消状态。"),
            _ => ExportItemResult.Failure(request, result.Error ?? "导出处理失败。"),
        };
    }

    private static void Report(
        IProgress<ExportProgressSnapshot>? progress,
        ExportProgressSnapshot snapshot)
    {
        try
        {
            progress?.Report(snapshot);
        }
        catch (Exception ex)
        {
            // 进度观察者故障不得改变文件导出终态；诊断仍被观察并保留。
            Trace.WriteLine($"[Export] 进度通知失败：{ex.Message}");
        }
    }
}
