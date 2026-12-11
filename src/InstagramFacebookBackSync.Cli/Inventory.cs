using System.Globalization;

namespace InstagramFacebookBackSync.Cli;

public sealed record InstagramMedia(
    string Id, DateTimeOffset Timestamp, string MediaType, string? Caption,
    string? Permalink, string? MediaUrl, IReadOnlyList<InstagramMedia> Children);

public sealed record FacebookAttachment(
    string Type, string? Url, string? MediaUrl, IReadOnlyList<FacebookAttachment> Children);

public sealed record FacebookPost(
    string Id, DateTimeOffset Timestamp, string? Message, IReadOnlyList<FacebookAttachment> Attachments)
{
    internal string ReportReference => FormatReportReference(TimeZoneInfo.Local);

    internal string FormatReportReference(TimeZoneInfo timeZone) =>
        $"Facebook post {Id} (created_time local: {TimeZoneInfo.ConvertTime(Timestamp, timeZone).ToString("O", CultureInfo.InvariantCulture)})";
}

public sealed class GraphReadException(string message) : Exception(message);
