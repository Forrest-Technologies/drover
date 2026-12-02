namespace Drover.Domain.Tests.Bots;

public sealed class SpriteSheetTests
{
    #region Public Methods

    [Fact]
    public void A_description_with_a_missing_state_is_refused_with_the_state_named()
    {
        var sheet = Sheet(states: Running(except: BotLookStates.Waiting));

        var check = SpriteSheetRules.Validate(sheet, 256, 128, 24, 512);

        check.Sheet.Should().BeNull();
        check.Refusal.Should().Contain(BotLookStates.Waiting);
    }

    [Fact]
    public void A_frame_outside_the_image_is_refused()
    {
        var states = Running();
        states[BotLookStates.Thinking] = [new SpriteFrame(8, 200)];
        var sheet = Sheet(states: states);

        var check = SpriteSheetRules.Validate(sheet, 256, 128, 24, 512);

        check.Sheet.Should().BeNull();
        check.Refusal.Should().Contain("outside the image");
    }

    [Fact]
    public void A_frame_time_under_40_ms_is_refused()
    {
        var states = Running();
        states[BotLookStates.Thinking] = [new SpriteFrame(1, 39)];
        var sheet = Sheet(states: states);

        var check = SpriteSheetRules.Validate(sheet, 256, 128, 24, 512);

        check.Sheet.Should().BeNull();
        check.Refusal.Should().Contain("40 ms");
    }

    [Fact]
    public void Expression_state_missing_from_a_sheet_falls_back_to_its_run_state()
    {
        var check = SpriteSheetRules.Validate(Sheet(), 256, 128, 24, 512);
        var sheet = check.Sheet!;

        sheet.FramesFor(BotLookStates.Talking).Should().BeSameAs(sheet.FramesFor(BotLookStates.Writing));
        sheet.FramesFor(BotLookStates.Yes).Should().BeSameAs(sheet.FramesFor(BotLookStates.Rest));
        sheet.FramesFor(BotLookStates.Curious).Should().BeSameAs(sheet.FramesFor(BotLookStates.Rest));
        sheet.FramesFor(BotLookStates.Thinking).Should().NotBeSameAs(sheet.FramesFor(BotLookStates.Rest));
    }

    [Fact]
    public void A_sheet_over_the_frame_limit_is_refused_with_the_rule_named()
    {
        var states = Running();
        states[BotLookStates.Thinking] = [new SpriteFrame(0, 200), new SpriteFrame(1, 200)];
        var sheet = Sheet(states: states);

        var check = SpriteSheetRules.Validate(sheet, 256, 128, 1, 512);

        check.Sheet.Should().BeNull();
        check.Refusal.Should().Contain("MaxLookFramesPerState");
    }

    [Fact]
    public void A_sheet_over_the_frame_edge_is_refused_with_the_rule_named()
    {
        var check = SpriteSheetRules.Validate(Sheet(), 256, 128, 24, 32);

        check.Sheet.Should().BeNull();
        check.Refusal.Should().Contain("MaxLookFrameEdgePixels");
    }

    #endregion

    #region Private Methods

    private static SpriteSheet Sheet(
        int frameWidth = 64,
        int frameHeight = 64,
        Dictionary<string, IReadOnlyList<SpriteFrame>>? states = null) =>
        new()
        {
            FrameWidth = frameWidth,
            FrameHeight = frameHeight,
            States = states ?? Running(),
        };

    private static Dictionary<string, IReadOnlyList<SpriteFrame>> Running(string? except = null)
    {
        Dictionary<string, IReadOnlyList<SpriteFrame>> states = new(StringComparer.Ordinal);
        var index = 0;
        foreach (var state in new[] { BotLookStates.Rest, BotLookStates.Thinking, BotLookStates.Writing, BotLookStates.Tool, BotLookStates.Waiting, BotLookStates.Idle, BotLookStates.Failed })
        {
            if (state != except)
            {
                states[state] = [new SpriteFrame(index, 200)];
            }

            index++;
        }

        return states;
    }

    #endregion
}
