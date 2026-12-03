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
        frames = FramesFor(state, out var played);
        frame = 0;
        elapsed = 0;
        Finished = false;
        once = PlaysOnce(state);
        Moves = played is not AvatarState.Rest && !reducedMotion && size >= 24 && frames.Count > 1;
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
