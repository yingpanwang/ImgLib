namespace ImgLib.Internal;

/// <summary>
/// 表示一次图像处理结果的所有权；借用实例绝不由此包装释放，新实例至多由此包装释放一次。
/// </summary>
internal sealed class BitmapOwnership<T> : IDisposable where T : class, IDisposable
{
    private int _disposed;

    private BitmapOwnership(T bitmap, bool ownsInstance)
    {
        Bitmap = bitmap ?? throw new ArgumentNullException(nameof(bitmap));
        OwnsInstance = ownsInstance;
    }

    internal T Bitmap { get; }
    internal bool OwnsInstance { get; }

    internal static BitmapOwnership<T> Borrowed(T bitmap) => new(bitmap, ownsInstance: false);
    internal static BitmapOwnership<T> Owned(T bitmap) => new(bitmap, ownsInstance: true);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0 || !OwnsInstance)
            return;

        Bitmap.Dispose();
    }
}
