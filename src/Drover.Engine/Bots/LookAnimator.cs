namespace Drover.Engine.Bots;

/// <summary>
/// One frame of a state: a pose, how long it shows, and how the character is moved in it. Offsets are shares of the
/// frame's edge, so a look moves the same at every size. Y grows downward.
/// </summary>
internal readonly record struct LookMove(
    LookPose Pose,
    int Milliseconds,
    float X = 0,
    float Y = 0,
    float Turn = 0,
    float Zoom = 1);

/// <summary>The written sheet, its description, and the still picture that is the sheet's resting frame.</summary>
internal sealed record LookAnimation(byte[] Sheet, int Width, int Height, SpriteSheet Description, byte[] Still, int Edge);

/// <summary>
/// Builds every state of an animated look from one set of poses. Each state is a short loop of a few poses, each
/// moved a little, so the look comes alive without asking a model for one picture per frame, which is where a
/// character stops looking like itself. A frame two states share is drawn once in the sheet.
/// </summary>
internal static class LookAnimator
{
    #region Private Fields

    private static readonly SKSamplingOptions sampling = new(SKCubicResampler.Mitchell);

    #endregion

    #region Constants

    // A head and shoulders is cut flat at the bottom. Setting it a little low keeps that cut out of sight when the
    // character lifts or turns.
    private const float BustDrop = 0.045f;

    // A picture that kept its background fills its square, so it is drawn a little large and moves inside the slack.
    private const float OpaqueZoom = 1.06f;

    private const float TurnAsSlide = 0.006f;

    private const int MaxDimension = 16_384;

    #endregion

    #region Public Methods

    /// <summary>The frames of a state, in the order they play.</summary>
    public static IReadOnlyList<LookMove> Moves(string state) => state switch
    {
        BotLookStates.Thinking =>
        [
            new(LookPose.Think, 520),
            new(LookPose.Think, 520, Y: -0.008f, Turn: 1.5f),
            new(LookPose.Think, 520),
            new(LookPose.Think, 520, Turn: -1.5f),
        ],
        BotLookStates.Writing =>
        [
            new(LookPose.Focus, 240, X: -0.012f),
            new(LookPose.Focus, 240),
            new(LookPose.Focus, 240, X: 0.012f),
            new(LookPose.Focus, 240),
        ],
        BotLookStates.Tool =>
        [
            new(LookPose.Focus, 170, Turn: 2.5f),
            new(LookPose.Focus, 170),
            new(LookPose.Focus, 170, Turn: -2.5f),
            new(LookPose.Focus, 170),
        ],
        BotLookStates.Waiting =>
        [
            new(LookPose.Neutral, 1300),
            new(LookPose.Blink, 140),
            new(LookPose.Neutral, 1300, Zoom: 1.015f),
            new(LookPose.Curious, 700, Turn: 2),
        ],
        BotLookStates.Idle =>
        [
            new(LookPose.Neutral, 700),
            new(LookPose.Sleepy, 1100),
            new(LookPose.Sleepy, 1400, Y: 0.02f, Turn: 2),
        ],
        BotLookStates.Failed =>
        [
            new(LookPose.Neutral, 280),
            new(LookPose.Sad, 600, Y: 0.02f),
            new(LookPose.Sad, 900, Y: 0.035f, Turn: -2.5f),
        ],
        BotLookStates.Talking =>
        [
            new(LookPose.Neutral, 120),
            new(LookPose.Talk, 140, Y: -0.01f),
            new(LookPose.Neutral, 100),
            new(LookPose.Talk, 150, Zoom: 1.02f),
        ],
        BotLookStates.Yes =>
        [
            new(LookPose.Neutral, 110),
            new(LookPose.Neutral, 140, Y: 0.035f),
            new(LookPose.Neutral, 110),
            new(LookPose.Neutral, 140, Y: 0.035f),
        ],
        BotLookStates.No =>
        [
            new(LookPose.Neutral, 140, X: -0.03f, Turn: -2),
            new(LookPose.Neutral, 100),
            new(LookPose.Neutral, 140, X: 0.03f, Turn: 2),
            new(LookPose.Neutral, 100),
        ],
        BotLookStates.Excited =>
        [
            new(LookPose.Happy, 130),
            new(LookPose.Happy, 140, Y: -0.045f),
            new(LookPose.Happy, 130),
            new(LookPose.Happy, 140, Y: -0.045f),
        ],
        BotLookStates.Curious =>
        [
            new(LookPose.Curious, 380),
            new(LookPose.Curious, 520, Turn: 3.5f),
        ],
        BotLookStates.Sorry =>
        [
            new(LookPose.Sad, 380),
            new(LookPose.Sad, 640, Y: 0.03f),
        ],
        _ => [new(LookPose.Neutral, 1000)],
    };

