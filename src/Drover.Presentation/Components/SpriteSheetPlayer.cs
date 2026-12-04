namespace Drover.Ui.Components;

/// <summary>
/// Plays one state's frames from a bot's sprite sheet. Each state has its own loop, an expression state the sheet
/// leaves out plays the run state it shares a face with, Idle plays once and holds its last frame, and reduced motion
/// or a size below 24 px shows one still frame. The clock lives in the native avatar; this is the timing the tests and
/// the avatar share.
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

    /// <summary>The frame showing now, or null when the sheet has no frames for the state.</summary>
    public SpriteFrameBody? CurrentFrame => frames.Count == 0 ? null : frames[Math.Min(frame, frames.Count - 1)];

    #endregion

    #region Public Methods

    /// <summary>Starts the loop for a state, or holds its first frame when motion is reduced or the avatar is small.</summary>
    public void Show(AvatarState state, bool reducedMotion, int size)
    {
        var named = Has(state) ? state : state.SheetState();
        frames = FramesFor(named);
        frame = 0;
        elapsed = 0;
        once = named is AvatarState.Idle;
        Moves = named is not AvatarState.Rest && !reducedMotion && size >= 24 && frames.Count > 1;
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
                break;
            }

            frame = 0;
            changed = true;
        }

        return changed;
    }

    #endregion

    #region Private Methods

    private bool Has(AvatarState state) =>
        sheet.States.TryGetValue(state.ToString(), out var found) && found.Count > 0;

    private IReadOnlyList<SpriteFrameBody> FramesFor(AvatarState state)
    {
        if (sheet.States.TryGetValue(state.ToString(), out var found) && found.Count > 0)
        {
            return found;
        }

        if (sheet.States.TryGetValue(AvatarState.Rest.ToString(), out var rest) && rest.Count > 0)
        {
            return rest;
        }

        return sheet.States.Values.FirstOrDefault(candidate => candidate.Count > 0) ?? [];
    }

    #endregion
}
