using ImgLib.Models;

namespace ImgLib.Tests.Models;

public sealed class ExifInfoFactoryTests
{
    [Theory]
    [InlineData("photo.nef")]
    [InlineData("photo.NEF")]
    [InlineData("camera.NeF")]
    public void FactoryAndAllImageFileConstructionPathsCreateNikonMetadata(string path)
    {
        Assert.IsType<NikonExifInfo>(ExifInfoFactory.Create(path));
        Assert.IsType<NikonExifInfo>(new RAWFile(path).Exif);
        Assert.IsType<NikonExifInfo>(ImageFile.GetImageFile(path).Exif);
    }

    [Theory]
    [InlineData("photo.jpg")]
    [InlineData("photo.png")]
    [InlineData("photo.arw")]
    public void NonNefSourcesNeverReceiveForgedNikonFields(string path)
    {
        Assert.IsType<ExifInfo>(ExifInfoFactory.Create(path));
        Assert.IsType<ExifInfo>(new JpegFile(path).Exif);
        Assert.IsType<ExifInfo>(new RAWFile(path, throwExIfNotSupportRAWType: false).Exif);
    }
}
