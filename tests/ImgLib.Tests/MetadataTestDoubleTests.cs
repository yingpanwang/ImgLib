using ImgLib.Models;
using ImgLib.Tests.TestDoubles;

namespace ImgLib.Tests;

public sealed class MetadataTestDoubleTests
{
    [Fact]
    public void InjectedCommonDirectoryDrivesTemplateValuesWithoutAFile()
    {
        var exif = new ExifMetadataTestDouble(
            [MetadataDirectoryTestDoubles.CreateCommonDirectory()]);

        Assert.Equal("TEST CAMERA", exif.Make);
        Assert.Equal("DETERMINISTIC MODEL", exif.Model);
        Assert.Equal("TEST CAMERA", exif.GetTemplateReplacements()["Make"]);
    }

    [Fact]
    public void InjectedNikonDirectoryProvidesDedicatedFieldsWithoutUnlicensedNef()
    {
        var nikonDirectory = MetadataDirectoryTestDoubles.CreateNikonDirectory();
        string? expectedLensType = nikonDirectory.GetDescription(
            MetadataExtractor.Formats.Exif.Makernotes.NikonType2MakernoteDirectory.TagLensType);
        Assert.False(string.IsNullOrWhiteSpace(expectedLensType));

        NikonExifInfo exif = MetadataDirectoryTestDoubles.CreateNikonExif(
            MetadataDirectoryTestDoubles.CreateCommonDirectory("NIKON TEST", "NEF DOUBLE"),
            nikonDirectory);

        Assert.Equal("12345", exif.ShutterCount);
        Assert.Equal(expectedLensType, exif.LensType);
        Assert.Equal("12345", exif.GetTemplateReplacements()["ShutterCount"]);
        Assert.Equal(expectedLensType, exif.GetTemplateReplacements()["LensType"]);
    }
}
