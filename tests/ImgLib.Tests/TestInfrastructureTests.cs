using ImgLib.Tests.TestDoubles;
using ImgLib.Tests.TestUtilities;

namespace ImgLib.Tests;

public sealed class TestInfrastructureTests
{
    [Fact]
    public async Task AsyncGateReleasesAndPropagatesCompletion()
    {
        var gate = new AsyncGate();
        Task waiter = gate.WaitAsync();

        Assert.False(waiter.IsCompleted);
        Assert.True(gate.Release());
        await waiter;
        Assert.True(gate.IsCompleted);
    }

    [Fact]
    public async Task AsyncGatePropagatesOriginalFailure()
    {
        var gate = new AsyncGate();
        var expected = new InvalidOperationException("可控替身失败");
        Assert.True(gate.Fail(expected));

        InvalidOperationException actual = await Assert.ThrowsAsync<InvalidOperationException>(
            () => gate.WaitAsync());
        Assert.Same(expected, actual);
    }

    [Fact]
    public async Task AsyncGateWithoutReleaseFailsAtTimeoutBoundary()
    {
        var gate = new AsyncGate();
        await Assert.ThrowsAsync<TimeoutException>(
            () => gate.WaitAsync(TimeSpan.FromMilliseconds(25)));
    }

    [Fact]
    public void TrackedDisposableCountsExactlyOneEffectiveRelease()
    {
        var resource = new TrackedDisposable();
        Assert.Equal(0, resource.DisposeCount);

        resource.Dispose();
        resource.Dispose();

        Assert.Equal(1, resource.DisposeCount);
        Assert.True(resource.IsDisposed);
    }

    [Fact]
    public void TemporaryDirectoryOwnsAndCleansOnlyItsRoot()
    {
        string root;
        using (var temporary = new TemporaryDirectory())
        {
            root = temporary.RootPath;
            File.WriteAllText(temporary.GetFilePath("owned.txt"), "deterministic");
            Assert.True(Directory.Exists(root));
        }

        Assert.False(Directory.Exists(root));
    }
}
