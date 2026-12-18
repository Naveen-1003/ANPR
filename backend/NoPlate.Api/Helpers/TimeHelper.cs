namespace NoPlate.Api.Helpers;

/// <summary>All timestamps are stored in UTC. "Days" in reports follow Indian Standard Time (UTC+05:30, no DST).</summary>
public static class TimeHelper
{
    public static readonly TimeSpan IstOffset = new(5, 30, 0);

    public static DateTime ToIst(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).Add(IstOffset);

    /// <summary>Start of the IST day that contains the given instant, expressed in UTC.</summary>
    public static DateTime IstDayStartUtc(DateTime utc) => IstDateToUtc(ToIst(utc).Date);

    /// <summary>Midnight (IST) of the given calendar date, as a UTC instant.</summary>
    public static DateTime IstDateToUtc(DateTime istDate) =>
        DateTime.SpecifyKind(istDate.Date - IstOffset, DateTimeKind.Utc);

    public static DateTime UtcNow() => DateTime.UtcNow;
}
