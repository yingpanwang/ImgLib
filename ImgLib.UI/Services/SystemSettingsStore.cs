using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using ImgLib.UI.Models;
using ImgLib.UI.Services.Export;

namespace ImgLib.UI.Services;

/// <summary>
/// 系统设置的底层持久化实现，负责路径选择、旧位置只读迁移、取值规范化和原子保存。
/// 该类型为内部实现细节，仅供 <see cref="SystemSettingsService"/> 与测试使用，不扩大公共 API 承诺。
/// </summary>
/// <remarks>
/// 关键不变量：
/// <list type="bullet">
/// <item>新位置固定为 <c>LocalApplicationData/ImgLib/SystemSettings.json</c>，属于当前用户可写目录，
/// 不依赖安装目录写权限（NFR-SEC-001）。</item>
/// <item>旧位置 <c>AppContext.BaseDirectory/SystemSettings.json</c> 仅在新文件缺失时作为只读回退来源，
/// 永不作为写入或清理目标（NFR-COMP-005）。</item>
/// <item>保存使用唯一临时文件，序列化、写入、Flush 到磁盘、关闭成功后再安全替换正式文件；
/// 任一步失败只清理本次临时文件、保留旧正式文件并抛出可诊断异常。</item>
/// </list>
/// </remarks>
internal sealed class SystemSettingsStore
{
    internal const string ConfigFileName = "SystemSettings.json";

    private readonly ISystemSettingsFileSystem _fileSystem;

    /// <summary>使用真实文件系统与默认位置构造存储。</summary>
    internal SystemSettingsStore()
        : this(GetDefaultPrimaryPath(), GetDefaultLegacyPath(), new PhysicalSystemSettingsFileSystem())
    {
    }

    /// <summary>使用真实文件系统与显式路径构造存储，主要用于测试注入临时目录。</summary>
    internal SystemSettingsStore(string primaryPath, string legacyPath)
        : this(primaryPath, legacyPath, new PhysicalSystemSettingsFileSystem())
    {
    }

    /// <summary>使用可注入文件系统构造存储，测试可借此稳定模拟写入、替换、创建目录等故障。</summary>
    internal SystemSettingsStore(
        string primaryPath,
        string legacyPath,
        ISystemSettingsFileSystem fileSystem)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(primaryPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(legacyPath);
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        PrimaryPath = primaryPath;
        LegacyPath = legacyPath;
    }

    /// <summary>新位置（当前用户可写目录）设置文件完整路径。</summary>
    internal string PrimaryPath { get; }

    /// <summary>旧位置（应用安装目录）兼容设置文件完整路径，仅只读回退使用。</summary>
    internal string LegacyPath { get; }

    /// <summary>使用真实文件系统的默认存储。</summary>
    internal static SystemSettingsStore CreateDefault()
        => new(GetDefaultPrimaryPath(), GetDefaultLegacyPath(), new PhysicalSystemSettingsFileSystem());

