using System.Globalization;

namespace CounselingBooking.Services;

public static class ClinicTime
{
    public static readonly TimeZoneInfo Zone = FindZone();
    private static TimeZoneInfo FindZone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Asia/Taipei"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.FindSystemTimeZoneById("Taipei Standard Time"); }
    }
    public static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Zone));
    public static DateTime Utc(DateOnly date, TimeOnly time) => TimeZoneInfo.ConvertTimeToUtc(
        DateTime.SpecifyKind(date.ToDateTime(time), DateTimeKind.Unspecified), Zone);
    public static bool TryDate(string? value, out DateOnly date) => DateOnly.TryParseExact(
        value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    public static bool TryTime(string? value, out TimeOnly time) => TimeOnly.TryParseExact(
        value, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    public static bool TryRange(string? from, string? to, out DateTime startUtc, out DateTime endUtc)
    {
        startUtc = endUtc = default;
        if (!TryDate(from, out var first) || !TryDate(to, out var last)
            || last.Year == 9999 || last < first || last.DayNumber - first.DayNumber > 30) return false;
        startUtc = Utc(first, TimeOnly.MinValue);
        endUtc = Utc(last.AddDays(1), TimeOnly.MinValue);
        return true;
    }

    public static bool IsOpeningHour(DateOnly date, TimeOnly time)
    {
        if (time.Minute != 0 || time.Second != 0 || date.DayOfWeek == DayOfWeek.Sunday) return false;
        return date.DayOfWeek == DayOfWeek.Saturday
            ? time.Hour is >= 10 and <= 19 : time.Hour is >= 13 and <= 20;
    }
}
