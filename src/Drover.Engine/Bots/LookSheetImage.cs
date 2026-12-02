namespace Drover.Engine.Bots;

/// <summary>A bot's animation sheet checked and written again as one PNG at its own size.</summary>
internal static class SheetImage
{
    #region Private Fields

    private const int MaxDimension = 32_768;

    private const long MaxPixels = 32_000_000;

    private static readonly SKSamplingOptions sampling = new(SKCubicResampler.Mitchell);

    #endregion

    #region Public Methods

    public static SheetImageResult Clean(ReadOnlyMemory<byte> source, int maxBytes)
    {
        if (source.Length > maxBytes)
        {
            return SheetImageResult.Refuse(FileWords.TooLarge(source.Length, maxBytes));
        }

        using var data = SKData.CreateCopy(source.Span);
        using var codec = SKCodec.Create(data);
        if (codec is null
            || codec.EncodedFormat is not
                (SKEncodedImageFormat.Png
                or SKEncodedImageFormat.Jpeg
                or SKEncodedImageFormat.Webp)
            || codec.FrameCount > 1
            || codec.Info.Width <= 0
            || codec.Info.Height <= 0
            || codec.Info.Width > MaxDimension
            || codec.Info.Height > MaxDimension
            || (long)codec.Info.Width * codec.Info.Height > MaxPixels)
        {
            return SheetImageResult.Refuse("Choose a PNG, JPEG, or WebP picture that can be read.");
        }

        using var bitmap = SKBitmap.Decode(codec);
        if (bitmap is null)
        {
            return SheetImageResult.Refuse("The picture could not be read.");
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        var bytes = encoded?.ToArray();
        if (bytes is null)
        {
            return SheetImageResult.Refuse("The picture could not be made ready.");
        }

        return bytes.Length > maxBytes
            ? SheetImageResult.Refuse(FileWords.TooLarge(bytes.Length, maxBytes))
            : SheetImageResult.Keep(bytes, bitmap.Width, bitmap.Height);
    }

    #endregion
}

/// <summary>A sheet picture and its size, or the sentence saying why it cannot be kept.</summary>
internal sealed record SheetImageResult(byte[]? Bytes, int Width = 0, int Height = 0, string? Refusal = null)
{
    #region Public Methods

    public static SheetImageResult Keep(byte[] bytes, int width, int height) => new(bytes, width, height);

    public static SheetImageResult Refuse(string sentence) => new(null, Refusal: sentence);

    #endregion
}

/// <summary>One frame of an animated look, squared and bounded, with a uniform background taken out where it can be.</summary>
internal static class AnimatedFrameImage
{
    #region Private Fields

    private const int MaxDimension = 32_768;

    private const long MaxPixels = 32_000_000;

    private static readonly SKSamplingOptions sampling = new(SKCubicResampler.Mitchell);

    #endregion

    #region Public Methods

    public static AnimatedFrameResult Clean(ReadOnlyMemory<byte> source, int maxBytes, int edge)
    {
        if (source.Length > maxBytes)
        {
            return AnimatedFrameResult.Refuse(FileWords.TooLarge(source.Length, maxBytes));
        }

        using var data = SKData.CreateCopy(source.Span);
        using var codec = SKCodec.Create(data);
        if (codec is null
            || codec.EncodedFormat is not
                (SKEncodedImageFormat.Png
                or SKEncodedImageFormat.Jpeg
                or SKEncodedImageFormat.Webp)
            || codec.FrameCount > 1
            || codec.Info.Width <= 0
            || codec.Info.Height <= 0
            || codec.Info.Width > MaxDimension
            || codec.Info.Height > MaxDimension
            || (long)codec.Info.Width * codec.Info.Height > MaxPixels)
        {
            return AnimatedFrameResult.Refuse("The frame could not be read.");
        }

        using var sourceBitmap = SKBitmap.Decode(codec);
        if (sourceBitmap is null)
        {
            return AnimatedFrameResult.Refuse("The picture could not be read.");
        }

        var square = Math.Min(sourceBitmap.Width, sourceBitmap.Height);
        var size = Math.Max(1, Math.Min(square, edge));
        using var bitmap = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            var sourceRect = new SKRect(
                (sourceBitmap.Width - square) / 2f,
                (sourceBitmap.Height - square) / 2f,
                (sourceBitmap.Width + square) / 2f,
                (sourceBitmap.Height + square) / 2f);
            canvas.Clear(SKColors.Transparent);
            canvas.DrawBitmap(sourceBitmap, sourceRect, new SKRect(0, 0, size, size), sampling);
            canvas.Flush();
        }

        var keptBackground = CornerBackground.RemoveUniformBackground(bitmap);
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        var bytes = encoded?.ToArray();
        if (bytes is null)
        {
            return AnimatedFrameResult.Refuse("The frame could not be made ready.");
        }

