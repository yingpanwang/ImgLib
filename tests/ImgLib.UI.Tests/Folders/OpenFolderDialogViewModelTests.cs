using ImgLib.Tests.TestUtilities;
using ImgLib.UI.ViewModels;

namespace ImgLib.UI.Tests.Folders;

/// <summary>
/// B4-06：验证真实路径、编辑文本与跨平台缩略显示相互分离；显示值永不反向污染确认所用的完整路径。
/// </summary>
public sealed class OpenFolderDialogViewModelTests
{
    [Fact]
    public void ShortPathIsReturnedUnchanged()
    {
        string path = @"C:\short\path";
        Assert.Equal(path, OpenFolderDialogViewModel.TruncatePath(path));
    }

    [Fact]
    public void WindowsDriveRootAndBackslashArePreserved()
    {
        string path = @"C:\Users\someone\Documents\Projects\Images\2024\long_subfolder\照片合集\final_image.png";

        string result = OpenFolderDialogViewModel.TruncatePath(path);

        Assert.Equal(@"C:\Users\...\照片合集\final_image.png", result);
        Assert.StartsWith(@"C:\", result);
        Assert.DoesNotContain("/", result); // 不新增 POSIX 分隔符
    }

    [Fact]
    public void UncShareRootAndBackslashArePreserved()
    {
        string path = @"\\server-name\share-folder\department\team\project\assets\deep\nested\image-file.png";

        string result = OpenFolderDialogViewModel.TruncatePath(path);

        Assert.Equal(@"\\server-name\share-folder\department\...\nested\image-file.png", result);
        Assert.StartsWith(@"\\server-name\share-folder", result);
        Assert.DoesNotContain("/", result);
    }

    [Fact]
    public void PosixRootAndForwardSlashArePreserved()
    {
        string path = "/Users/username/Pictures/Photography/2024/travel/italy/rome/final-photo.png";

        string result = OpenFolderDialogViewModel.TruncatePath(path);

        Assert.Equal("/Users/.../rome/final-photo.png", result);
        Assert.StartsWith("/", result);
        Assert.DoesNotContain("\\", result); // 不新增反斜杠，避免破坏 POSIX 根段
    }

    [Fact]
    public void PathWithInsufficientSegmentsIsNotTruncated()
    {
        // 段数不足四段（根 + 仅两段），即使超长也不缩略，避免破坏语义
        string path = @"C:\" + new string('a', 60) + @"\file.bin";

        string result = OpenFolderDialogViewModel.TruncatePath(path);

        Assert.Equal(path, result);
        Assert.DoesNotContain("...", result);
    }

    [Fact]
    public void LostFocusTruncationNeverPollutesRealPath()
    {
        using var temp = new TemporaryDirectory();
        string realDir = CreateLongDirectory(temp);

        var viewModel = new OpenFolderDialogViewModel(null!)
        {
            FolderPath = realDir,
        };

        // 程序化设置真实路径：显示缩略，但真实值保持完整
        Assert.Equal(realDir, viewModel.FolderPath);
        Assert.NotEqual(realDir, viewModel.DisplayFolderPath);
        Assert.Contains("...", viewModel.DisplayFolderPath);

        // 失焦缩略是显示操作，不得回写真实路径
        viewModel.TruncateForDisplay();
        Assert.Equal(realDir, viewModel.FolderPath);
        Assert.DoesNotContain("...", viewModel.FolderPath);
    }

    [Fact]
    public void NonEditingDisplayChangeDoesNotWriteRealPath()
    {
        using var temp = new TemporaryDirectory();
        string realDir = CreateLongDirectory(temp);

        var viewModel = new OpenFolderDialogViewModel(null!) { FolderPath = realDir };
        string before = viewModel.FolderPath;

        // 非编辑态直接改显示文本（模拟程序化缩略/外部赋值）不能改变真实路径
        viewModel.DisplayFolderPath = @"C:\truncated\...\value";

        Assert.Equal(before, viewModel.FolderPath);
        Assert.False(viewModel.IsEditingForTests);
    }

    [Fact]
    public void EditingTextCommitsRealPathAndConfirmUsesFullValue()
    {
        using var temp = new TemporaryDirectory();
        string firstDir = CreateLongDirectory(temp);
        using var secondTemp = new TemporaryDirectory();
        string secondDir = CreateLongDirectory(secondTemp);

        var viewModel = new OpenFolderDialogViewModel(null!) { FolderPath = firstDir };

        // 聚焦进入编辑态：展开完整真实路径
        viewModel.ExpandForEditing();
        Assert.True(viewModel.IsEditingForTests);
        Assert.Equal(firstDir, viewModel.DisplayFolderPath);

        // 用户编辑中的文本可单向提交到真实路径
        viewModel.DisplayFolderPath = secondDir;
        Assert.Equal(secondDir, viewModel.FolderPath);

        // 失焦缩略后真实路径仍为完整值，确认读取完整值而非缩略显示
        viewModel.TruncateForDisplay();
        Assert.False(viewModel.IsEditingForTests);
        Assert.Equal(secondDir, viewModel.FolderPath);

        viewModel.Confirm();
        Assert.True(viewModel.Confirmed);
        Assert.Equal(secondDir, viewModel.FolderPath);
    }

    [Fact]
    public void ConfirmOnTruncatedDisplayStillOpensRealDirectory()
    {
        using var temp = new TemporaryDirectory();
        string realDir = CreateLongDirectory(temp);

        var viewModel = new OpenFolderDialogViewModel(null!) { FolderPath = realDir };
        viewModel.TruncateForDisplay();
        Assert.Contains("...", viewModel.DisplayFolderPath);

        viewModel.Confirm();

        Assert.True(viewModel.Confirmed);
        Assert.Equal(realDir, viewModel.FolderPath);
        Assert.DoesNotContain("...", viewModel.FolderPath);
    }

    /// <summary>在临时目录内嵌套生成超过 50 字符的真实目录，且不依赖开发者本机路径。</summary>
    private static string CreateLongDirectory(TemporaryDirectory temp)
    {
        string dir = temp.RootPath;
        int index = 0;
        while (dir.Length <= 60)
        {
            dir = Path.Combine(dir, "segment" + index++);
        }

        Directory.CreateDirectory(dir);
        return dir;
    }
}
