using System.Text;
using Avalonia.Platform.Storage;

namespace ImgLib.UI.ViewModels;

public partial class OpenFolderDialogViewModel : ViewModelBase
{
    private readonly IStorageProvider _storageProvider;

    /// <summary>抑制显示值与真实值之间的程序化回写，避免缩略结果反向污染真实路径。</summary>
    private bool _suppressDisplaySync;

    /// <summary>
    /// 明确编辑态：仅当 TextBox 获得焦点且由用户手工输入时，显示文本才允许单向提交真实路径。
    /// 失焦缩略、浏览按钮与代码赋值都属于“显示操作”，不得改变确认所用的完整真实路径。
    /// </summary>
    private bool _isEditing;

    public OpenFolderDialogViewModel(IStorageProvider storageProvider)
    {
        _storageProvider = storageProvider;
    }

    /// <summary>
    /// 用户选择或输入的完整文件夹路径（真实值，确认与访问的唯一依据）。
    /// </summary>
    [ObservableProperty]
    public partial string FolderPath { get; set; } = string.Empty;

    /// <summary>
    /// 用于 TextBox 显示的缩略路径。超长时自动截断，中间用 "..." 代替。
    /// 该值只是显示投影，任何时候都不作为打开目录的真实来源。
    /// </summary>
    [ObservableProperty]
    public partial string DisplayFolderPath { get; set; } = string.Empty;

    /// <summary>
    /// 用户点击确认后，关闭窗口前由 Window 设置
    /// </summary>
    public bool Confirmed { get; set; }

    /// <summary>测试专用：当前是否处于编辑态；生产绑定入口不依赖此属性。</summary>
    internal bool IsEditingForTests => _isEditing;

    // ═══════════════════════════════════════════════════════════════
    //  聚焦 / 失焦（由 View 层调用）
    // ═══════════════════════════════════════════════════════════════

    /// <summary>
    /// 进入编辑态：展开完整真实路径，之后用户的输入可单向提交到 <see cref="FolderPath"/>。
    /// </summary>
    internal void BeginEditing()
    {
        _isEditing = true;
        SetDisplayInternal(FolderPath);
    }

    /// <summary>
    /// 结束编辑态：仅把真实路径缩略为显示文本；这是纯显示操作，绝不回写真实路径。
    /// </summary>
    internal void EndEditing()
    {
        _isEditing = false;
        SetDisplayInternal(TruncatePath(FolderPath));
    }

    /// <summary>
    /// TextBox 获得焦点时展开完整路径，方便用户编辑。
    /// </summary>
    public void ExpandForEditing() => BeginEditing();

    /// <summary>
    /// TextBox 失去焦点时缩略显示（显示操作，不影响真实路径）。
    /// </summary>
    public void TruncateForDisplay() => EndEditing();

    // ═══════════════════════════════════════════════════════════════
    //  属性变更回调
    // ═══════════════════════════════════════════════════════════════

    /// <summary>
    /// FolderPath 变化时（来自浏览按钮或代码设置）→ 刷新显示：非编辑态缩略，编辑态保持展开。
    /// </summary>
    partial void OnFolderPathChanged(string oldValue, string newValue)
    {
        if (_suppressDisplaySync) return;
        if (oldValue == newValue) return;

        SetDisplayInternal(_isEditing ? newValue : TruncatePath(newValue));
    }

    /// <summary>
    /// DisplayFolderPath 变化时（用户手工输入）→ 仅在编辑态才单向提交到真实路径。
    /// 非编辑态的程序化缩略变化一律忽略，防止显示值反向污染真实路径。
    /// </summary>
    partial void OnDisplayFolderPathChanged(string oldValue, string newValue)
    {
        if (_suppressDisplaySync) return;
        if (oldValue == newValue) return;
        if (!_isEditing) return;

        _suppressDisplaySync = true;
        FolderPath = newValue;
        _suppressDisplaySync = false;
    }

    /// <summary>以“不回写真实路径”的方式更新显示文本。</summary>
    private void SetDisplayInternal(string value)
    {
        if (DisplayFolderPath == value)
            return;

        _suppressDisplaySync = true;
        DisplayFolderPath = value;
        _suppressDisplaySync = false;
    }

    // ═══════════════════════════════════════════════════════════════
    //  命令
    // ═══════════════════════════════════════════════════════════════

