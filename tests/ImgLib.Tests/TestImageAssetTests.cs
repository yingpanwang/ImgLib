using ImgLib.Tests.TestUtilities;
using SkiaSharp;

namespace ImgLib.Tests;

public sealed class TestImageAssetTests
{
    [Fact]
    public void GeneratedJpegAndPngHaveDeterministicDimensions()
    {
        using var temporary = new TemporaryDirectory();
        string[] paths =
        [
            TestImageAssetGenerator.CreateJpeg(temporary.GetFilePath("valid.jpg")),
            TestImageAssetGenerator.CreatePng(temporary.GetFilePath("valid.png")),
            TestImageAssetGenerator.CreateTransparentPng(temporary.GetFilePath("transparent.png"))
        ];

        foreach (string path in paths)
        {
            using SKBitmap? decoded = SKBitmap.Decode(path);
            Assert.NotNull(decoded);
            Assert.Equal(12, decoded.Width);
            Assert.Equal(10, decoded.Height);
        }
    }

    [Fact]
    public void GeneratedTransparentPngActuallyContainsTransparentPixels()
    {
        using var temporary = new TemporaryDirectory();
        string path = TestImageAssetGenerator.CreateTransparentPng(temporary.GetFilePath("alpha.png"));

        using SKBitmap? decoded = SKBitmap.Decode(path);
        Assert.NotNull(decoded);
        Assert.Equal(0, decoded.GetPixel(0, 0).Alpha);
        Assert.Equal(255, decoded.GetPixel(2, 2).Alpha);
    }

    [Fact]
    public void CorruptAndTruncatedSamplesReallyFailWholeImageDecode()
    {
        using var temporary = new TemporaryDirectory();
        string corrupt = TestImageAssetGenerator.CreateCorruptImage(temporary.GetFilePath("corrupt.png"));
        string truncated = TestImageAssetGenerator.CreateTruncatedPng(temporary.GetFilePath("truncated.png"));

        Assert.False(CanDecode(corrupt), "随机损坏内容不应被当成有效图片。");
        Assert.False(CanDecode(truncated), "截断 PNG 不应被当成完整图片。");
    }

    private static bool CanDecode(string path)
    {
        try
        {
            using SKBitmap? decoded = SKBitmap.Decode(path);
            return decoded is not null;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // 解码器可选择返回 null 或抛出格式异常；两种结果都代表样本确实不可用。
            return false;
        }
    }
}
