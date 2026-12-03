namespace Drover.Native.Controls;

/// <summary>A decoded picture: its size and its pixels, four bytes each, blue first, with alpha already applied.</summary>
internal sealed record DecodedPicture(int Width, int Height, byte[] Pixels);

/// <summary>
/// Reads a bot's picture or sheet into pixels with SkiaSharp. It touches nothing of the window, so it runs on a
/// worker thread, and the control then makes its bitmap from the pixels on the interface's thread.
/// </summary>
internal static class PictureDecoder
{
    #region Constants

    private const int BytesPerPixel = 4;

    #endregion

    #region Public Methods

    /// <summary>
    /// The picture's pixels, or null when it is not a still PNG, JPEG or WebP, holds more than
    /// <paramref name="maxPixels"/> pixels, or cannot be read. The size is read before any pixel is made.
    /// </summary>
    public static DecodedPicture? Decode(byte[] bytes, long maxPixels, CancellationToken cancellationToken)
    {
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec is null
            || codec.EncodedFormat is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Webp)
            || codec.FrameCount > 1
            || codec.Info.Width <= 0
            || codec.Info.Height <= 0
            || (long)codec.Info.Width * codec.Info.Height > maxPixels)
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var format = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var pixels = new SKBitmap(format);
        var destination = pixels.GetPixels();
        if (destination == IntPtr.Zero || codec.GetPixels(format, destination) is not SKCodecResult.Success)
        {
            return null;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var copy = pixels.GetPixelSpan().ToArray();
        return copy.Length == format.Width * format.Height * BytesPerPixel
            ? new DecodedPicture(format.Width, format.Height, copy)
            : null;
    }

    #endregion
}
