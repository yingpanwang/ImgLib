namespace ImgLib.UI.Services.Export;

/// <summary>
/// 在 worker 启动前按输入顺序分配全部目标。规划后 worker 不得再自行改名，也不得用覆盖解决竞争。
/// </summary>
internal sealed class OutputPathPlanner
{
    private const int MaximumCollisionProbes = 100_000;

    internal IReadOnlyList<ExportItemRequest> Plan(ExportBatchRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        StringComparer comparer = ExportPathSemantics.Comparer;
        string outputExtension = request.Settings.Extension;

        // 先按无冲突外观找冲突组，再按原输入顺序分配；任务完成顺序不会影响文件名。
        var defaultNameGroups = request.Sources
            .Select(source => GetDefaultStem(source.SourcePath) + outputExtension)
            .GroupBy(name => name, comparer)
            .ToDictionary(group => group.Key, group => group.Count(), comparer);

        var reservedPaths = new HashSet<string>(comparer);
        var planned = new ExportItemRequest[request.Sources.Count];

        for (int index = 0; index < request.Sources.Count; index++)
        {
            ExportSource source = request.Sources[index];
            string defaultStem = GetDefaultStem(source.SourcePath);
            bool hasBatchConflict = defaultNameGroups[defaultStem + outputExtension] > 1;
            string stem = hasBatchConflict
                ? $"{GetSafeBaseName(source.SourcePath)}_{GetSafeSourceExtension(source.SourcePath)}_水印"
                : defaultStem;

            string outputPath = AllocatePath(
                request.OutputDirectory,
                stem,
                outputExtension,
                reservedPaths,
                source.SourcePath);
            planned[index] = ExportItemRequest.CreateBatchItem(
                source.SourcePath,
                outputPath,
                request.Settings);
        }

        // 最后一道规划不变量：即使未来命名规则改变，也不能把两个来源映射到同一目标。
        if (planned.Select(item => item.OutputPath).Distinct(comparer).Count() != planned.Length)
            throw new IOException("无法为批量导出分配唯一目标路径。");

        return Array.AsReadOnly(planned);
    }

    private static string AllocatePath(
        string outputDirectory,
        string stem,
        string outputExtension,
        HashSet<string> reservedPaths,
        string sourcePath)
    {
        for (int suffix = 1; suffix <= MaximumCollisionProbes; suffix++)
        {
            string suffixText = suffix == 1 ? string.Empty : $"_{suffix}";
            string candidate = Path.GetFullPath(Path.Combine(
                outputDirectory,
                $"{stem}{suffixText}{outputExtension}"));

            // 已保留路径和既有文件都必须跳过；保留既有项在集合中可避免无意义重复探测。
            if (!reservedPaths.Add(candidate) || File.Exists(candidate))
                continue;

            return candidate;
        }

        throw new IOException($"无法为来源“{sourcePath}”安全分配不冲突的输出路径。");
    }

    private static string GetDefaultStem(string sourcePath)
        => $"{GetSafeBaseName(sourcePath)}_水印";

    private static string GetSafeBaseName(string sourcePath)
    {
        string name = Path.GetFileNameWithoutExtension(sourcePath);
        return string.IsNullOrWhiteSpace(name) ? "图片" : name;
    }

    private static string GetSafeSourceExtension(string sourcePath)
    {
        string extension = Path.GetExtension(sourcePath).TrimStart('.');
        var safeCharacters = extension
            .Select(character => char.IsLetterOrDigit(character) || character is '_' or '-'
                ? character
                : '_')
            .ToArray();
        string safeExtension = new string(safeCharacters).Trim('_');
        return string.IsNullOrEmpty(safeExtension) ? "无扩展名" : safeExtension;
    }
}

/// <summary>
/// 路径比较集中于一处。Windows 与常见 macOS 文件系统按不区分大小写保守处理，避免大小写变体互相覆盖。
/// </summary>
internal static class ExportPathSemantics
{
    internal static StringComparer Comparer { get; } =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

    internal static bool AreSamePath(string left, string right)
        => Comparer.Equals(Path.GetFullPath(left), Path.GetFullPath(right));
}
