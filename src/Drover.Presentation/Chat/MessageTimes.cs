namespace Drover.Ui.Chat;

/// <summary>The compact and exact forms of a message's timestamp.</summary>
public static class MessageTimes
{
    #region Public Methods

    public static string Label(DateTimeOffset at, DateTimeOffset now, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(at, zone);
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        var days = (today - local.Date).Days;
        if (days <= 0)
        {
            return local.ToString("t", CultureInfo.CurrentCulture);
        }

        var months = (today.Year - local.Year) * 12 + today.Month - local.Month;
        if (local.Date.AddMonths(months) > today)
        {
            months--;
        }

        var age = months switch
        {
            >= 12 => Words.Count(months / 12, "year"),
            >= 1 => Words.Count(months, "month"),
            _ => Words.Count(days, "day"),
        };
        return $"{age} ago";
    }

    public static string Full(DateTimeOffset at, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(at, zone);
        var culture = CultureInfo.CurrentCulture;
        return $"{local.ToString("F", culture)} (UTC{local.ToString("zzz", culture)})";
    }

    #endregion
}
