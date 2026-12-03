using System.Runtime.CompilerServices;
using ImgLib.Models;

namespace ImgLib.Tests;

public sealed class DiscoveryTests
{
    [Theory]
    [InlineData(typeof(ImageService))]
    [InlineData(typeof(ImageFile))]
    [InlineData(typeof(RAWFile))]
    [InlineData(typeof(JpegFile))]
    [InlineData(typeof(PngFile))]
    [InlineData(typeof(VirtualFile))]
    [InlineData(typeof(ExifInfo))]
    [InlineData(typeof(NikonExifInfo))]
    [InlineData(typeof(ImageGenService))]
    public void RequiredPublicCompatibilityTypesAreDiscoverable(Type contractType)
    {
        Assert.True(contractType.IsPublic, $"公共兼容类型不可见：{contractType.FullName}");
    }

    [Fact]
    public void ImageFileRecordInheritanceIsPreserved()
    {
        Assert.Equal(typeof(ImageFile), typeof(RAWFile).BaseType);
        Assert.Equal(typeof(ImageFile), typeof(JpegFile).BaseType);
        Assert.Equal(typeof(ImageFile), typeof(PngFile).BaseType);
        Assert.True(typeof(IImageFile).IsAssignableFrom(typeof(VirtualFile)));
    }

    [Fact]
    public void CoreInternalsAreExposedOnlyToDeclaredConsumers()
    {
        string[] actual = typeof(ImageService).Assembly
            .GetCustomAttributes(typeof(InternalsVisibleToAttribute), inherit: false)
            .Cast<InternalsVisibleToAttribute>()
            .Select(attribute => attribute.AssemblyName)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        // 桌面程序复用内部颜色和模板语义，AOT Smoke 宿主仅验证内部编排，均不因此扩大核心公共 API。
        Assert.Equal(["ImgLib.AotSmoke", "ImgLib.Tests", "ImgLib.UI", "ImgLib.UI.Tests"], actual);
    }
}
