namespace Drover.Ui.Components;

/// <summary>
/// A preview state's frames as a one-state sprite sheet, so a preview tile plays them with the same
/// <see cref="SpriteSheetPlayer"/> the bot's head does: the state's own timing, Idle and the expressions playing once
/// and holding their last frame, Rest holding its one frame, and the rest looping.
/// </summary>
public static class AnimatedLookPreviewSheets
{
    #region Public Methods

    /// <summary>The frames of <paramref name="state"/>, numbered in the order the preview sent them.</summary>
    public static SpriteSheetBody ToSheet(this AnimatedLookStatePreview state, int edge = 128) =>
        new(
            edge,
            edge,
            new Dictionary<string, IReadOnlyList<SpriteFrameBody>>
            {
                [state.State] = [.. state.Frames.Select((_, index) => new SpriteFrameBody(index, state.Milliseconds))],
            });

    #endregion
}
