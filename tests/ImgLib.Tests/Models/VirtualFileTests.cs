using ImgLib.Models;

namespace ImgLib.Tests.Models;

/// <summary>
/// B5-05：VirtualFile 受限契约回归测试，确保不再泄漏占位异常、不伪造空流。
/// </summary>
public sealed class VirtualFileTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyOrWhitespaceVirtualPathThrowsArgumentException(string path)
    {
        // 空白路径无法表达任何来源，应为明确的调用方参数错误。
        Assert.Throws<ArgumentException>(() => new VirtualFile(path));
    }

    [Fact]
    public void NullVirtualPathThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new VirtualFile(null!));
    }

    [Theory]
    [InlineData("virtual://photo.jpg")]
    [InlineData("mem://1")]
    public void SyntaxAcceptablePathCanBeConstructed(string path)
    {
        // 语法可接受的虚拟路径允许构造，但当前没有已定义的内容来源。
        var file = new VirtualFile(path);
        Assert.NotNull(file);
    }

    [Fact]
    public void ReadingWithoutContentSourceThrowsNotSupportedInsteadOfPlaceholder()
    {
        var file = new VirtualFile("virtual://photo.jpg");

        Exception? exception = Record.Exception(() => file.GetSourceStream());

        Assert.NotNull(exception);
        // 必须是明确的不支持契约，而不是表示开发未完成的 NotImplementedException。
        Assert.IsType<NotSupportedException>(exception);
        Assert.IsNotType<NotImplementedException>(exception);
    }

    [Fact]
    public void VirtualFileRetainsRecordIdentityEqualityAndInterface()
    {
        Assert.True(typeof(VirtualFile).IsClass);
        Assert.Contains(typeof(IImageFile), typeof(VirtualFile).GetInterfaces());

        // 记录相等性以虚拟路径为身份：同路径相等、异路径不等。
        var first = new VirtualFile("virtual://a");
        var samePath = new VirtualFile("virtual://a");
        var otherPath = new VirtualFile("virtual://b");

        Assert.Equal(first, samePath);
        Assert.True(first == samePath);
        Assert.NotEqual(first, otherPath);

        // with 表达式保持记录语义，产生相等副本。
        var copy = first with { };
        Assert.Equal(first, copy);
    }
}
