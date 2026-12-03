using SkiaSharp;

namespace ImgLib.Tests.ImageProcessing;

public sealed class DownsampleImageTests
{
    [Fact]
    public void ActualResizeReturnsOwnedDistinctBitmap()
    {
        using var original = CreateBitmap(100, 50);
        SKBitmap result = ImageService.DownsampleImage(original, 50);
        using (result)
        {
            Assert.NotSame(original, result);
            Assert.Equal(50, result.Width);
            Assert.Equal(25, result.Height);
        }
    }

    [Fact]
    public void NoResizeBorrowsTheOriginalInstance()
    {
        using var original = CreateBitmap(100, 50);
        SKBitmap result = ImageService.DownsampleImage(original, 200);

        Assert.Same(original, result);
        Assert.Equal(100, result.Width);
    }

    [Fact]
    public void PercentModeAndVeryNarrowResultsNeverReturnZeroDimensions()
    {
        using var original = CreateBitmap(3, 1000);
        SKBitmap result = ImageService.DownsampleImage(original, 0.1f, isPercent: true);
        using (result)
        {
            Assert.Equal(1, result.Width);
            Assert.Equal(1, result.Height);
        }
    }

    [Fact]
    public void EmptyBitmapIsRejected()
    {
        using var empty = new SKBitmap();
        Assert.Throws<ArgumentException>(() => ImageService.DownsampleImage(empty, 10));
    }

    [Fact]
    public void NullBitmapIsRejected()
    {
        Assert.Throws<ArgumentNullException>(() => ImageService.DownsampleImage(null!, 10));
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void InvalidValuesAreRejectedInBothModes(float value)
    {
        using var original = CreateBitmap(100, 50);
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageService.DownsampleImage(original, value));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ImageService.DownsampleImage(original, value, isPercent: true));
    }

    [Theory]
    [InlineData(100.01f)]
    [InlineData(float.MaxValue)]
    public void PercentAboveOneHundredIsRejected(float value)
    {
        using var original = CreateBitmap(100, 50);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ImageService.DownsampleImage(original, value, isPercent: true));
    }

    [Fact]
    public void ComputedTargetMustContainAtLeastOnePixel()
    {
        using var original = CreateBitmap(10, 10);
        Assert.Throws<ArgumentOutOfRangeException>(() => ImageService.DownsampleImage(original, 0.5f));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ImageService.DownsampleImage(original, 1f, isPercent: true));
    }

    private static SKBitmap CreateBitmap(int width, int height)
        => new(new SKImageInfo(width, height));
}