        return bytes.Length > maxBytes
            ? AnimatedFrameResult.Refuse(FileWords.TooLarge(bytes.Length, maxBytes))
            : AnimatedFrameResult.Keep(bytes, size, keptBackground);
    }

    #endregion
}

/// <summary>A frame and whether its background was kept because the corners did not agree.</summary>
internal sealed record AnimatedFrameResult(
    byte[]? Bytes,
    int Edge = 0,
    bool KeptBackground = false,
    string? Refusal = null)
{
    #region Public Methods

    public static AnimatedFrameResult Keep(byte[] bytes, int edge, bool keptBackground) =>
        new(bytes, edge, keptBackground);

    public static AnimatedFrameResult Refuse(string sentence) => new(null, Refusal: sentence);

    #endregion
}

/// <summary>
/// Takes a uniform background colour out of a frame. The colour is sampled from the four corners: it is removed
/// only when all four are opaque and agree, within a small step for a drawn edge. When they disagree the frame is
/// kept opaque and the preview says it has a background.
/// </summary>
internal static class CornerBackground
{
    #region Private Fields

    private const int Tolerance = 8;

    #endregion

    #region Public Methods

    /// <summary>True when the frame was kept opaque because its corners do not agree.</summary>
    public static bool RemoveUniformBackground(SKBitmap bitmap)
    {
        if (bitmap.Width < 2 || bitmap.Height < 2)
        {
            return false;
        }

        SKColor[] corners =
        [
            bitmap.GetPixel(0, 0),
            bitmap.GetPixel(bitmap.Width - 1, 0),
            bitmap.GetPixel(0, bitmap.Height - 1),
            bitmap.GetPixel(bitmap.Width - 1, bitmap.Height - 1),
        ];

        if (corners.Any(corner => corner.Alpha < 255))
        {
            return false;
        }

        if (!corners.All(corner => Agree(corner, corners[0])))
        {
            return true;
        }

        if (corners[0].Alpha == 0)
        {
            return false;
        }

        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                if (Agree(bitmap.GetPixel(x, y), corners[0]))
                {
                    bitmap.SetPixel(x, y, SKColors.Transparent);
                }
            }
        }

        return false;
    }

    #endregion

    #region Private Methods

    private static bool Agree(SKColor left, SKColor right) =>
        Math.Abs(left.Red - right.Red) <= Tolerance
        && Math.Abs(left.Green - right.Green) <= Tolerance
        && Math.Abs(left.Blue - right.Blue) <= Tolerance;

    #endregion
}

/// <summary>Places every state's frames in one grid and describes where each one lies.</summary>
internal static class SheetComposer
{
    #region Private Fields

    private const int MaxDimension = 32_768;

    private static readonly SKSamplingOptions sampling = new(SKCubicResampler.Mitchell);

    #endregion

    #region Public Methods

    public static SheetComposition? Compose(
        IReadOnlyList<AnimatedStateFrames> states,
        int edge,
        int maxBytes)
    {
        var total = states.Sum(state => state.Frames.Count);
        if (total == 0)
        {
            return null;
        }

        var columns = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(total)));
        var rows = (int)Math.Ceiling(total / (double)columns);
        var width = columns * edge;
        var height = rows * edge;
        if (width > MaxDimension || height > MaxDimension)
        {
            return null;
        }

        using var sheet = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(sheet))
        {
            canvas.Clear(SKColors.Transparent);
            Dictionary<string, IReadOnlyList<SpriteFrame>> described = [];
            var index = 0;

            foreach (var state in states)
            {
                List<SpriteFrame> frames = [];
                foreach (var bytes in state.Frames)
                {
                    using var frame = SKBitmap.Decode(bytes);
                    if (frame is null)
                    {
                        return null;
                    }

                    var column = index % columns;
                    var row = index / columns;
                    canvas.DrawBitmap(
                        frame,
                        new SKRect(column * edge, row * edge, (column + 1) * edge, (row + 1) * edge),
                        sampling);
                    frames.Add(new SpriteFrame(index, state.Milliseconds));
                    index++;
                }

                described[state.State] = frames;
            }

            canvas.Flush();
            using var image = SKImage.FromBitmap(sheet);
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            var composed = encoded?.ToArray();
            if (composed is null || composed.Length > maxBytes)
            {
                return null;
            }

            return new SheetComposition(
                composed,
                width,
                height,
                new SpriteSheet
                {
                    FrameWidth = edge,
                    FrameHeight = edge,
                    States = described,
                });
        }
    }

    #endregion
}

/// <summary>One state's frames and how long each shows, before they are laid in a sheet.</summary>
internal sealed record AnimatedStateFrames(string State, IReadOnlyList<byte[]> Frames, int Milliseconds);

/// <summary>The written sheet, its size, and the description that says where each state's frames lie.</summary>
internal sealed record SheetComposition(byte[] Bytes, int Width, int Height, SpriteSheet Sheet);
