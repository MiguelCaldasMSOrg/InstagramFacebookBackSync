using System.Globalization;

namespace InstagramFacebookBackSync.Cli;

public sealed record SourceRange(DateOnly Since, DateOnly? Until)
{
    public bool Contains(DateTimeOffset timestamp) =>
        timestamp > new DateTimeOffset(Since.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)) &&
        (Until is null || DateOnly.FromDateTime(timestamp.UtcDateTime) <= Until.Value);

    public static bool TryParse(string value, out DateOnly date) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
}
