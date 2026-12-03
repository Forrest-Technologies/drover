namespace Drover.Engine.Bots;

/// <summary>
/// Draws every state's frames from one cut-out and lays them in one PNG with alpha. The frames are numbered in the
/// order of <see cref="BotLookStates.All"/>, ten to a row, row after row. The edge is the largest of 256, 192, 160 and
/// 128 pixels that the deployment's frame edge allows and that gives a file within the file size limit. A frame that
/// is the same picture as one already written is written once and described each time it is used.
/// </summary>
internal static class SheetComposer
{
    #region Private Fields

    private static readonly int[] edges = [256, 192, 160, 128];

    private static readonly SKSamplingOptions copy = new(SKFilterMode.Nearest);

    #endregion

    #region Constants

    public const int Columns = 10;

    public const int PreviewEdge = 128;

    private const int SmallestEdge = 16;

    #endregion

    #region Public Methods

    /// <summary>The edges to try, largest first, none above the deployment's frame edge.</summary>
    public static IReadOnlyList<int> EdgesWithin(int maxEdge)
    {
        List<int> allowed = [.. edges.Where(edge => edge <= maxEdge)];
        return allowed.Count > 0 ? allowed : [Math.Max(SmallestEdge, maxEdge)];
    }

    /// <summary>The share of the frame's height the head fills, the same for every state of one cut-out.</summary>
    public static double HeadFor(PictureCut cut) => LookPuppet.FitHead(cut, LookMotions.Envelope());

    /// <summary>The number of frames a state is drawn with: its own, cut down to what the deployment allows.</summary>
    public static int FrameCount(string state, int maxFramesPerState) =>
        Math.Min(LookMotions.For(state).Frames, maxFramesPerState);

    /// <summary>One state's frames, each a PNG, for the preview.</summary>
    public static IReadOnlyList<byte[]> RenderState(PictureCut cut, string state, int count, int edge)
    {
        var head = HeadFor(cut);
        List<byte[]> frames = [];
        foreach (var pose in LookMotions.For(state).Sample(count))
        {
            using var frame = LookPuppet.Render(cut, pose, edge, head);
            frames.Add(Encode(frame));
        }

        return frames;
    }

    /// <summary>
    /// The sheet of the given states, or null when no edge allowed gives a file within <paramref name="maxBytes"/>.
    /// </summary>
    public static SheetComposition? Compose(
        PictureCut cut,
        IReadOnlyList<string> states,
        int maxEdge,
        int maxFramesPerState,
        int maxBytes)
    {
        var head = HeadFor(cut);
        foreach (var edge in EdgesWithin(maxEdge))
        {
            var composed = ComposeAt(cut, states, edge, maxFramesPerState, head);
            if (composed is not null && composed.Bytes.Length <= maxBytes)
            {
                return composed;
            }
        }

        return null;
    }

    #endregion

    #region Laying Out

    private static SheetComposition? ComposeAt(
        PictureCut cut,
        IReadOnlyList<string> states,
        int edge,
        int maxFramesPerState,
        double head)
    {
        List<SKBitmap> written = [];
        try
        {
            var described = DrawStates(cut, states, edge, maxFramesPerState, head, written);
            if (written.Count == 0)
            {
                return null;
            }

            var columns = Math.Min(Columns, written.Count);
            var rows = (int)Math.Ceiling(written.Count / (double)columns);
            using var sheet = new SKBitmap(
                new SKImageInfo(columns * edge, rows * edge, SKColorType.Bgra8888, SKAlphaType.Premul));
            using (var canvas = new SKCanvas(sheet))
            {
                canvas.Clear(SKColors.Transparent);
                for (var index = 0; index < written.Count; index++)
                {
                    var left = (index % columns) * edge;
                    var top = (index / columns) * edge;
                    canvas.DrawBitmap(written[index], new SKRect(left, top, left + edge, top + edge), copy);
                }

                canvas.Flush();
            }

            return new SheetComposition(
                Encode(sheet),
                sheet.Width,
                sheet.Height,
                new SpriteSheet
                {
                    FrameWidth = edge,
                    FrameHeight = edge,
                    States = described,
                });
        }
        finally
        {
            foreach (var frame in written)
            {
                frame.Dispose();
            }
        }
    }

    private static Dictionary<string, IReadOnlyList<SpriteFrame>> DrawStates(
        PictureCut cut,
        IReadOnlyList<string> states,
        int edge,
        int maxFramesPerState,
        double head,
        List<SKBitmap> written)
    {
        Dictionary<string, int> placed = [];
        Dictionary<string, IReadOnlyList<SpriteFrame>> described = [];
        foreach (var state in BotLookStates.All.Where(states.Contains))
        {
            var motion = LookMotions.For(state);
            List<SpriteFrame> frames = [];
            foreach (var pose in motion.Sample(FrameCount(state, maxFramesPerState)))
            {
                var frame = LookPuppet.Render(cut, pose, edge, head);
                var key = Convert.ToHexString(SHA256.HashData(frame.GetPixelSpan()));
                if (placed.TryGetValue(key, out var index))
                {
                    frame.Dispose();
                }
                else
                {
                    index = written.Count;
                    placed[key] = index;
                    written.Add(frame);
                }

                frames.Add(new SpriteFrame(index, motion.Milliseconds));
            }

            described[state] = frames;
        }

        return described;
    }

    private static byte[] Encode(SKBitmap bitmap)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded.ToArray();
    }

    #endregion
}

/// <summary>The written sheet, its size, and the description that says where each state's frames lie.</summary>
internal sealed record SheetComposition(byte[] Bytes, int Width, int Height, SpriteSheet Sheet);
