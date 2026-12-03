using System.Reflection;
using ImgLib.Models;
using ImgLib.Tests.TestUtilities;

namespace ImgLib.Tests.Models;

/// <summary>
/// B5-05：FileGroup 一致快照与 ImageFile 记录继承回归测试。
/// </summary>
public sealed class FileGroupTests
{
    [Fact]
    public void SetterEnumeratesSourceExactlyOnceAndBuildsConsistentSnapshot()
    {
        using var directory = new TemporaryDirectory();
        var files = new[]
        {
            CreateFile(directory, "first.jpg"),
            CreateFile(directory, "second.jpg"),
        };
        var source = new SingleUseSequence(files);

        var group = new FileGroup { Files = source };

        // 只能枚举一次的来源必须只被物化一次，不得重复枚举。
        Assert.Equal(1, source.Enumerations);
        Assert.Equal(2, group.Count);
        Assert.Equal("first", group.DisplayName);
        Assert.Equal(directory.RootPath, group.DisplayPath);
    }

    [Fact]
    public void MutatingOriginalCollectionAfterAssignmentDoesNotAffectSnapshot()
    {
        using var directory = new TemporaryDirectory();
        var files = new List<ImageFile>
        {
            CreateFile(directory, "a.jpg"),
            CreateFile(directory, "b.png"),
            CreateFile(directory, "c.gif"),
        };

        var group = new FileGroup { Files = files };
        Assert.Equal(3, group.Count);
        Assert.Equal("a", group.DisplayName);

        // 赋值后修改原集合：展示值与数量必须仍来自同一快照。
        files.RemoveAt(0);
        files.Add(CreateFile(directory, "d.jpg"));

        Assert.Equal(3, group.Count);
        Assert.Equal("a", group.DisplayName);
        Assert.Equal(directory.RootPath, group.DisplayPath);
    }

    [Fact]
    public void EmptyAndNullCollectionsClearDisplayValues()
    {
        using var directory = new TemporaryDirectory();
        var group = new FileGroup { Files = new[] { CreateFile(directory, "a.jpg") } };
        Assert.Equal(1, group.Count);
        Assert.Equal("a", group.DisplayName);

        group.Files = Array.Empty<ImageFile>();
        Assert.Equal(0, group.Count);
        Assert.Equal(string.Empty, group.DisplayName);
        Assert.Equal(string.Empty, group.DisplayPath);

        // null 视为空分组，同样清空展示，不残留旧首项。
        group.Files = null;
        Assert.Equal(0, group.Count);
        Assert.Equal(string.Empty, group.DisplayName);
        Assert.Equal(string.Empty, group.DisplayPath);
    }

    [Fact]
    public void ImageFileRecordInheritanceIsPreserved()
    {
        Assert.Equal(typeof(ImageFile), typeof(RAWFile).BaseType);
        Assert.Equal(typeof(ImageFile), typeof(JpegFile).BaseType);
        Assert.Equal(typeof(ImageFile), typeof(PngFile).BaseType);

        // 记录类型应保留编译器生成的 <Clone>$ 成员，说明未退化为普通 class。
        Assert.NotNull(typeof(ImageFile).GetMethod(
            "<Clone>$",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
    }

    private static ImageFile CreateFile(TemporaryDirectory directory, string fileName)
    {
        string path = directory.GetFilePath(fileName);
        File.WriteAllText(path, string.Empty);
        return new JpegFile(path);
    }

    /// <summary>只能成功枚举一次的序列，用于检测 setter 是否重复枚举来源。</summary>
    private sealed class SingleUseSequence : IEnumerable<ImageFile>
    {
        private readonly IReadOnlyList<ImageFile> _items;
        private int _enumerations;

        public SingleUseSequence(IReadOnlyList<ImageFile> items) => _items = items;

        public int Enumerations => _enumerations;

        public IEnumerator<ImageFile> GetEnumerator()
        {
            if (Interlocked.Increment(ref _enumerations) > 1)
                throw new InvalidOperationException("来源被重复枚举。");

            return _items.GetEnumerator();
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
