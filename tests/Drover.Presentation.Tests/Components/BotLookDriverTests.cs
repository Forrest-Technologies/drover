namespace Drover.Presentation.Tests.Components;

/// <summary>
/// Which state an animated look plays: Waiting while the run waits for a person, what the run does while it works,
/// Failed, Idle ten minutes after the last run ended or when opened with no run in ten minutes, and Rest between.
/// </summary>
public sealed class BotLookDriverTests
{
    #region Private Fields

    private static readonly DateTimeOffset start = new(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider time = new(start);

    #endregion

    #region Public Methods

    [Theory]
    [InlineData(AvatarState.Thinking)]
    [InlineData(AvatarState.Writing)]
    [InlineData(AvatarState.Tool)]
    public void A_working_run_shows_what_it_does(AvatarState doing)
    {
        var driver = new BotLookDriver(time);

        driver.StateOf(new(Working: true, Doing: doing)).Should().Be(doing);
    }

    [Fact]
    public void A_run_that_waits_for_a_person_shows_Waiting_whatever_else_is_known()
    {
        var driver = new BotLookDriver(time);

        driver.StateOf(new(Working: true, WaitsForPerson: true, Doing: AvatarState.Tool)).Should().Be(AvatarState.Waiting);
        driver.StateOf(new(WaitsForPerson: true, Failed: true, LastRunEndedAt: start.AddHours(-3))).Should().Be(AvatarState.Waiting);
    }

    [Fact]
    public void Just_after_a_run_the_head_rests()
    {
        var driver = new BotLookDriver(time);

        driver.StateOf(new(LastRunEndedAt: start.AddMinutes(-1))).Should().Be(AvatarState.Rest);
        driver.StateOf(new(LastRunEndedAt: start.AddMinutes(-9).AddSeconds(-59))).Should().Be(AvatarState.Rest);
    }

    [Fact]
    public void Ten_minutes_after_the_last_run_ended_the_head_goes_Idle()
    {
        var driver = new BotLookDriver(time);
        var facts = new BotLookFacts(LastRunEndedAt: start.AddMinutes(-5));

        driver.StateOf(facts).Should().Be(AvatarState.Rest);
        driver.UntilIdle(facts).Should().Be(TimeSpan.FromMinutes(5));

        time.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromMilliseconds(1));
        driver.StateOf(facts).Should().Be(AvatarState.Rest);

        time.Advance(TimeSpan.FromMilliseconds(1));
        driver.StateOf(facts).Should().Be(AvatarState.Idle);
        driver.UntilIdle(facts).Should().Be(TimeSpan.Zero);
    }

    [Fact]
    public void A_conversation_opened_with_no_run_in_the_last_ten_minutes_is_Idle_at_once()
    {
        var driver = new BotLookDriver(time);

        driver.StateOf(new(LastRunEndedAt: start.AddHours(-2))).Should().Be(AvatarState.Idle);
        driver.StateOf(new()).Should().Be(AvatarState.Idle, "a bot that has never run has had no run in ten minutes");
    }

    [Fact]
    public void A_new_run_wakes_an_idle_head_and_the_ten_minutes_count_from_its_end()
    {
        var driver = new BotLookDriver(time);
        var idle = new BotLookFacts(LastRunEndedAt: start.AddHours(-1));
        driver.StateOf(idle).Should().Be(AvatarState.Idle);

        driver.StateOf(new(Working: true, Doing: AvatarState.Thinking, LastRunEndedAt: idle.LastRunEndedAt)).Should().Be(AvatarState.Thinking);

        var ended = new BotLookFacts(LastRunEndedAt: time.GetUtcNow());
        driver.StateOf(ended).Should().Be(AvatarState.Rest);
        time.Advance(BotLookDriver.IdleAfter);
        driver.StateOf(ended).Should().Be(AvatarState.Idle);
    }

    [Fact]
    public void A_failed_last_reply_shows_Failed_until_ten_minutes_have_passed()
    {
        var driver = new BotLookDriver(time);
        var facts = new BotLookFacts(Failed: true, LastRunEndedAt: start.AddMinutes(-2));

        driver.StateOf(facts).Should().Be(AvatarState.Failed);

        time.Advance(TimeSpan.FromMinutes(8));
        driver.StateOf(facts).Should().Be(AvatarState.Idle, "Idle follows ten minutes after the last run ended, failed or not");
    }

    [Fact]
    public void A_failure_whose_end_is_not_known_stays_Failed_and_never_goes_Idle()
    {
        var driver = new BotLookDriver(time);
        var facts = new BotLookFacts(Failed: true);

        driver.StateOf(facts).Should().Be(AvatarState.Failed);
        driver.UntilIdle(facts).Should().BeNull();
    }

    [Fact]
    public void A_working_or_waiting_run_never_counts_down_to_Idle()
    {
        var driver = new BotLookDriver(time);

        driver.UntilIdle(new(Working: true)).Should().BeNull();
        driver.UntilIdle(new(WaitsForPerson: true)).Should().BeNull();
    }

    [Fact]
    public void A_message_with_a_call_that_awaits_approval_shows_Waiting_and_one_with_a_running_call_shows_Tool()
    {
        var asked = Call(ToolPhase.WaitingForYou);
        var running = Call(ToolPhase.Running);

        BotLookDriver.Of(new ChatMessage("one", false, string.Empty) { Tools = [asked, running] }).Should().Be(AvatarState.Waiting);
        BotLookDriver.Of(new ChatMessage("two", false, string.Empty) { Tools = [running] }).Should().Be(AvatarState.Tool);
        BotLookDriver.Of(new ChatMessage("three", false, "Sample words", Streaming: true)).Should().Be(AvatarState.Writing);
        BotLookDriver.Of(new ChatMessage("four", false, string.Empty, Streaming: true) { Reasoning = "Sample" }).Should().Be(AvatarState.Thinking);
        BotLookDriver.Of(new ChatMessage("five", false, "Sample words")).Should().Be(AvatarState.Rest);
        BotLookDriver.Of(new ChatMessage("six", false, string.Empty) { Tools = [Call(ToolPhase.Done)] }).Should().Be(AvatarState.Rest);
    }

    [Fact]
    public void A_timeline_lane_shows_Waiting_for_a_waiting_event_then_what_is_live()
    {
        var bot = Guid.CreateVersion7();
        TimelineEvent Event(TimelineKind kind, TimelineState state, bool writing = false) =>
            new(Guid.CreateVersion7(), bot, kind, "Sample", state, start) { Writing = writing };

        BotLookDriver.Of([Event(TimelineKind.Tool, TimelineState.Live), Event(TimelineKind.Tool, TimelineState.Waiting)]).Should().Be(AvatarState.Waiting);
        BotLookDriver.Of([Event(TimelineKind.Tool, TimelineState.Live), Event(TimelineKind.Step, TimelineState.Live, writing: true)]).Should().Be(AvatarState.Tool);
        BotLookDriver.Of([Event(TimelineKind.Step, TimelineState.Live, writing: true)]).Should().Be(AvatarState.Writing);
        BotLookDriver.Of([Event(TimelineKind.Step, TimelineState.Live)]).Should().Be(AvatarState.Thinking);
        BotLookDriver.Of([Event(TimelineKind.Tool, TimelineState.Done)]).Should().Be(AvatarState.Rest);
    }

    #endregion

    #region Private Methods

    private static ToolCard Call(ToolPhase phase) =>
        new(Guid.CreateVersion7(), phase, "Sample label", "Sample request", "Sample summary", "{}", true, null, null, []);

    #endregion
}
