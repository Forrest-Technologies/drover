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

    [Theory]
    [InlineData(AvatarState.Yes, 16)]
    [InlineData(AvatarState.No, 18)]
    [InlineData(AvatarState.Excited, 20)]
    [InlineData(AvatarState.Curious, 22)]
    [InlineData(AvatarState.Sorry, 24)]
    public void An_expression_plays_its_own_frames_once_and_then_holds(AvatarState state, int first)
    {
        var player = new SpriteSheetPlayer(sheet);

        player.Show(state, reducedMotion: false, size: 96);

        player.CurrentFrame!.Frame.Should().Be(first, "a sheet that has the expression plays it, not the run state it falls back to");
        player.Moves.Should().BeTrue();
        player.Finished.Should().BeFalse();
        player.Advance(TimeSpan.FromMilliseconds(5000)).Should().BeTrue();
        player.CurrentFrame!.Frame.Should().Be(first + 1, "one pass, then the last frame holds");
        player.Moves.Should().BeFalse();
        player.Finished.Should().BeTrue("the avatar goes back to its run state now");
    }

    [Fact]
    public void Talking_has_its_own_loop_that_does_not_end()
    {
        var player = new SpriteSheetPlayer(sheet);

        player.Show(AvatarState.Talking, reducedMotion: false, size: 96);
        player.CurrentFrame!.Frame.Should().Be(14);
        player.Advance(TimeSpan.FromMilliseconds(120)).Should().BeTrue();
        player.Advance(TimeSpan.FromMilliseconds(120)).Should().BeTrue();

        player.CurrentFrame!.Frame.Should().Be(14);
        player.Moves.Should().BeTrue();
        player.Finished.Should().BeFalse();
    }

    [Fact]
    public void A_sheet_without_expressions_plays_the_run_state_each_one_falls_back_to()
    {
        var run = new SpriteSheetBody(
            64,
            64,
            sheet.States.Where(entry => BotLookStates.Run.Contains(entry.Key)).ToDictionary());
        var player = new SpriteSheetPlayer(run);

        player.Show(AvatarState.Talking, reducedMotion: false, size: 96);
        player.CurrentFrame!.Frame.Should().Be(4, "Talking falls back to Writing");
        player.Moves.Should().BeTrue();

        player.Show(AvatarState.Yes, reducedMotion: false, size: 96);
        player.CurrentFrame!.Frame.Should().Be(0, "an expression with no frames shows Rest");
        player.Moves.Should().BeFalse("Rest never moves");
    }

    [Fact]
    public void Rest_never_moves_even_when_its_sheet_has_more_than_one_frame()
    {
        var player = new SpriteSheetPlayer(sheet);

        player.Show(AvatarState.Rest, reducedMotion: false, size: 96);

        player.Moves.Should().BeFalse();
        player.Advance(TimeSpan.FromSeconds(10)).Should().BeFalse();
        player.CurrentFrame!.Frame.Should().Be(0);
    }

    [Fact]
    public void A_long_pause_in_the_clock_skips_whole_loops_and_lands_on_the_right_frame()
    {
        var player = new SpriteSheetPlayer(sheet);
        player.Show(AvatarState.Thinking, reducedMotion: false, size: 96);

        player.Advance(TimeSpan.FromMilliseconds(3 * 400 + 200));

        player.CurrentFrame!.Frame.Should().Be(3, "three whole loops of 400 ms and the first frame's 200 ms");
        player.Finished.Should().BeFalse();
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

    [Fact]
    public void A_redraw_that_asks_for_the_state_already_playing_does_not_start_it_over()
    {
        var player = new SpriteSheetPlayer(sheet);
        player.ShowIfChanged(AvatarState.Writing, reducedMotion: false, size: 48).Should().BeTrue("the first ask starts the loop");
        player.Advance(TimeSpan.FromMilliseconds(100));
        player.CurrentFrame!.Frame.Should().Be(5);

        player.ShowIfChanged(AvatarState.Writing, reducedMotion: false, size: 48).Should().BeFalse();

        player.CurrentFrame!.Frame.Should().Be(5, "a screen redrawn around the head must not make it jump back to its first frame");
    }

    [Fact]
    public void A_head_asked_again_for_its_state_many_times_a_second_still_moves()
    {
        var player = new SpriteSheetPlayer(sheet);
        var frames = new HashSet<int>();

        for (var step = 0; step < 20; step++)
        {
            player.ShowIfChanged(AvatarState.Writing, reducedMotion: false, size: 48);
            player.Advance(TimeSpan.FromMilliseconds(33));
            frames.Add(player.CurrentFrame!.Frame);
        }

        frames.Should().BeEquivalentTo([4, 5], "the loop advances between the redraws and does not hold its first frame");
    }

    [Theory]
    [InlineData(AvatarState.Thinking, false, 48)]
    [InlineData(AvatarState.Writing, true, 48)]
    [InlineData(AvatarState.Writing, false, 96)]
    public void A_change_of_state_motion_setting_or_size_starts_the_loop_again(AvatarState state, bool reduced, int size)
    {
        var player = new SpriteSheetPlayer(sheet);
        player.ShowIfChanged(AvatarState.Writing, reducedMotion: false, size: 48);
        player.Advance(TimeSpan.FromMilliseconds(100));

        player.ShowIfChanged(state, reduced, size).Should().BeTrue();

        player.CurrentFrame!.Frame.Should().Be(sheet.States[state.ToString()][0].Frame);
    }

    [Fact]
    public void A_head_with_reduced_motion_holds_one_frame_however_long_it_is_drawn()
    {
        var player = new SpriteSheetPlayer(sheet);
        var frames = new HashSet<int>();

        for (var step = 0; step < 60; step++)
        {
            player.ShowIfChanged(AvatarState.Thinking, reducedMotion: true, size: 48);
            player.Advance(TimeSpan.FromMilliseconds(100));
            frames.Add(player.CurrentFrame!.Frame);
        }

        frames.Should().Equal(2);
        player.Moves.Should().BeFalse();
    }

    [Fact]
    public void A_sheet_read_again_with_the_same_frames_is_the_sheet_already_playing()
    {
        var player = new SpriteSheetPlayer(sheet);
        var again = new SpriteSheetBody(sheet.FrameWidth, sheet.FrameHeight, sheet.States.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<SpriteFrameBody>)[.. pair.Value.Select(frame => frame with { })]));

        player.Plays(again).Should().BeTrue("the same frames from a fresh read are not a new sheet");
        ReferenceEquals(again, sheet).Should().BeFalse();
    }

    [Fact]
    public void A_sheet_with_other_frames_is_not_the_sheet_playing()
    {
        var player = new SpriteSheetPlayer(sheet);
        var slower = sheet.States.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<SpriteFrameBody>)[.. pair.Value.Select(frame => frame with { Milliseconds = frame.Milliseconds + 1 })]);

        player.Plays(new SpriteSheetBody(sheet.FrameWidth, sheet.FrameHeight, slower)).Should().BeFalse();
        player.Plays(sheet with { FrameWidth = 128 }).Should().BeFalse();
        player.Plays(sheet with { States = new Dictionary<string, IReadOnlyList<SpriteFrameBody>>() }).Should().BeFalse();
    }

    [Theory]
    [InlineData(0, 10, 48, 0, 0)]
    [InlineData(1, 10, 48, -48, 0)]
    [InlineData(9, 10, 48, -432, 0)]
    [InlineData(10, 10, 48, 0, -48)]
    [InlineData(25, 10, 96, -480, -192)]
    public void A_frame_is_shown_by_laying_the_sheet_out_at_its_place(int frame, int columns, double edge, double left, double top)
    {
        var origin = SpriteSheetPlayer.SheetOrigin(frame, columns, edge);

        origin.Left.Should().Be(left);
        origin.Top.Should().Be(top);
    }

    [Fact]
    public void Every_frame_of_every_state_lies_inside_the_sheet_laid_out_for_it()
    {
        const int Columns = 10;
        var frames = sheet.States.Values.SelectMany(state => state.Select(frame => frame.Frame)).Distinct().ToList();

        foreach (var frame in frames)
        {
            var origin = SpriteSheetPlayer.SheetOrigin(frame, Columns, 48);

            origin.Left.Should().BeLessThanOrEqualTo(0).And.BeGreaterThan(-Columns * 48);
            origin.Top.Should().BeLessThanOrEqualTo(0);
        }
    }

    #endregion
}
