using System;
using Avalonia.Threading;
using ImgLib.UI.Models;
using ImgLib.UI.ViewModels;

namespace ImgLib.UI.Services;

/// <summary>
/// 系统设置的加载与保存服务，提供 <see cref="Current"/> 单例供 ViewModel 订阅设置变化。
/// 实际持久化委托给内部 <see cref="SystemSettingsStore"/>：新位置优先、旧位置只读迁移、规范化与原子保存。
/// </summary>
/// <remarks>
/// 单例发布采用“单锁内完整发布”语义替代旧的双检锁：首次发布与保存共用同一把锁，
/// 任何并发调用方只会观察到一个完整初始化、且与已持久化状态一致的实例。
/// </remarks>
public static class SystemSettingsService
{
    /// <summary>首次发布与保存共享的同步锁，保证只观察到一个完整实例（REQ-SETTINGS-004）。</summary>
    private static readonly object _gate = new();

    private static SystemSettingsStore _store = SystemSettingsStore.CreateDefault();

    private static SystemSettingsViewModel? _current;

    /// <summary>
    /// 保存“应用序号”：在保存锁内单调递增，使内存应用顺序与写盘顺序严格一致。
    /// 单调递增且永不重置，保证重置存储后新保存的序号一定大于任何残留的后台回调序号。
    /// </summary>
    private static long _applySequence;

    /// <summary>已应用到内存单例的最新保存序号，仅在 UI 线程（含 Post 回调）读写，无需额外加锁。</summary>
    private static long _appliedSequence;

    /// <summary>
    /// 获取系统设置视图模型的单例实例。首次访问时从磁盘加载，后续通过 <see cref="Save"/> 自动同步。
    /// 单锁内完整发布：并发首次访问只产生一个实例。
    /// </summary>
    public static SystemSettingsViewModel Current
    {
        get
        {
            lock (_gate)
            {
                return _current ??= CreateCurrent();
            }
        }
    }

    /// <summary>
    /// 加载系统设置数据模型。文件缺失或损坏时返回安全默认值；旧位置有效时只读回退读取。
    /// 通常应使用 <see cref="Current"/> 获取可观察的视图模型，仅在需要独立副本时调用此方法。
    /// </summary>
    public static SystemSettings Load() => _store.Load().Settings;

    /// <summary>
    /// 保存系统设置并返回后持久化才同步 <see cref="Current"/> 单例。
    /// 与旧实现的关键差异：保存失败不再被吞掉，而是记录诊断并抛出异常，供 UI 明确提示（REQ-SETTINGS-001）。
    /// </summary>
    /// <exception cref="System.IO.IOException">写入、替换或发布失败时抛出，旧正式文件保持可读。</exception>
    public static void Save(SystemSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        lock (_gate)
        {
            // 先持久化；失败会抛出，此时不会修改内存单例，避免伪造“已保存”状态。
            SystemSettings persisted = _store.Save(settings);

            // 只有持久化成功才同步内存单例，且与首次发布共用同一把锁与同一个实例。
            SystemSettingsViewModel target = _current ??= CreateCurrent();
            // 在锁内分配单调序号，令“应用到内存的顺序”与“写盘顺序”严格一致。
            long sequence = ++_applySequence;
            ApplyToCurrent(target, persisted, sequence);
        }
    }

    private static SystemSettingsViewModel CreateCurrent()
        => _store.Load().Settings.ToViewModel();

    /// <summary>
    /// 将持久化成功的规范值同步到可观察单例。若在后台线程触发保存，则绑定属性变更必须回到 UI 线程执行，
    /// 避免跨线程集合/属性通知引发界面异常（NFR-REL-001）。
    /// </summary>
    private static void ApplyToCurrent(SystemSettingsViewModel target, SystemSettings settings, long sequence)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            ApplyIfLatest(target, settings, sequence);
            return;
        }

        Dispatcher.UIThread.Post(() => ApplyIfLatest(target, settings, sequence));
    }

    /// <summary>
    /// 仅当本次保存序号不早于已应用序号时才写入内存单例。
    /// 后台保存通过 <see cref="Dispatcher.UIThread.Post"/> 异步应用，其回调可能晚于随后在 UI 线程
    /// 直接应用的更新；若不加序号，迟到的旧回调会用过期值覆盖较新状态，导致内存与最后一次持久化不一致。
    /// 该方法始终在 UI 线程执行（直接分支或 Post 回调），因此对 <see cref="_appliedSequence"/> 的读写无需加锁。
    /// </summary>
    private static void ApplyIfLatest(SystemSettingsViewModel target, SystemSettings settings, long sequence)
    {
        if (sequence < _appliedSequence)
            return;

        _appliedSequence = sequence;
        target.FromModel(settings);
    }

    /// <summary>
    /// 测试专用：替换底层存储并重置单例，使设置并发/保存测试使用隔离的临时目录而非真实用户目录。
    /// 因涉及进程级静态状态，相关测试需在禁止并行化的集合中运行。
    /// </summary>
    internal static void ResetForTesting(SystemSettingsStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        lock (_gate)
        {
            _store = store;
            _current = null;
        }
    }
}
