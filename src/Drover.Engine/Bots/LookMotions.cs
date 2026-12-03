namespace Drover.Engine.Bots;

/// <summary>
/// One pose of the cut-out head. Moves are fractions of the frame's edge, the rotation is in degrees about the neck
/// pivot, and <see cref="Stretch"/> squashes about the pivot while keeping the volume: a taller head is narrower.
/// <see cref="Scale"/> grows or shrinks the whole head. <see cref="Cast"/> is the share of the failure red mixed into
/// the picture's own pixels, and <see cref="Pale"/> the share of white.
/// </summary>
internal readonly record struct LookPose(
    double Dx = 0,
    double Dy = 0,
    double Degrees = 0,
    double Stretch = 1,
    double Scale = 1,
    double Cast = 0,
    double Pale = 0)
{
    #region Properties

    /// <summary>The pose of a head standing still. A struct's own <c>new LookPose()</c> is not this: it is all zeros.</summary>
    public static LookPose Neutral { get; } = new(0, 0, 0, 1, 1, 0, 0);

    public double WidthFactor => Scale / Stretch;

    public double HeightFactor => Scale * Stretch;

    #endregion

    #region Public Methods

    public bool IsCloseTo(LookPose other, double tolerance = 1e-9) =>
        Math.Abs(Dx - other.Dx) <= tolerance
        && Math.Abs(Dy - other.Dy) <= tolerance
        && Math.Abs(Degrees - other.Degrees) <= tolerance
        && Math.Abs(Stretch - other.Stretch) <= tolerance
        && Math.Abs(Scale - other.Scale) <= tolerance
        && Math.Abs(Cast - other.Cast) <= tolerance
        && Math.Abs(Pale - other.Pale) <= tolerance;

    #endregion
}

/// <summary>
/// A state's motion: how many frames it has at most, how long each shows, and the pose at any moment of one pass,
/// from 0 to 1. A closed loop starts and ends on the same pose so its seam shows nothing. Motion is eased with a
/// cosine, never linear.
/// </summary>
internal sealed record LookMotion(string State, int Frames, int Milliseconds, Func<double, LookPose> Pose)
{
    #region Public Methods

    /// <summary>The pose of each frame when the pass is cut into <paramref name="count"/> frames.</summary>
    public IReadOnlyList<LookPose> Sample(int count) =>
        [.. Enumerable.Range(0, count).Select(index => Pose(count <= 1 ? 0 : index / (double)(count - 1)))];

    #endregion
}

/// <summary>The poses of every state an animated look holds, as the art direction note sets them out.</summary>
internal static class LookMotions
{
    #region Private Fields

    private static readonly LookPose failedBase = new(0.012, 0.025, 6, 0.985, 1, FailedCast);

    private static readonly IReadOnlyDictionary<string, LookMotion> motions = new LookMotion[]
    {
        new(BotLookStates.Rest, 1, 1000, _ => LookPose.Neutral),
        new(BotLookStates.Thinking, 10, 130, Thinking),
        new(BotLookStates.Writing, 8, 110, Writing),
        new(BotLookStates.Tool, 8, 90, Tool),
        new(BotLookStates.Waiting, 10, 200, Waiting),
        new(BotLookStates.Idle, 8, 160, Idle),
        new(BotLookStates.Failed, 8, 140, Failed),
        new(BotLookStates.Talking, 8, 90, Talking),
        new(BotLookStates.Yes, 8, 80, Yes),
        new(BotLookStates.No, 8, 80, No),
        new(BotLookStates.Excited, 8, 70, Excited),
        new(BotLookStates.Curious, 8, 110, Curious),
        new(BotLookStates.Sorry, 8, 110, Sorry),
    }.ToDictionary(motion => motion.State, StringComparer.Ordinal);

    #endregion

    #region Constants

    /// <summary>The failure red the Failed state's cast mixes toward, the same in every theme.</summary>
    public const byte FailureRed = 0xC4;

    public const byte FailureGreen = 0x52;

    public const byte FailureBlue = 0x4A;

    public const double FailedCast = 0.14;

    public const double SorryPale = 0.10;

    private const double Turn = 2 * Math.PI;

    #endregion

    #region Public Methods

    public static LookMotion For(string state) => motions[state];

    /// <summary>Every pose of every state, finely sampled, to find how far a head ever moves.</summary>
    public static IEnumerable<LookPose> Envelope() =>
        motions.Values.SelectMany(motion => motion.Sample(Math.Max(motion.Frames, 16)));

    /// <summary>The pose an Idle look settles into and holds.</summary>
    public static LookPose IdleHold => Idle(1);

