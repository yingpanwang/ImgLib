using ImgLib.Models;
using ImgLib.Tests.TestUtilities;

namespace ImgLib.Tests.Models;

public sealed class ExifInfoStreamLifetimeTests
{
    [Fact]
    public void CommonAndNikonMetadataRemainReadableAfterSourceStreamIsDisposed()
    {
        using var temp = new TemporaryDirectory();
        byte[] jpeg = File.ReadAllBytes(TestImageAssetGenerator.CreateJpeg(temp.GetFilePath("sample.jpg")));

        string? expectedCommon;
        string? expectedModel;
        using (var source = new MemoryStream(jpeg, writable: false))
        {
            var exif = new ExifInfo(source);
            expectedCommon = exif.Make;
            expectedModel = exif.Model;
        }

        var genericSource = new MemoryStream(jpeg, writable: false);
        var genericAfterDispose = new ExifInfo(genericSource);
        genericSource.Dispose();
        var nikonSource = new MemoryStream(jpeg, writable: false);
        var nikonAfterDispose = new NikonExifInfo(nikonSource);
        nikonSource.Dispose();

        // 两个对象都只持有私有字节，下面的读取发生在源流已经释放之后。
        Assert.Equal(expectedCommon, genericAfterDispose.Make);
        Assert.Equal(expectedModel, genericAfterDispose.Model);
        Assert.Equal(expectedCommon, nikonAfterDispose.Make);
        Assert.Equal(expectedModel, nikonAfterDispose.Model);
    }

    [Fact]
    public void ConstructorRestoresSeekablePositionAndDoesNotCloseCallerStream()
    {
        using var temp = new TemporaryDirectory();
        byte[] jpeg = File.ReadAllBytes(TestImageAssetGenerator.CreateJpeg(temp.GetFilePath("position.jpg")));
        using var source = new MemoryStream(jpeg, writable: false);

        _ = new ExifInfo(source);

        Assert.True(source.CanRead);
        Assert.Equal(0, source.Position);
    }

    [Fact]
    public void NonSeekableSourceIsCopiedFromCurrentPositionAndMayBeDisposed()
    {
        using var temp = new TemporaryDirectory();
        byte[] jpeg = File.ReadAllBytes(TestImageAssetGenerator.CreateJpeg(temp.GetFilePath("non-seekable.jpg")));
        string? expected;
        using (var reference = new MemoryStream(jpeg, writable: false))
            expected = new ExifInfo(reference).Model;

        var source = new NonSeekableReadStream(jpeg);
        var exif = new ExifInfo(source);
        source.Dispose();

        Assert.Equal(expected, exif.Model);
    }

    [Fact]
    public void NullUnreadableAndEmptySourcesHaveClearParameterErrors()
    {
        Assert.Throws<ArgumentNullException>(() => new ExifInfo((Stream)null!));

        using var unreadable = new MemoryStream();
        unreadable.Dispose();
        Assert.Throws<ArgumentException>(() => new ExifInfo(unreadable));

        using var empty = new MemoryStream();
        Assert.Throws<ArgumentException>(() => new ExifInfo(empty));
    }

    [Fact]
    public void PathConstructorStillDefersFileAccess()
    {
        using var temp = new TemporaryDirectory();
        string missingPath = temp.GetFilePath("not-created.jpg");
        var exif = new ExifInfo(missingPath);

        Assert.ThrowsAny<Exception>(() => _ = exif.Make);
    }

    private sealed class NonSeekableReadStream : Stream
    {
        private readonly MemoryStream _inner;

        internal NonSeekableReadStream(byte[] content)
            => _inner = new MemoryStream(content, writable: false);

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
            => _inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
