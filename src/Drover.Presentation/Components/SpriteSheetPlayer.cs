namespace Drover.Ui.Components;

/// <summary>
/// Plays one state's frames from a bot's sprite sheet. Each state plays its own frames, and a sheet made without an
/// expression plays the run state that expression falls back to. Rest holds one frame, Idle and the expressions play
/// once and hold their last frame (the neutral pose, so a held expression looks like a resting head), and the rest
/// loop. Reduced motion or a size below 24 px shows one still frame. The clock lives in the native avatar; this is
/// the timing the tests and the avatar share.
/// </summary>
public sealed class SpriteSheetPlayer(SpriteSheetBody sheet)
{
    #region Private Fields

    private IReadOnlyList<SpriteFrameBody> frames = [];

    private int frame;

    private double elapsed;

    private bool once;

    // What the loop was last started for, so a redraw that asks for the same does not start it over.
    private bool started;

    private AvatarState shownState;

    private bool shownReduced;

    private int shownSize;

    #endregion

    #region Properties

    /// <summary>True while the player still changes frames.</summary>
    public bool Moves { get; private set; }

    /// <summary>True once a state that plays once has played all its frames and holds the last.</summary>
    public bool Finished { get; private set; }

    /// <summary>The frame showing now, or null when the sheet has no frames for the state.</summary>
    public SpriteFrameBody? CurrentFrame => frames.Count == 0 ? null : frames[Math.Min(frame, frames.Count - 1)];

    #endregion

    #region Public Methods

    /// <summary>Starts the loop for a state, or holds its first frame when motion is reduced or the avatar is small.</summary>
    public void Show(AvatarState state, bool reducedMotion, int size)
    {
        (started, shownState, shownReduced, shownSize) = (true, state, reducedMotion, size);
        frames = FramesFor(state, out var played);
        frame = 0;
        elapsed = 0;
        Finished = false;
        once = PlaysOnce(state);
        Moves = played is not AvatarState.Rest && !reducedMotion && size >= 24 && frames.Count > 1;
    }

    /// <summary>
    /// Starts the loop for a state only when it is not already the one playing. A screen redrawn around the head asks
    /// for the state it already shows, and the head keeps its place in the loop. True when the loop was started.
    /// </summary>
    public bool ShowIfChanged(AvatarState state, bool reducedMotion, int size)
    {
        if (started && shownState == state && shownReduced == reducedMotion && shownSize == size)
        {
            return false;
        }

        Show(state, reducedMotion, size);
        return true;
    }

    /// <summary>
    /// True when the other sheet has the same frame size and the same frames, so a sheet read again from the server
    /// (a new object with the same content) is the sheet this player already plays.
    /// </summary>
    public bool Plays(SpriteSheetBody other) =>
        ReferenceEquals(sheet, other)
        || (sheet.FrameWidth == other.FrameWidth
            && sheet.FrameHeight == other.FrameHeight
            && sheet.States.Count == other.States.Count
            && sheet.States.All(pair => other.States.TryGetValue(pair.Key, out var frames) && pair.Value.SequenceEqual(frames)));

    /// <summary>
    /// Where the whole sheet sits so that one frame is in the frame's square: the sheet is laid out at the frame's
    /// edge times its columns and rows, and moved up and to the left by the frame's place in it.
    /// </summary>
    public static (double Left, double Top) SheetOrigin(int frame, int columns, double edge)
    {
        var across = Math.Max(1, columns);
        return (-(frame % across) * edge, -(frame / across) * edge);
    }

    /// <summary>Moves on by one clock step. True when the frame changed.</summary>
    public bool Advance(TimeSpan delta)
    {
        if (!Moves || frames.Count == 0)
        {
            return false;
        }

        elapsed += delta.TotalMilliseconds;
        var changed = false;
        while (Moves)
        {
            var duration = Math.Max(40, frames[frame].Milliseconds);
            if (elapsed < duration)
            {
                break;
            }

            elapsed -= duration;
            if (frame + 1 < frames.Count)
            {
                frame++;
                changed = true;
                continue;
            }

            if (once)
            {
                Moves = false;
                Finished = true;
                break;
            }

            frame = 0;
            changed = true;
        }

        return changed;
    }

    #endregion

    #region Private Methods

    private static bool PlaysOnce(AvatarState state) =>
        state is AvatarState.Idle or AvatarState.Yes or AvatarState.No or AvatarState.Excited or AvatarState.Curious
            or AvatarState.Sorry;

    /// <summary>The state's own frames, else those of the run state it falls back to, else Rest, else any. Also says which state's frames these are.</summary>
    private IReadOnlyList<SpriteFrameBody> FramesFor(AvatarState state, out AvatarState played)
    {
        foreach (var name in new[] { state, state.SheetState(), AvatarState.Rest })
        {
            if (sheet.States.TryGetValue(name.ToString(), out var found) && found.Count > 0)
            {
                played = name;
                return found;
            }
        }

        played = AvatarState.Rest;
        return sheet.States.Values.FirstOrDefault(candidate => candidate.Count > 0) ?? [];
    }

    #endregion
}
