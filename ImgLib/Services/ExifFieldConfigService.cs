using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace ImgLib.Services;

/// <summary>
/// EXIF 字段映射配置的实际来源，用于诊断"配置从哪里来"。
/// </summary>
internal enum ExifFieldMappingSource
{
    /// <summary>内置默认映射（没有任何有效配置文件被采用）。</summary>
    Default = 0,

    /// <summary>当前用户 ImgLib 配置目录中的自定义文件。</summary>
    UserConfig = 1,

    /// <summary>应用基目录中的兼容配置文件。</summary>
    AppBaseConfig = 2,
}

/// <summary>
/// 映射配置加载状态，明确区分"文件缺失、非法 JSON、空映射、结构错误"等失败类型，
/// 便于 UI 只提示一次而非逐字段报警。
/// </summary>
internal enum ExifFieldMappingStatus
{
    /// <summary>已从某个配置文件成功加载。</summary>
    Loaded = 0,

    /// <summary>候选位置都不存在配置文件，使用内置默认。</summary>
    Missing = 1,

    /// <summary>文件存在但不是合法 JSON。</summary>
    MalformedJson = 2,

    /// <summary>文件是合法 JSON，但为空对象（没有任何映射项）。</summary>
    EmptyMapping = 3,

    /// <summary>文件是合法 JSON，但结构与字典不匹配（根非对象、值非字符串等）。</summary>
    StructureError = 4,

    /// <summary>文件存在但读取失败（权限、IO 等）。</summary>
    ReadError = 5,
}

/// <summary>
/// EXIF 字段映射的强类型加载诊断结果。
/// <see cref="Mappings"/> 始终是完整可用的只读快照（成功来源或内置默认），
/// 诊断字段记录实际来源与失败分类。该类型保持 internal，避免扩大公共 API 承诺。
/// </summary>
internal sealed class ExifFieldMappingResult
{
    public ExifFieldMappingResult(
        IReadOnlyDictionary<string, string> mappings,
        ExifFieldMappingSource source,
        ExifFieldMappingStatus status,
        string? diagnosticMessage)
    {
        Mappings = mappings;
        Source = source;
        Status = status;
        DiagnosticMessage = diagnosticMessage;
    }

    /// <summary>完整可用的字段映射只读快照，调用方不得修改。</summary>
    public IReadOnlyDictionary<string, string> Mappings { get; }

    /// <summary>实际采用的来源。</summary>
    public ExifFieldMappingSource Source { get; }

    /// <summary>加载状态分类。</summary>
    public ExifFieldMappingStatus Status { get; }

    /// <summary>人类可读的诊断信息，供 Trace 与 UI 单次提示使用。</summary>
    public string? DiagnosticMessage { get; }

    /// <summary>本次加载是否回退到内置默认（即没有采用任何有效配置文件）。</summary>
    public bool IsFallbackToDefault => Source == ExifFieldMappingSource.Default && Status != ExifFieldMappingStatus.Loaded;

    /// <summary>
    /// 是否存在需要提示用户的配置问题：仅当配置文件存在但损坏/空/结构错误/读取失败时为真。
    /// 纯粹"没有配置文件"属于正常默认行为，不触发 UI 提示。
    /// </summary>
    public bool HasConfigProblem =>
        Source == ExifFieldMappingSource.Default &&
        Status is ExifFieldMappingStatus.MalformedJson
            or ExifFieldMappingStatus.EmptyMapping
            or ExifFieldMappingStatus.StructureError
            or ExifFieldMappingStatus.ReadError;
}

/// <summary>
/// 加载 EXIF 字段名称映射配置，允许用户通过配置文件自定义显示名称。
/// 读取顺序为：用户 ImgLib 配置目录 → 应用基目录兼容文件 → 内置默认映射。
/// 全部读取通过核心源生成的 JsonTypeInfo 完成，不使用反射式反序列化回退（AOT 约束）。
/// </summary>
public static class ExifFieldConfigService
{
    private const string ConfigFileName = "ExifFieldMappings.json";