    /// <summary>计算默认新位置：<c>LocalApplicationData/ImgLib/SystemSettings.json</c>。</summary>
    internal static string GetDefaultPrimaryPath()
    {
        string localApplicationData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localApplicationData, "ImgLib", ConfigFileName);
    }

    /// <summary>计算默认旧位置：<c>AppContext.BaseDirectory/SystemSettings.json</c>。</summary>
    internal static string GetDefaultLegacyPath()
        => Path.Combine(AppContext.BaseDirectory, ConfigFileName);

    /// <summary>
    /// 加载设置。新位置优先；新文件缺失时才只读回退旧位置；文件损坏时保留原文件并返回安全默认值。
    /// 不会因读取失败而覆盖任何已有文件。
    /// </summary>
    internal SystemSettingsLoadResult Load()
    {
        // 1) 新位置优先。即使损坏也绝不回退覆盖，保留原文件并给安全默认值。
        if (_fileSystem.FileExists(PrimaryPath))
        {
            try
            {
                SystemSettings parsed = Deserialize(_fileSystem.ReadAllText(PrimaryPath));
                return new SystemSettingsLoadResult(
                    SystemSettingsNormalizer.Normalize(parsed),
                    SystemSettingsLoadSource.PrimaryFile,
                    Diagnostic: null);
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"[SystemSettingsStore] 读取新位置设置失败，保留原文件并使用默认值：{ex.Message}");
                return new SystemSettingsLoadResult(
                    SystemSettings.Default,
                    SystemSettingsLoadSource.Default,
                    $"读取新位置设置失败：{ex.Message}");
            }
        }

        // 2) 旧位置只读回退：只有新位置缺失时才读取，成功读入内存，下一次显式保存才迁移到新位置。
        if (_fileSystem.FileExists(LegacyPath))
        {
            try
            {
                SystemSettings parsed = Deserialize(_fileSystem.ReadAllText(LegacyPath));
                return new SystemSettingsLoadResult(
                    SystemSettingsNormalizer.Normalize(parsed),
                    SystemSettingsLoadSource.LegacyFile,
                    Diagnostic: null);
            }
            catch (Exception ex)
            {
                Trace.TraceWarning($"[SystemSettingsStore] 读取旧位置设置失败，使用默认值：{ex.Message}");
                return new SystemSettingsLoadResult(
                    SystemSettings.Default,
                    SystemSettingsLoadSource.Default,
                    $"读取旧位置设置失败：{ex.Message}");
            }
        }

        return new SystemSettingsLoadResult(SystemSettings.Default, SystemSettingsLoadSource.Default, Diagnostic: null);
    }

    /// <summary>
    /// 规范化并原子保存设置。返回实际写入磁盘的规范化实例，便于调用方在持久化成功后同步内存状态。
    /// 保存失败时清理本次唯一临时文件、保留旧正式文件并抛出 <see cref="IOException"/>。
    /// </summary>
    internal SystemSettings Save(SystemSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        // 先规范化：磁盘内容与内存同步使用同一份规范值，避免格式索引/质量/预览非法值被持久化。
        SystemSettings normalized = SystemSettingsNormalizer.Normalize(settings);
        string? directory = Path.GetDirectoryName(PrimaryPath);

        // 唯一临时文件：GUID 保证并发保存之间互不覆盖，且与正式文件位于同一目录以便同卷原子替换。
        string temporaryPath = PrimaryPath + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            if (!string.IsNullOrEmpty(directory))
                _fileSystem.CreateDirectory(directory);

            // 序列化显式使用源生成类型信息，确保 AOT/裁剪下不依赖反射式 JSON（NFR-COMP-004）。
            byte[] payload = JsonSerializer.SerializeToUtf8Bytes(
                normalized,
                ImgLibUIJsonContext.Default.SystemSettings);

            _fileSystem.WriteTemporaryFile(temporaryPath, payload);
            _fileSystem.Publish(temporaryPath, PrimaryPath);
        }
        catch (Exception ex)
        {
            // 只清理本任务创建的临时文件；旧正式文件从未被触碰，因此保持可读。
            TryDelete(temporaryPath);
            Trace.TraceError($"[SystemSettingsStore] 保存系统设置失败（目标：{PrimaryPath}）：{ex.Message}");
            throw new IOException($"保存系统设置失败（目标：{PrimaryPath}）：{ex.Message}", ex);
        }

        return normalized;
    }

    private static SystemSettings Deserialize(string json)
    {
        SystemSettings? parsed = JsonSerializer.Deserialize(json, ImgLibUIJsonContext.Default.SystemSettings);
        return parsed ?? throw new JsonException("设置文件内容为空。");
    }

    private void TryDelete(string path)
    {
        try
        {
            _fileSystem.Delete(path);
        }
        catch (Exception ex)
        {
            // 清理失败不掩盖原始保存异常，仅留下诊断。
            Trace.TraceWarning($"[SystemSettingsStore] 清理临时文件失败（{path}）：{ex.Message}");
        }
    }
}

/// <summary>设置加载来源，用于区分正常读取、旧位置只读回退与安全默认值。</summary>
internal enum SystemSettingsLoadSource
{
    /// <summary>无可用文件或文件损坏，已使用安全默认值。</summary>
    Default = 0,

    /// <summary>来自当前用户可写的新位置。</summary>
    PrimaryFile = 1,

    /// <summary>来自安装目录旧位置的只读回退，尚未迁移。</summary>
    LegacyFile = 2,
}

