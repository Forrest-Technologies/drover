namespace Drover.Presentation.Tests.Components;

public sealed class AnimatedLookTests
{
    #region Private Fields

    private static readonly SpriteSheetBody sheet = new(
        64,
        64,
        new Dictionary<string, IReadOnlyList<SpriteFrameBody>>
        {
            [BotLookStates.Rest] = [new(0, 500), new(1, 500)],
            [BotLookStates.Thinking] = [new(2, 200), new(3, 200)],
            [BotLookStates.Writing] = [new(4, 100), new(5, 100)],
            [BotLookStates.Tool] = [new(6, 160), new(7, 160)],
            [BotLookStates.Waiting] = [new(8, 400), new(9, 400)],
            [BotLookStates.Idle] = [new(10, 100), new(11, 100)],
            [BotLookStates.Failed] = [new(12, 300), new(13, 300)],
            [BotLookStates.Talking] = [new(14, 120), new(15, 120)],
            [BotLookStates.Yes] = [new(16, 160), new(17, 160)],
            [BotLookStates.No] = [new(18, 160), new(19, 160)],
            [BotLookStates.Excited] = [new(20, 120), new(21, 120)],
            [BotLookStates.Curious] = [new(22, 300), new(23, 300)],
            [BotLookStates.Sorry] = [new(24, 300), new(25, 300)],
        });

    #endregion

    #region Public Methods

    [Fact]
    public void Each_state_plays_its_own_loop()
    {
        var player = new SpriteSheetPlayer(sheet);

        player.Show(AvatarState.Thinking, reducedMotion: false, size: 96);
        player.CurrentFrame!.Frame.Should().Be(2);
        player.Advance(TimeSpan.FromMilliseconds(200)).Should().BeTrue();
        player.CurrentFrame!.Frame.Should().Be(3);

        player.Show(AvatarState.Writing, reducedMotion: false, size: 96);
        player.CurrentFrame!.Frame.Should().Be(4);
        player.Advance(TimeSpan.FromMilliseconds(100)).Should().BeTrue();
        player.CurrentFrame!.Frame.Should().Be(5);
        player.Advance(TimeSpan.FromMilliseconds(100)).Should().BeTrue();
        player.CurrentFrame!.Frame.Should().Be(4, "each state loops its own frames");
    }

    [Fact]
    public void An_expression_state_the_sheet_holds_plays_its_own_frames()
    {
        var player = new SpriteSheetPlayer(sheet);

        player.Show(AvatarState.Talking, reducedMotion: false, size: 96);
        player.CurrentFrame!.Frame.Should().Be(14, "a sheet with talking frames does not show the writing ones");
        player.Advance(TimeSpan.FromMilliseconds(120)).Should().BeTrue();
        player.CurrentFrame!.Frame.Should().Be(15);

        player.Show(AvatarState.Yes, reducedMotion: false, size: 96);
        player.Moves.Should().BeTrue("a nod the sheet holds moves, though the rest state it would fall back to does not");
        player.CurrentFrame!.Frame.Should().Be(16);
        player.Advance(TimeSpan.FromMilliseconds(160)).Should().BeTrue();
        player.CurrentFrame!.Frame.Should().Be(17);
    }

    [Fact]
    public void An_expression_state_the_sheet_leaves_out_plays_its_run_state()
    {
        var runOnly = new SpriteSheetBody(
            64,
            64,
            BotLookStates.Run.ToDictionary(state => state, state => sheet.States[state]));
        var player = new SpriteSheetPlayer(runOnly);

        player.Show(AvatarState.Talking, reducedMotion: false, size: 96);
        player.CurrentFrame!.Frame.Should().Be(4, "talking shares a face with writing");
        player.Moves.Should().BeTrue();

        player.Show(AvatarState.Sorry, reducedMotion: false, size: 96);
        player.CurrentFrame!.Frame.Should().Be(0, "sorry shares a face with rest");
        player.Moves.Should().BeFalse("rest does not move");
    }

    [Fact]
    public void Reduced_motion_shows_one_still_frame_per_state()
    {
        var player = new SpriteSheetPlayer(sheet);

        foreach (var state in Enum.GetValues<AvatarState>())
        {
            player.Show(state, reducedMotion: true, size: 96);

            player.Moves.Should().BeFalse();
            player.Advance(TimeSpan.FromSeconds(5)).Should().BeFalse();
            player.CurrentFrame.Should().NotBeNull();
        }
    }

    [Fact]
    public void Idle_plays_once_then_holds_a_still_frame()
    {
        var player = new SpriteSheetPlayer(sheet);

        player.Show(AvatarState.Idle, reducedMotion: false, size: 96);
        player.CurrentFrame!.Frame.Should().Be(10);
        player.Advance(TimeSpan.FromMilliseconds(100)).Should().BeTrue();
        player.CurrentFrame!.Frame.Should().Be(11);
        player.Advance(TimeSpan.FromMilliseconds(100)).Should().BeFalse();
        player.CurrentFrame!.Frame.Should().Be(11, "Idle holds its last frame");
        player.Moves.Should().BeFalse();
    }

    [Fact]
    public void Below_24_px_one_still_frame_is_shown()
    {
        var player = new SpriteSheetPlayer(sheet);

        player.Show(AvatarState.Thinking, reducedMotion: false, size: 20);

        player.Moves.Should().BeFalse();
        player.Advance(TimeSpan.FromSeconds(1)).Should().BeFalse();
        player.CurrentFrame!.Frame.Should().Be(2);

        player.Show(AvatarState.Thinking, reducedMotion: false, size: 24);
        player.Moves.Should().BeTrue("24 px and larger play the loop");
    }

    #endregion
}