    /// <summary>
    /// 默认映射（英文 Key → 中文显示名），配置文件缺失或无效时使用。
    /// </summary>
    private static readonly Dictionary<string, string> DefaultMappings = new()
    {
        ["Make"] = "制造商",
        ["Model"] = "相机型号",
        ["LensMake"] = "镜头制造商",
        ["LensModel"] = "镜头型号",
        ["FNumber"] = "光圈",
        ["ISO"] = "ISO",
        ["FocalLength"] = "焦距",
        ["FocalLengthIn35mmFormat"] = "等效焦距",
        ["ExposureTime"] = "快门",
        ["DateTimeOriginal"] = "时间",
        ["ExposureCompensation"] = "曝光补偿",
        ["WhiteBalance"] = "白平衡",
        ["ExposureProgram"] = "拍摄模式",
        ["MeteringMode"] = "测光模式",
        ["CameraSerialNumber"] = "机身序列号",
        ["FirmwareVersion"] = "固件版本",
        ["ShutterCount"] = "快门次数",
        ["LensType"] = "镜头类型",
        ["AfType"] = "对焦类型",
        ["AfFocusPosition"] = "AF对焦点",
        ["QualityAndFileFormat"] = "画质格式",
        ["ColorMode"] = "色彩模式",
        ["ActiveDLighting"] = "Active D-Lighting",
        ["VignetteControl"] = "暗角控制",
        ["HighIsoNoiseReduction"] = "高ISO降噪",
        ["PictureControlName"] = "Picture Control",
        ["ImageStabilisation"] = "防抖",
        ["ShootingMode"] = "拍摄模式(Nikon)",
        ["FlashUsed"] = "闪光灯",
        ["FlashMode"] = "闪光灯模式",
        ["IsoMode"] = "ISO模式",
        ["SceneMode"] = "场景模式",
        ["MultiExposure"] = "多重曝光",
        ["PictureControlSharpness"] = "PC锐度",
        ["PictureControlClarity"] = "PC清晰度",
        ["PictureControlContrast"] = "PC对比度",
        ["PictureControlBrightness"] = "PC亮度",
        ["PictureControlSaturation"] = "PC饱和度",
    };

