using ImgLib.Internal;
using ImgLib.Tests.TestDoubles;

namespace ImgLib.Tests.Internal;

public sealed class BitmapOwnershipTests
{
    [Fact]
    public void BorrowedInstanceIsNeverDisposedByTheReceiver()
    {
        var original = new TrackedDisposable();
        using (var ownership = BitmapOwnership<TrackedDisposable>.Borrowed(original))
        {
            Assert.Same(original, ownership.Bitmap);
            Assert.False(ownership.OwnsInstance);
        }

        Assert.Equal(0, original.DisposeCount);
    }

    [Fact]
    public void OwnedInstanceIsDisposedExactlyOnceEvenWhenScopeIsRepeated()
    {
        var created = new TrackedDisposable();
        var ownership = BitmapOwnership<TrackedDisposable>.Owned(created);
        Assert.True(ownership.OwnsInstance);

        ownership.Dispose();
        ownership.Dispose();

        Assert.Equal(1, created.DisposeCount);
    }
}