/// <summary>设置加载结果，携带规范化后的设置、来源和一个可空的诊断信息。</summary>
internal sealed record SystemSettingsLoadResult(
    SystemSettings Settings,
    SystemSettingsLoadSource Source,
    string? Diagnostic)
{
    /// <summary>是否使用了旧位置只读回退（下一次成功保存才迁移到新位置）。</summary>
    internal bool UsedLegacyFallback => Source == SystemSettingsLoadSource.LegacyFile;
}

/// <summary>
/// 设置规范化：复用 B2 的格式映射与质量语义，非法值一律回退安全默认值。
/// 规范化始终在深拷贝上进行，不修改调用方持有的实例。
/// </summary>
internal static class SystemSettingsNormalizer
{
    internal static SystemSettings Normalize(SystemSettings source)
    {
        ArgumentNullException.ThrowIfNull(source);

        SystemSettings normalized = source.Clone();
        normalized.PreviewSettings ??= new PreviewSettings();

        // 格式索引复用 B2 导出映射：除明确 1（PNG）外的任何值都回退 JPEG（索引 0）。
        ExportFormat format = ExportFormatRules.FromSettingsIndex(normalized.DefaultOutputFormatIndex);
        normalized.DefaultOutputFormatIndex = format == ExportFormat.Png ? 1 : 0;

        // JPEG 质量与 B2 导出一致，规范化到 1—100。
        normalized.JpegQuality = Math.Clamp(normalized.JpegQuality, 1, 100);

        PreviewSettings preview = normalized.PreviewSettings;
        var defaults = new PreviewSettings();

        // 非法预览参数拒绝用于渲染，回退到安全默认值，避免除零或异常缩放。
        if (preview.AutoPreviewIntervalMs <= 0)
            preview.AutoPreviewIntervalMs = defaults.AutoPreviewIntervalMs;
        if (preview.PreviewMaxDimension <= 0)
            preview.PreviewMaxDimension = defaults.PreviewMaxDimension;
        if (!float.IsFinite(preview.PreviewMaxPercent) || preview.PreviewMaxPercent <= 0f || preview.PreviewMaxPercent > 100f)
            preview.PreviewMaxPercent = defaults.PreviewMaxPercent;

        return normalized;
    }
}

/// <summary>
/// 设置存储的底层文件操作抽象。默认实现使用真实文件系统；测试可注入替身在任意平台稳定模拟
/// 创建目录、临时写入和替换发布阶段的故障，而无需依赖特定平台的只读语义。
/// </summary>
internal interface ISystemSettingsFileSystem
{
    /// <summary>文件是否存在。</summary>
    bool FileExists(string path);

    /// <summary>读取全部文本内容。</summary>
    string ReadAllText(string path);

    /// <summary>确保目录存在。</summary>
    void CreateDirectory(string path);

    /// <summary>以 CreateNew 语义写入唯一临时文件，并 Flush 到磁盘后关闭。</summary>
    void WriteTemporaryFile(string path, ReadOnlySpan<byte> content);

    /// <summary>将临时文件安全替换为目标正式文件（目标可不存在）。</summary>
    void Publish(string temporaryPath, string destinationPath);

    /// <summary>删除文件（若存在）。</summary>
    void Delete(string path);
}

/// <summary>基于真实文件系统的默认实现。</summary>
internal sealed class PhysicalSystemSettingsFileSystem : ISystemSettingsFileSystem
{
    public bool FileExists(string path) => File.Exists(path);

    public string ReadAllText(string path) => File.ReadAllText(path);

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public void WriteTemporaryFile(string path, ReadOnlySpan<byte> content)
    {
        // CreateNew 阻止意外覆盖既有文件；显式 flushToDisk 保证替换前内容已落盘。
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(content);
        stream.Flush(flushToDisk: true);
    }

    public void Publish(string temporaryPath, string destinationPath)
    {
        // 临时文件与正式文件同目录同卷，Move(overwrite) 等价于原子重命名替换。
        File.Move(temporaryPath, destinationPath, overwrite: true);
    }

    public void Delete(string path)
    {
        if (File.Exists(path))
            File.Delete(path);
    }
}