    #endregion

    #region Run States

    private static LookPose Thinking(double t) =>
        new(
            Dx: 0.012 * Wave(t, 1),
            Dy: -0.012 * Bell(t),
            Degrees: (3.0 * Bell(t)) + (1.5 * Wave(t, 1)),
            Stretch: 1 + (0.012 * Bell(t)));

    private static LookPose Writing(double t) =>
        new(
            Dy: (0.02 * Bell(t)) + (0.012 * Bell(t * 2)),
            Degrees: 2.5 * Bell(t),
            Stretch: 1 - (0.018 * Bell(t)) - (0.012 * Bell(t * 2)));

    private static LookPose Tool(double t)
    {
        var lean = Plateau(t);
        return new(Dx: 0.02 * Wave(t, 2), Dy: 0.012 * lean, Degrees: (2 * Wave(t, 2)) + (2 * lean));
    }

    private static LookPose Waiting(double t) =>
        new(Dx: 0.008 * Wave(t, 1), Degrees: 5 * Wave(t, 1), Stretch: 1 + (0.012 * Bell(t)));

    private static LookPose Idle(double t)
    {
        var settle = Rise(t);
        return new(Dy: 0.03 * settle, Degrees: 3 * settle, Stretch: 1 - (0.02 * settle));
    }

    private static LookPose Failed(double t) =>
        failedBase with
        {
            Dy = failedBase.Dy - (0.004 * Bell(t)),
            Stretch = failedBase.Stretch + (0.01 * Bell(t)),
        };

    #endregion

    #region Expressions

    private static LookPose Talking(double t)
    {
        var squash = (0.6 * Bell(t * 2)) + (0.4 * Bell(t * 3));
        return new(Dy: (-0.010 * Bell(t * 3)) + (0.008 * Bell(t * 2)), Stretch: 1 - (0.022 * squash));
    }

    private static LookPose Yes(double t) => new(Dy: 0.035 * Bell(t * 2), Stretch: 1 - (0.025 * Bell(t * 2)));

    private static LookPose No(double t) => new(Dx: 0.02 * Wave(t, 2), Degrees: 7 * Wave(t, 2));

    /// <summary>Two bounces on frames 1 to 4 and 4 to 6, a squash on each landing, and growth at the top.</summary>
    private static LookPose Excited(double t)
    {
        var frame = t * 7;
        var air = Hump(frame, 1, 4) + (0.6 * Hump(frame, 4, 6));
        var squash = (0.05 * Dip(frame, 1)) + (0.06 * Dip(frame, 4)) + (0.04 * Dip(frame, 6));
        return new(Dy: (-0.06 * air) + (0.15 * squash), Stretch: 1 - squash + (0.035 * air));
    }

    private static LookPose Curious(double t)
    {
        var tilt = Held(t);
        return new(Dx: -0.012 * tilt, Dy: -0.008 * tilt, Degrees: -7 * tilt, Stretch: 1 + (0.02 * tilt));
    }

    private static LookPose Sorry(double t)
    {
        var droop = Held(t);
        return new(
            Dy: 0.03 * droop,
            Degrees: 3 * droop,
            Stretch: 1 - (0.03 * droop),
            Scale: 1 - (0.04 * droop),
            Pale: SorryPale * droop);
    }

    #endregion

    #region Easing

    /// <summary>0 to 1 and back to 0 once, with no speed at either end.</summary>
    private static double Bell(double t) => 0.5 - (0.5 * Math.Cos(Turn * t));

    /// <summary>0 to 1, with no speed at either end.</summary>
    private static double Rise(double t) => 0.5 - (0.5 * Math.Cos(Math.PI * Math.Clamp(t, 0, 1)));

    private static double Wave(double t, int swings) => Math.Sin(Turn * swings * t);

    /// <summary>Up over the first fifth, held, and back down over the last fifth.</summary>
    private static double Plateau(double t) => Rise(t / 0.2) * Rise((1 - t) / 0.2);

    /// <summary>Up over the first third, held to two thirds, and back over the last third.</summary>
    private static double Held(double t) => Rise(t / 0.3) * Rise((1 - t) / 0.3);

    private static double Hump(double frame, double from, double to) =>
        frame <= from || frame >= to ? 0 : Math.Sin(Math.PI * (frame - from) / (to - from));

    /// <summary>A short dip centred on a frame, one frame wide each side.</summary>
    private static double Dip(double frame, double center) =>
        Math.Abs(frame - center) >= 1 ? 0 : 0.5 + (0.5 * Math.Cos(Math.PI * (frame - center)));

    #endregion
}
