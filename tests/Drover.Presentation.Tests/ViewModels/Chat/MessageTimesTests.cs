namespace Drover.Presentation.Tests.ViewModels.Chat;

public sealed class MessageTimesTests
{
    #region Public Methods

    [Theory]
    [InlineData(2026, 1, 30, "1 day ago")]
    [InlineData(2026, 1, 1, "30 days ago")]
    [InlineData(2025, 12, 31, "1 month ago")]
    [InlineData(2024, 1, 31, "2 years ago")]
    public void Older_messages_use_calendar_age(int year, int month, int day, string expected)
    {
        var at = new DateTimeOffset(year, month, day, 23, 0, 0, TimeSpan.Zero);
        var now = new DateTimeOffset(2026, 1, 31, 0, 0, 0, TimeSpan.Zero);

        MessageTimes.Label(at, now, TimeZoneInfo.Utc).Should().Be(expected);
    }

    [Fact]
    public void The_local_day_controls_whether_the_label_is_a_clock()
    {
        var at = new DateTimeOffset(2026, 1, 30, 23, 30, 12, TimeSpan.Zero);
        var now = at.AddHours(1);
        var zone = TimeZoneInfo.CreateCustomTimeZone("Test", TimeSpan.FromHours(2), "Test", "Test");

        MessageTimes.Label(at, now, TimeZoneInfo.Utc).Should().Be("1 day ago");
        MessageTimes.Label(at, now, zone).Should().Be(at.ToOffset(TimeSpan.FromHours(2)).ToString("t"));
        MessageTimes.Full(at, zone).Should().EndWith("(UTC+02:00)");
    }

    #endregion
}
