using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using ImgLib.Tests.TestUtilities;
using ImgLib.UI.ViewModels;

namespace ImgLib.UI.Tests.ImageInfo;

public sealed class ImgFileDescViewModelTests
{
    [Fact]
    public void MegapixelCalculationUsesInt64BeforeDoubleFormatting()
    {
        var viewModel = new ImgFileDescViewModel
        {
            PixelWidth = 50_000,
            PixelHeight = 50_000,
        };

        Assert.Equal("2500.0 MP", viewModel.MegapixelDisplay);

        viewModel.PixelWidth = 0;
        Assert.Null(viewModel.MegapixelDisplay);
    }

    [Fact]
    public void SwitchingImagesOneHundredTimesKeepsOnlyHeaderInformation()
    {
        using var temp = new TemporaryDirectory();
        string first = TestImageAssetGenerator.CreateJpeg(temp.GetFilePath("first.jpg"));
        string second = TestImageAssetGenerator.CreatePng(temp.GetFilePath("second.png"));
        var viewModel = new ImgFileDescViewModel();

        for (int i = 0; i < 100; i++)
        {
            viewModel.UpdateFromFile(i % 2 == 0 ? first : second);
            Assert.Equal(12, viewModel.PixelWidth);
            Assert.Equal(10, viewModel.PixelHeight);
            Assert.Null(viewModel.ImageFileSource);
        }
    }

    [AvaloniaFact]
    public void UpdateReleasesAndClearsLegacyBitmapProperty()
    {
        using var temp = new TemporaryDirectory();
        string first = TestImageAssetGenerator.CreateJpeg(temp.GetFilePath("legacy-first.jpg"));
        string second = TestImageAssetGenerator.CreatePng(temp.GetFilePath("legacy-second.png"));
        var viewModel = new ImgFileDescViewModel
        {
            ImageFileSource = new Bitmap(first),
        };

        viewModel.UpdateFromFile(second);

        Assert.Null(viewModel.ImageFileSource);
        Assert.Equal(second, viewModel.FilePath);
    }

    [Fact]
    public void DecodeFailureClearsAllPreviousFileState()
    {
        using var temp = new TemporaryDirectory();
        string valid = TestImageAssetGenerator.CreateJpeg(temp.GetFilePath("valid.jpg"));
        string corrupt = TestImageAssetGenerator.CreateCorruptImage(temp.GetFilePath("corrupt.jpg"));
        var viewModel = new ImgFileDescViewModel(valid);
        Assert.NotNull(viewModel.FilePath);

        viewModel.UpdateFromFile(corrupt);

        Assert.Null(viewModel.FilePath);
        Assert.Equal(0, viewModel.PixelWidth);
        Assert.Equal(0, viewModel.PixelHeight);
        Assert.Null(viewModel.FileSize);
        Assert.Null(viewModel.FileCreationTime);
        Assert.Null(viewModel.FileModifiedTime);
        Assert.Null(viewModel.ImageFileSource);
    }
}
