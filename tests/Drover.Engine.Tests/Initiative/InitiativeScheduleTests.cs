namespace Drover.Engine.Tests.Initiative;

/// <summary>The moments of a person's initiative that follow their own clock: their brief time and their day.</summary>
public sealed class InitiativeScheduleTests
{
    #region Brief

    [Fact]
    public void The_next_brief_is_the_brief_time_on_the_next_weekday_in_the_persons_zone()
    {
        var thursdayNoon = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

        var next = InitiativeSchedule.NextBrief(new(8, 0), TimeZoneInfo.Utc, thursdayNoon);

        next.Should().Be(new DateTimeOffset(2026, 12, 4, 8, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public void A_brief_time_still_ahead_today_is_today()
    {
        var thursdayEarly = new DateTimeOffset(2026, 12, 3, 6, 0, 0, TimeSpan.Zero);

        InitiativeSchedule.NextBrief(new(8, 0), TimeZoneInfo.Utc, thursdayEarly)
            .Should().Be(new DateTimeOffset(2026, 12, 3, 8, 0, 0, TimeSpan.Zero));
    }

    [Fact]
    public void The_brief_skips_the_weekend()
    {
        var fridayNoon = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

        var next = InitiativeSchedule.NextBrief(new(8, 0), TimeZoneInfo.Utc, fridayNoon);

        next.Should().Be(new DateTimeOffset(2026, 12, 7, 8, 0, 0, TimeSpan.Zero));
        next.DayOfWeek.Should().Be(DayOfWeek.Monday);
    }

    [Fact]
    public void The_brief_time_is_read_in_the_persons_zone_not_the_servers()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Pacific/Auckland");
        var thursdayNoon = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

        var next = InitiativeSchedule.NextBrief(new(8, 0), zone, thursdayNoon);

        TimeZoneInfo.ConvertTime(next, zone).TimeOfDay.Should().Be(new TimeSpan(8, 0, 0));
        next.Should().BeAfter(thursdayNoon);
    }

    #endregion

    #region Midnight

    [Fact]
    public void The_persons_day_ends_at_midnight_where_they_are()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Pacific/Auckland");
        var now = new DateTimeOffset(2026, 12, 3, 6, 0, 0, TimeSpan.Zero);

        var midnight = InitiativeSchedule.NextMidnight(zone, now);

        TimeZoneInfo.ConvertTime(midnight, zone).TimeOfDay.Should().Be(TimeSpan.Zero);
        midnight.Should().Be(new DateTimeOffset(2026, 12, 3, 11, 0, 0, TimeSpan.Zero), "midnight in Auckland, 13 hours ahead of UTC, is 11:00 UTC");
    }

    [Fact]
    public void A_day_the_clocks_change_is_as_long_as_it_is()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var saturdayAfternoon = new DateTimeOffset(2026, 3, 7, 20, 0, 0, TimeSpan.Zero);
        var sundayAfternoon = new DateTimeOffset(2026, 3, 8, 20, 0, 0, TimeSpan.Zero);

        InitiativeSchedule.NextMidnight(zone, saturdayAfternoon).Should().Be(new DateTimeOffset(2026, 3, 8, 5, 0, 0, TimeSpan.Zero));
        InitiativeSchedule.NextMidnight(zone, sundayAfternoon).Should().Be(
            new DateTimeOffset(2026, 3, 9, 4, 0, 0, TimeSpan.Zero),
            "the day the clocks went forward lasted 23 hours, so the next midnight is on summer time");
    }

    #endregion
}
