namespace Drover.Native.Controls;

/// <summary>
/// The pictures bot avatars draw, read once and shared. A picture's address names the placeholder host, and only the
/// app's client turns that into the server with the person's sign-in, so a picture is read through it and never handed
/// to the image control as an address. Each address is read and decoded once however many avatars draw it, and a read
/// already under way is shared. The bytes are read with a size bound, decoded on a worker thread within a pixel
/// bound, and made into a bitmap on the interface's thread. A picture that cannot be read is not kept, so its
/// avatar shows its fallback and a later try reads it again. The pictures kept are bounded in number and in pixels
/// and the least recently used go first (an avatar that already holds one keeps drawing it).
/// </summary>
/// <remarks>Every member runs on the interface's thread, which is where an avatar asks.</remarks>
internal static class AvatarPictures
{
    #region Private Fields

    private const long MaxBytes = 32L * 1024 * 1024;

    private const long MaxPixelsEach = 16_000_000;

    private const long MaxPixelsTotal = 24_000_000;

    private const int MaxEntries = 48;

    private const int ReadSlots = 3;

    private static readonly TimeSpan readTimeout = TimeSpan.FromSeconds(30);

    private static readonly PictureLedger ledger = new(MaxPixelsEach, MaxPixelsTotal, MaxEntries);

    private static readonly Dictionary<string, Task<Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap?>> reads =
        [with(StringComparer.Ordinal)];

    private static readonly SemaphoreSlim slots = new(ReadSlots, ReadSlots);

    #endregion

    #region Public Methods

    /// <summary>The picture at the address, or null when it cannot be read, is too large, or is not a picture.</summary>
    public static Task<Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap?> Get(string address)
    {
        if (reads.TryGetValue(address, out var known))
        {
            ledger.Touch(address);
            return known;
        }

        // The read is entered before it is started, so a failure that comes back at once finds it to forget.
        var started = new TaskCompletionSource<Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap?>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        reads[address] = started.Task;
        _ = Finish(address, started);
        return started.Task;
    }

    #endregion

    #region Private Methods

    private static async Task Finish(
        string address,
        TaskCompletionSource<Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap?> started)
    {
        var bitmap = await Read(address);
        Settle(address, bitmap);
        started.SetResult(bitmap);
    }

    private static async Task<Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap?> Read(string address)
    {
        Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap? bitmap = null;
        try
        {
            await slots.WaitAsync();
            try
            {
                var api = ((App)Application.Current).Services.GetRequiredService<DroverApi>();
                using var timeout = new CancellationTokenSource(readTimeout);
                var bytes = await api.ReadPictureBytes(address, MaxBytes, timeout.Token);

                // Decoding is the slow part, so it leaves the interface's thread. The bitmap is made back on it.
                var decoded = await Task.Run(() => PictureDecoder.Decode(bytes, MaxPixelsEach, timeout.Token), timeout.Token);
                bitmap = decoded is { } pixels ? Draw(pixels) : null;
            }
            finally
            {
                slots.Release();
            }
        }
        catch (Exception exception) when (Failures.IsReportable(exception)
            || exception is ArgumentException or IOException or InvalidOperationException or OperationCanceledException)
        {
            Log.For<AvatarPicturesLog>().LogWarning(exception, "A bot picture could not be read");
            bitmap = null;
        }

        return bitmap;
    }

    private static Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap Draw(DecodedPicture picture)
    {
        var bitmap = new Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap(picture.Width, picture.Height);
        using var stream = bitmap.PixelBuffer.AsStream();
        stream.Write(picture.Pixels);
        bitmap.Invalidate();
        return bitmap;
    }

    // A picture that was read is kept within the bounds. One that was not is forgotten, so it is read again when asked
    // for again, and its avatar meanwhile shows its fallback.
    private static void Settle(string address, Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap? bitmap)
    {
        if (bitmap is null || !ledger.Allows((long)bitmap.PixelWidth * bitmap.PixelHeight))
        {
            ledger.Drop(address);
            reads.Remove(address);
            return;
        }

        foreach (var dropped in ledger.Keep(address, (long)bitmap.PixelWidth * bitmap.PixelHeight))
        {
            reads.Remove(dropped);
        }
    }

    #endregion

    #region Nested Types

    private sealed class AvatarPicturesLog;

    #endregion
}
