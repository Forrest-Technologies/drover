namespace Drover.Engine.Initiative;

/// <summary>The moments of a person's initiative that depend on their own clock: their brief time and their day.</summary>
public static class InitiativeSchedule
{
    #region Public Methods

    /// <summary>
    /// The next brief time after <paramref name="after"/>: <paramref name="briefTime"/> on the person's next weekday, in
    /// their time zone. A time the clock skips when it changes (a spring-forward gap) is taken an hour later.
    /// </summary>
    public static DateTimeOffset NextBrief(TimeOnly briefTime, TimeZoneInfo zone, DateTimeOffset after)
    {
        var localNow = TimeZoneInfo.ConvertTime(after, zone);

        for (var day = 0; day <= 7; day++)
        {
            var date = DateOnly.FromDateTime(localNow.Date.AddDays(day));

            if (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            {
                continue;
            }

            var candidate = ToUtc(date.ToDateTime(briefTime), zone);

            if (candidate > after)
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("A week always holds a weekday after now.");
    }

    /// <summary>The start of the person's next day, in their time zone: when "pause for today" ends.</summary>
    public static DateTimeOffset NextMidnight(TimeZoneInfo zone, DateTimeOffset after)
    {
        var localNow = TimeZoneInfo.ConvertTime(after, zone);
        return ToUtc(localNow.Date.AddDays(1), zone);
    }

    #endregion

    #region Private Methods

    private static DateTimeOffset ToUtc(DateTime local, TimeZoneInfo zone)
    {
        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);

        if (zone.IsInvalidTime(unspecified))
        {
            unspecified = unspecified.AddHours(1);
        }

        var offset = zone.IsAmbiguousTime(unspecified)
            ? zone.GetAmbiguousTimeOffsets(unspecified).Max()
            : zone.GetUtcOffset(unspecified);
        return new DateTimeOffset(unspecified, offset).ToUniversalTime();
    }

    #endregion
}