    public static LookAnimation? Compose(LookPoses poses, int maxFramesPerState, int maxBytes)
    {
        var edge = poses.Edge;
        List<(SKBitmap Picture, LookMove Move)> cells = [];
        Dictionary<string, IReadOnlyList<SpriteFrame>> states = [];
        foreach (var state in BotLookStates.All)
        {
            List<SpriteFrame> frames = [];
            foreach (var move in Moves(state).Take(Math.Max(1, maxFramesPerState)))
            {
                var cell = (poses.For(move.Pose), move with { Pose = LookPose.Neutral, Milliseconds = 0 });
                var index = cells.IndexOf(cell);
                if (index < 0)
                {
                    index = cells.Count;
                    cells.Add(cell);
                }

                frames.Add(new SpriteFrame(index, move.Milliseconds));
            }

            states[state] = frames;
        }

        var columns = (int)Math.Ceiling(Math.Sqrt(cells.Count));
        var rows = (int)Math.Ceiling(cells.Count / (double)columns);
        if (columns * edge > MaxDimension || rows * edge > MaxDimension)
        {
            return null;
        }

        using var sheet = new SKBitmap(new SKImageInfo(columns * edge, rows * edge, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(sheet))
        {
            canvas.Clear(SKColors.Transparent);
            for (var index = 0; index < cells.Count; index++)
            {
                canvas.Save();
                canvas.Translate(index % columns * edge, index / columns * edge);
                canvas.ClipRect(new SKRect(0, 0, edge, edge));
                Draw(canvas, cells[index].Picture, cells[index].Move, poses, edge);
                canvas.Restore();
            }

            canvas.Flush();
        }

        using var still = new SKBitmap(new SKImageInfo(edge, edge, SKColorType.Bgra8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(still))
        {
            canvas.Clear(SKColors.Transparent);
            Draw(canvas, poses.For(LookPose.Neutral), default(LookMove) with { Zoom = 1 }, poses, edge);
            canvas.Flush();
        }

        var written = Png(sheet);
        var stillBytes = Png(still);
        if (written is null || stillBytes is null || written.Length > maxBytes)
        {
            return null;
        }

        return new LookAnimation(
            written,
            sheet.Width,
            sheet.Height,
            new SpriteSheet
            {
                FrameWidth = edge,
                FrameHeight = edge,
                States = states,
            },
            stillBytes,
            edge);
    }

    #endregion

    #region Private Methods

    private static void Draw(SKCanvas canvas, SKBitmap picture, LookMove move, LookPoses poses, int edge)
    {
        using var image = SKImage.FromBitmap(picture);
        if (poses.CutOut)
        {
            var drop = poses.Bust ? BustDrop : 0;
            canvas.Translate((0.5f + move.X) * edge, (1 + drop + move.Y) * edge);
            canvas.RotateDegrees(move.Turn);
            canvas.Scale(move.Zoom);
            canvas.DrawImage(image, new SKRect(-edge / 2f, -edge, edge / 2f, 0), sampling);
            return;
        }

        var zoom = OpaqueZoom + move.Zoom - 1;
        var slack = (zoom - 1) / 2;
        canvas.Translate(
            (0.5f + Math.Clamp(move.X + (move.Turn * TurnAsSlide), -slack, slack)) * edge,
            (0.5f + Math.Clamp(move.Y, -slack, slack)) * edge);
        canvas.Scale(zoom);
        canvas.DrawImage(image, new SKRect(-edge / 2f, -edge / 2f, edge / 2f, edge / 2f), sampling);
    }

    private static byte[]? Png(SKBitmap bitmap)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
        return encoded?.ToArray();
    }

    #endregion
}