    /// <summary>内置默认映射的只读快照，作为所有回退路径的共享来源。</summary>
    private static readonly IReadOnlyDictionary<string, string> DefaultSnapshot =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(DefaultMappings, StringComparer.Ordinal));

    /// <summary>
    /// 保护 <see cref="_cachedResult"/> 的锁。加载在锁内一次性构建
    /// "映射 + 诊断" 的完整快照并发布，读取方不会观察到半初始化的字典。
    /// </summary>
    private static readonly object _cacheLock = new();

    /// <summary>当前缓存快照（映射与诊断同代次）；null 表示需要重建。</summary>
    private static ExifFieldMappingResult? _cachedResult;

    /// <summary>测试注入：覆盖用户配置目录；为空时使用 LocalApplicationData/ImgLib。</summary>
    internal static string? UserConfigDirectoryOverride { get; set; }

    /// <summary>测试注入：覆盖应用基目录；为空时使用 AppContext.BaseDirectory。</summary>
    internal static string? AppBaseDirectoryOverride { get; set; }

    /// <summary>
    /// 加载 EXIF 字段映射（带缓存），返回 Key→DisplayName 字典。
    /// 为兼容既有公共签名，每次返回缓存快照的防御性副本，调用方修改不会污染后续调用。
    /// </summary>
    public static Dictionary<string, string> LoadMappings()
    {
        ExifFieldMappingResult result = GetOrLoadSnapshot();

        // 防御性复制：公共返回值可被调用方任意修改，不得影响内部共享快照。
        var copy = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> pair in result.Mappings)
            copy[pair.Key] = pair.Value;
        return copy;
    }

    /// <summary>
    /// 返回当前快照的强类型诊断结果（内部使用）。<see cref="ExifFieldMappingResult.Mappings"/>
    /// 是只读快照引用，菜单等内部消费方可直接读取而无需逐项复制。
    /// </summary>
    internal static ExifFieldMappingResult LoadMappingsWithDiagnostics() => GetOrLoadSnapshot();

    /// <summary>
    /// 清除缓存，下次加载时重新读取配置文件。与加载共用同一把锁，原子替换引用。
    /// </summary>
    public static void ClearCache()
    {
        lock (_cacheLock)
        {
            // 与快路径的 Volatile.Read 配对，确保清理后的引用替换对读取线程可见。
            Volatile.Write(ref _cachedResult, null);
        }
    }

    /// <summary>测试用：清空缓存并恢复所有路径覆盖，避免跨用例污染。</summary>
    internal static void ResetForTests()
    {
        lock (_cacheLock)
        {
            Volatile.Write(ref _cachedResult, null);
        }

        UserConfigDirectoryOverride = null;
        AppBaseDirectoryOverride = null;
    }

    /// <summary>
    /// 取得当前快照：命中缓存直接返回同一完整快照；否则在锁内构建并一次性发布。
    /// </summary>
    private static ExifFieldMappingResult GetOrLoadSnapshot()
    {
        // 快速路径：已发布快照时无锁直接读取（引用读写具备原子性）。
        ExifFieldMappingResult? cached = Volatile.Read(ref _cachedResult);
        if (cached != null)
            return cached;

        lock (_cacheLock)
        {
            cached = _cachedResult;
            if (cached != null)
                return cached;

            // 锁内构建映射与诊断，保证两者属于同一代次且不会被调用方观察到半成品。
            ExifFieldMappingResult built = BuildSnapshot();
            Volatile.Write(ref _cachedResult, built);
            return built;
        }
    }

    /// <summary>
    /// 按"用户配置目录 → 应用基目录 → 内置默认"顺序构建完整快照。
    /// 每个候选文件按其自身诊断结果处理；遇到首个有效文件即采用，全部无效则回退默认。
    /// </summary>
    private static ExifFieldMappingResult BuildSnapshot()
    {
        string userDirectory = UserConfigDirectoryOverride
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ImgLib");
        string appBaseDirectory = AppBaseDirectoryOverride ?? AppContext.BaseDirectory;

        (string Directory, ExifFieldMappingSource Source)[] candidates =
        [
            (userDirectory, ExifFieldMappingSource.UserConfig),
            (appBaseDirectory, ExifFieldMappingSource.AppBaseConfig),
        ];

        // 记录首个"存在但无效"文件的诊断：当所有候选都无效时，用它给出最贴近的来源原因。
        ExifFieldMappingStatus firstFailureStatus = ExifFieldMappingStatus.Missing;
        string? firstFailureMessage = null;
        bool sawAnyFile = false;

        foreach ((string directory, ExifFieldMappingSource source) in candidates)
        {
            if (string.IsNullOrWhiteSpace(directory))
                continue;

            string path = Path.Combine(directory, ConfigFileName);
            if (!File.Exists(path))
                continue;

            sawAnyFile = true;
            (ExifFieldMappingStatus status, IReadOnlyDictionary<string, string>? mappings, string message) =
                TryLoadFile(path);

            if (status == ExifFieldMappingStatus.Loaded && mappings != null)
            {
                string successMessage = $"已从 {source} 加载 {mappings.Count} 个 EXIF 字段映射：{path}";
                Trace.TraceInformation("[ExifFieldConfigService] " + successMessage);
                return new ExifFieldMappingResult(mappings, source, status, successMessage);
            }

            // 该候选无效：记录首个失败原因后继续尝试下一来源（例如用户文件损坏时回退到应用基目录）。
            if (firstFailureMessage == null)
            {
                firstFailureStatus = status;
                firstFailureMessage = message;
            }
        }

        // 无有效来源：回退内置默认。存在配置文件时按警告记录，纯缺失按信息记录。
        ExifFieldMappingStatus fallbackStatus = sawAnyFile ? firstFailureStatus : ExifFieldMappingStatus.Missing;
        string diagnostic = sawAnyFile
            ? $"EXIF 字段映射配置无效，已回退内置默认。原因：{firstFailureMessage}"
            : "未找到 ExifFieldMappings.json，使用内置默认 EXIF 字段映射。";

        if (sawAnyFile)
            Trace.TraceWarning("[ExifFieldConfigService] " + diagnostic);
        else
            Trace.TraceInformation("[ExifFieldConfigService] " + diagnostic);

        return new ExifFieldMappingResult(DefaultSnapshot, ExifFieldMappingSource.Default, fallbackStatus, diagnostic);
    }

    /// <summary>
    /// 读取并解析单个配置文件，返回强类型状态。
    /// 先以 JsonDocument 判定"是否合法 JSON 与结构"，再用源生成的 JsonTypeInfo 反序列化，
    /// 从而把非法 JSON 与结构错误区分开，且全程不触发反射式反序列化。
    /// </summary>
    private static (ExifFieldMappingStatus Status, IReadOnlyDictionary<string, string>? Mappings, string Message)
        TryLoadFile(string path)
    {
        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return (ExifFieldMappingStatus.ReadError, null, $"文件读取失败：{ex.Message}");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            return (ExifFieldMappingStatus.MalformedJson, null, $"非法 JSON：{ex.Message}");
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return (ExifFieldMappingStatus.StructureError, null,
                    $"根节点应为 JSON 对象，实际为 {root.ValueKind}。");
            }

            bool hasAnyProperty = false;
            foreach (JsonProperty property in root.EnumerateObject())
            {
                hasAnyProperty = true;
                if (property.Value.ValueKind != JsonValueKind.String)
                {
                    return (ExifFieldMappingStatus.StructureError, null,
                        $"字段 \"{property.Name}\" 的值应为字符串，实际为 {property.Value.ValueKind}。");
                }
            }

            if (!hasAnyProperty)
                return (ExifFieldMappingStatus.EmptyMapping, null, "配置为空对象，没有任何映射项。");
        }

        // 关键 AOT 约束：显式使用源生成的 JsonTypeInfo，禁止 JsonSerializer.Deserialize<T>(string) 反射回退。
        try
        {
            Dictionary<string, string>? mappings = JsonSerializer.Deserialize(
                json, ImgLibJsonContext.Default.DictionaryStringString);

            if (mappings is null)
                return (ExifFieldMappingStatus.EmptyMapping, null, "反序列化结果为 null。");
            if (mappings.Count == 0)
                return (ExifFieldMappingStatus.EmptyMapping, null, "配置为空对象，没有任何映射项。");

            // 包装为只读，杜绝内部共享快照被意外修改。
            IReadOnlyDictionary<string, string> readOnly =
                new ReadOnlyDictionary<string, string>(mappings);
            return (ExifFieldMappingStatus.Loaded, readOnly, $"加载成功：{mappings.Count} 项。");
        }
        catch (JsonException ex)
        {
            return (ExifFieldMappingStatus.StructureError, null, $"结构错误：{ex.Message}");
        }
    }
}
