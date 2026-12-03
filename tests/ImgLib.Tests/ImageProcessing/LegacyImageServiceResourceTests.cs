using ImgLib.Models;
using ImgLib.Tests.TestUtilities;

namespace ImgLib.Tests.ImageProcessing;

public sealed class LegacyImageServiceResourceTests
{
    [Fact]
    public void NormalZeroBlurAndDisabledDownsamplingAreStableForFiftyRuns()
    {
        byte[] jpeg = CreateJpegBytes();
        ImageGenerateOption options = CreateOptions();
        options.EnablePreviewDownsampling = false;

        for (int i = 0; i < 50; i++)
        {
            var input = new TrackedMemoryStream(jpeg);
            var output = new TrackedMemoryStream();
            using (input)
            using (output)
            {
                ImageService.GenerateWithOptions(input, output, options, isPreview: true);

                Assert.True(output.Length > 0);
                Assert.Equal(0, input.DisposeCount);
                Assert.Equal(0, output.DisposeCount);
            }

            Assert.Equal(1, input.DisposeCount);
            Assert.Equal(1, output.DisposeCount);
        }
    }

    [Fact]
    public void DecodeFailureReleasesOwnedResourcesForFiftyRunsWithoutClosingStreams()
    {
        byte[] corrupt = [0, 1, 2, 3, 4, 5, 6, 7];
        ImageGenerateOption options = CreateOptions();

        for (int i = 0; i < 50; i++)
        {
            var input = new TrackedMemoryStream(corrupt);
            var output = new TrackedMemoryStream();
            using (input)
            using (output)
            {
                Assert.Throws<InvalidOperationException>(() =>
                    ImageService.GenerateWithOptions(input, output, options));
                Assert.Equal(0, input.DisposeCount);
                Assert.Equal(0, output.DisposeCount);
            }

            Assert.Equal(1, input.DisposeCount);
            Assert.Equal(1, output.DisposeCount);
        }
    }

    [Fact]
    public void RenderingFailureAfterSurfaceCreationIsSafeForFiftyRuns()
    {
        byte[] jpeg = CreateJpegBytes();
        ImageGenerateOption options = CreateOptions();

        for (int i = 0; i < 50; i++)
        {
            var input = new TrackedMemoryStream(jpeg);
            var output = new TrackedMemoryStream();
            using (input)
            using (output)
            {
                Assert.Throws<InvalidOperationException>(() =>
                    ImageService.GenerateWithOptions(input, output, options, new ThrowingExifInfo()));
                Assert.Equal(0, input.DisposeCount);
                Assert.Equal(0, output.DisposeCount);
            }

            Assert.Equal(1, input.DisposeCount);
            Assert.Equal(1, output.DisposeCount);
        }
    }

    [Fact]
    public void OutputFailureAndEarlyValidationFailureRemainSafeForFiftyRunsEach()
    {
        byte[] jpeg = CreateJpegBytes();
        ImageGenerateOption options = CreateOptions();

        for (int i = 0; i < 50; i++)
        {
            using var input = new TrackedMemoryStream(jpeg);
            using var output = new FailingWriteStream();
            Assert.Throws<IOException>(() => ImageService.GenerateWithOptions(input, output, options));
            Assert.Equal(0, input.DisposeCount);
            Assert.Equal(0, output.DisposeCount);
        }

        var invalidOptions = CreateOptions();
        invalidOptions.BlurSigma = float.NaN;
        for (int i = 0; i < 50; i++)
        {
            using var input = new TrackedMemoryStream(jpeg);
            using var output = new TrackedMemoryStream();
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                ImageService.GenerateWithOptions(input, output, invalidOptions));
            Assert.Equal(0, input.DisposeCount);
            Assert.Equal(0, output.DisposeCount);
        }
    }

    private static ImageGenerateOption CreateOptions()
    {
        var options = new ImageGenerateOption(0.7f, blurSigma: 0f, shadowSigma: 0f);
        options.WatermarkTexts.Add(new WatermarkTextItem
        {
            Template = "{Model} 水印文本用于覆盖测量、重测和最终字体释放路径",
            ColorHex = "#GG0000",
            AutoFitFont = true,
            ShowBorder = true,
        });
        return options;
    }

    private static byte[] CreateJpegBytes()
    {
        using var temp = new TemporaryDirectory();
        return File.ReadAllBytes(TestImageAssetGenerator.CreateJpeg(temp.GetFilePath("legacy.jpg")));
    }

    private sealed record ThrowingExifInfo : ExifInfo
    {
        internal ThrowingExifInfo() : base("unused-rendering-failure.jpg") { }

        public override IReadOnlyDictionary<string, string?> GetTemplateReplacements()
            => throw new InvalidOperationException("注入模板渲染失败。");
    }

    private sealed class TrackedMemoryStream : MemoryStream
    {
        private int _disposeCount;

        internal TrackedMemoryStream() { }
        internal TrackedMemoryStream(byte[] content) : base(content, writable: false) { }
        internal int DisposeCount => _disposeCount;

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                Interlocked.Increment(ref _disposeCount);
            base.Dispose(disposing);
        }
    }

    private sealed class FailingWriteStream : Stream
    {
        private int _disposeCount;
        internal int DisposeCount => _disposeCount;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => 0;
        public override long Position { get; set; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count)
            => throw new IOException("注入输出写入失败。");

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                Interlocked.Increment(ref _disposeCount);
            base.Dispose(disposing);
        }
    }
}
