namespace Drover.Presentation.Tests.Components;

/// <summary>
/// A preview tile plays a state with the player the bot's head uses, so what a person sees before keeping an
/// animation is what the head plays afterwards: the state's frame time, Idle holding its last frame, Rest its one
/// frame, and the others looping.
/// </summary>
public sealed class AnimatedLookPreviewTests
{
    #region Public Methods

    [Fact]
    public void A_preview_state_becomes_a_sheet_with_the_states_own_frame_time()
    {
        var sheet = Made(BotLookStates.Thinking, 10, 130).ToSheet();

        sheet.States.Keys.Should().Equal(BotLookStates.Thinking);
        sheet.States[BotLookStates.Thinking].Should().HaveCount(10);
        sheet.States[BotLookStates.Thinking].Select(frame => frame.Milliseconds).Should().OnlyContain(ms => ms == 130);
        sheet.States[BotLookStates.Thinking].Select(frame => frame.Frame).Should().Equal(Enumerable.Range(0, 10));
    }

    [Fact]
    public void A_looping_state_holds_each_frame_for_its_time_and_loops()
    {
        var player = new SpriteSheetPlayer(Made(BotLookStates.Thinking, 10, 130).ToSheet());
        player.Show(AvatarState.Thinking, reducedMotion: false, size: 96);

        player.Advance(TimeSpan.FromMilliseconds(129)).Should().BeFalse("a frame shows for its whole time, not for one clock tick");
        player.Advance(TimeSpan.FromMilliseconds(1)).Should().BeTrue();
        player.CurrentFrame!.Frame.Should().Be(1);

        player.Advance(TimeSpan.FromMilliseconds(130 * 9)).Should().BeTrue();
        player.CurrentFrame!.Frame.Should().Be(0, "the loop is closed");
        player.Moves.Should().BeTrue();
    }

    [Fact]
    public void Idle_plays_once_and_holds_its_last_frame()
    {
        var player = new SpriteSheetPlayer(Made(BotLookStates.Idle, 8, 160).ToSheet());
        player.Show(AvatarState.Idle, reducedMotion: false, size: 96);

        player.Advance(TimeSpan.FromSeconds(30));

        player.CurrentFrame!.Frame.Should().Be(7);
        player.Moves.Should().BeFalse();
        player.Finished.Should().BeTrue();
    }

    [Fact]
    public void Rest_shows_its_one_frame_and_does_not_move()
    {
        var player = new SpriteSheetPlayer(Made(BotLookStates.Rest, 1, 1000).ToSheet());
        player.Show(AvatarState.Rest, reducedMotion: false, size: 96);

        player.Moves.Should().BeFalse();
        player.Advance(TimeSpan.FromSeconds(30)).Should().BeFalse();
        player.CurrentFrame!.Frame.Should().Be(0);
    }

    [Fact]
    public void Reduced_motion_shows_the_first_frame_of_a_preview_state()
    {
        var player = new SpriteSheetPlayer(Made(BotLookStates.Tool, 8, 90).ToSheet());
        player.Show(AvatarState.Tool, reducedMotion: true, size: 96);

        player.Moves.Should().BeFalse();
        player.CurrentFrame!.Frame.Should().Be(0);
    }

    #endregion

    #region Private Methods

    private static AnimatedLookStatePreview Made(string state, int frames, int milliseconds) =>
        new(state, [.. Enumerable.Range(0, frames).Select(_ => new GeneratedLookFrame("image/png", "AAAA"))], milliseconds);

    #endregion
}