    /// <summary>
    /// 点击文件夹图标 → 打开系统文件夹选择对话框
    /// </summary>
    [RelayCommand]
    public async Task BrowseFolder()
    {
        var folders = await _storageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            AllowMultiple = false,
            Title = "选择图片目录",
        });

        if (folders == null || folders.Count == 0)
            return;

        // 浏览结果写回真实路径；显示刷新由 OnFolderPathChanged 负责（失焦后为缩略）。
        FolderPath = folders[0].Path.LocalPath;
    }

    /// <summary>
    /// 确认：验证真实路径不为空且是有效目录；确认只读取完整真实值。
    /// </summary>
    [RelayCommand]
    public void Confirm()
    {
        if (string.IsNullOrWhiteSpace(FolderPath))
            return;

        if (!Directory.Exists(FolderPath))
            return;

        Confirmed = true;
    }

    /// <summary>
    /// 取消
    /// </summary>
    [RelayCommand]
    public void Cancel()
    {
        Confirmed = false;
    }

    // ═══════════════════════════════════════════════════════════════
    //  路径缩略工具
    // ═══════════════════════════════════════════════════════════════

    /// <summary>
    /// 纯显示缩略：把长路径缩略为“根 + 首段 + ... + 尾两段”，并保留原始分隔符方向。
    /// 分别识别驱动器根（<c>C:\</c> 或 <c>C:/</c>）、UNC 根（<c>\\server\share</c> 或 <c>//server/share</c>）
    /// 与 POSIX 根（<c>/</c>），不调用任何会规范化或改写真实路径的逻辑。
    /// 短路径或段数不足（无法保留首尾段）时原样返回，避免破坏语义。
    /// </summary>
    internal static string TruncatePath(string path, int maxLength = 50)
    {
        if (string.IsNullOrEmpty(path) || path.Length <= maxLength)
            return path;

        if (!TrySplitRoot(path, out string root, out string remainder, out char separator))
            return path;

        string[] segments = remainder.Split(separator, StringSplitOptions.RemoveEmptyEntries);

        // 至少需要“首段 + 两个尾段”才值得缩略；不足四段（含根）时保持原样。
        if (segments.Length <= 2)
            return path;

        string first = segments[0];
        string last2 = segments[^2];
        string last1 = segments[^1];

        var builder = new StringBuilder();
        builder.Append(root);
        if (root.Length == 0 || root[^1] != separator)
            builder.Append(separator);
        builder.Append(first);
        builder.Append(separator);
        builder.Append("...");
        builder.Append(separator);
        builder.Append(last2);
        builder.Append(separator);
        builder.Append(last1);
        return builder.ToString();
    }

    /// <summary>
    /// 拆分路径的根与其余部分，返回原始分隔符方向。
    /// 无法识别的相对路径返回 false，交由调用方原样保留。
    /// </summary>
    private static bool TrySplitRoot(string path, out string root, out string remainder, out char separator)
    {
        root = string.Empty;
        remainder = string.Empty;
        separator = Path.DirectorySeparatorChar;

        // 1. Windows 驱动器根：字母 + ':' + 分隔符
        if (path.Length >= 3 && char.IsLetter(path[0]) && path[1] == ':' && IsSeparator(path[2]))
        {
            separator = path[2];
            root = path[..3];
            remainder = path[3..];
            return true;
        }

        // 2. UNC 根：两个前导分隔符 + server + share
        if (path.Length >= 2 && IsSeparator(path[0]) && IsSeparator(path[1]))
        {
            separator = path[0];
            string rest = path[2..];
            string[] parts = rest.Split(separator, StringSplitOptions.RemoveEmptyEntries);

            if (parts.Length >= 2)
            {
                root = $"{separator}{separator}{parts[0]}{separator}{parts[1]}";
                int consumed = 2 + parts[0].Length + 1 + parts[1].Length;
                remainder = consumed < path.Length && IsSeparator(path[consumed])
                    ? path[(consumed + 1)..]
                    : path[consumed..];
                return true;
            }

            if (parts.Length == 1)
            {
                // 只有 \\server：根为服务器名，没有可缩略的尾段
                root = $"{separator}{separator}{parts[0]}";
                remainder = string.Empty;
                return true;
            }

            return false;
        }

        // 3. POSIX 根：单个前导分隔符
        if (IsSeparator(path[0]))
        {
            separator = path[0];
            root = path[0].ToString();
            remainder = path[1..];
            return true;
        }

        // 相对路径无法识别根，保持原样
        return false;
    }

    private static bool IsSeparator(char value) => value is '\\' or '/';
}
