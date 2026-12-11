using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;

namespace InstagramFacebookBackSync.Cli;

public sealed class GraphInventoryClient(HttpClient http)
{
    private const string Root = "https://graph.facebook.com/v27.0/";

    public async Task<IReadOnlyList<InstagramMedia>> ReadInstagramAsync(
        string accountId, string token, SourceRange range, CancellationToken cancellationToken = default)
    {
        var records = await ReadEdgeAsync(
            $"{Id(accountId)}/media?fields=id,timestamp,media_type,caption,permalink,media_url", token, cancellationToken);
        var result = new List<InstagramMedia>();
        foreach (var record in records)
        {
            var timestamp = Timestamp(record, "timestamp");
            if (!range.Contains(timestamp))
                continue;

            var id = Id(Required(record, "id"));
            var type = Required(record, "media_type");
            var children = new List<InstagramMedia>();
            if (type == "CAROUSEL_ALBUM")
            {
                var childRecords = await ReadEdgeAsync(
                    $"{Id(id)}/children?fields=id,media_type,media_url", token, cancellationToken);
                foreach (var child in childRecords)
                    children.Add(new InstagramMedia(Id(Required(child, "id")), timestamp,
                        Required(child, "media_type"), null, null, Optional(child, "media_url"), []));
                if (children.Count == 0)
                    throw new GraphReadException("Instagram carousel inventory was empty; no decisions produced.");
            }
            result.Add(new InstagramMedia(id, timestamp, type, Optional(record, "caption"),
                Optional(record, "permalink"), Optional(record, "media_url"), children));
        }
        return result;
    }

    public async Task<IReadOnlyList<FacebookPost>> ReadFacebookAsync(
        string pageId, string token, CancellationToken cancellationToken = default)
    {
        var records = await ReadEdgeAsync(
            $"{Id(pageId)}/posts?fields=id,created_time,message", token, cancellationToken);
        var result = new List<FacebookPost>();
        foreach (var record in records)
        {
            var id = Required(record, "id");
            var attachments = await ReadEdgeAsync(
                $"{Id(id)}/attachments?fields=type,url,media,subattachments", token, cancellationToken);
            var parsed = new List<FacebookAttachment>();
            foreach (var attachment in attachments)
                parsed.Add(await ReadAttachmentAsync(attachment, token, cancellationToken));
            result.Add(new FacebookPost(id, Timestamp(record, "created_time"), Optional(record, "message"), parsed));
        }
        return result;
    }

    private async Task<FacebookAttachment> ReadAttachmentAsync(
        JsonElement record, string token, CancellationToken cancellationToken)
    {
        var children = new List<FacebookAttachment>();
        if (record.TryGetProperty("subattachments", out var edge))
        {
            foreach (var child in await ReadPagesAsync(edge, token, cancellationToken))
                children.Add(await ReadAttachmentAsync(child, token, cancellationToken));
        }
        string? mediaUrl = null;
        if (record.TryGetProperty("media", out var media) && media.ValueKind != JsonValueKind.Null)
        {
            if (media.ValueKind != JsonValueKind.Object)
                throw new GraphReadException("Graph returned malformed attachment media; no decisions produced.");
            if (media.TryGetProperty("image", out var image) && image.ValueKind != JsonValueKind.Null)
            {
                if (image.ValueKind != JsonValueKind.Object)
                    throw new GraphReadException("Graph returned malformed attachment image; no decisions produced.");
                mediaUrl = Optional(image, "src");
            }
        }
        return new FacebookAttachment(Required(record, "type"), Optional(record, "url"), mediaUrl, children);
    }

    private async Task<List<JsonElement>> ReadEdgeAsync(string path, string token, CancellationToken cancellationToken) =>
        await ReadPagesAsync(await GetAsync(new Uri(Root + path), token, cancellationToken), token, cancellationToken);

    private async Task<List<JsonElement>> ReadPagesAsync(
        JsonElement page, string token, CancellationToken cancellationToken)
    {
        var records = new List<JsonElement>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            if (page.ValueKind != JsonValueKind.Object || page.TryGetProperty("error", out _) ||
                !page.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
                throw new GraphReadException("Graph inventory was incomplete or malformed; no decisions produced.");
            foreach (var record in data.EnumerateArray())
            {
                if (record.ValueKind != JsonValueKind.Object)
                    throw new GraphReadException("Graph inventory contained a malformed record; no decisions produced.");
                records.Add(record.Clone());
            }

            if (!page.TryGetProperty("paging", out var paging))
                return records;
            if (paging.ValueKind != JsonValueKind.Object)
                throw new GraphReadException("Graph pagination was malformed; no decisions produced.");
            var next = Optional(paging, "next");
            if (next is null)
                return records;
            if (!Uri.TryCreate(next, UriKind.Absolute, out var uri) || !Trusted(uri))
                throw new GraphReadException("Graph pagination left the trusted HTTPS Graph host; no decisions produced.");

            // Pagination may embed credentials. Use only our bearer token, never the supplied token.
            var builder = new UriBuilder(uri);
            builder.Query = string.Join("&", uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Where(part => !Uri.UnescapeDataString(part.Split('=')[0]).Equals("access_token", StringComparison.OrdinalIgnoreCase)));
            if (!visited.Add(builder.Uri.AbsoluteUri))
                throw new GraphReadException("Graph pagination repeated a page; no decisions produced.");
            page = await GetAsync(builder.Uri, token, cancellationToken);
        }
    }

    private static bool Trusted(Uri uri) => uri.Scheme == "https" &&
        uri.Host.Equals("graph.facebook.com", StringComparison.OrdinalIgnoreCase) &&
        uri.IsDefaultPort && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0;

    private async Task<JsonElement> GetAsync(Uri uri, string token, CancellationToken cancellationToken)
    {
        if (!Trusted(uri))
            throw new GraphReadException("Request was outside the trusted HTTPS Graph host.");
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new GraphReadException($"Graph read failed (HTTP {(int)response.StatusCode}); no decisions produced.");
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
            if (document.RootElement.ValueKind != JsonValueKind.Object || document.RootElement.TryGetProperty("error", out _))
                throw new GraphReadException("Graph returned an API error or malformed response; no decisions produced.");
            return document.RootElement.Clone();
        }
        catch (HttpRequestException)
        {
            throw new GraphReadException("Graph network read failed; no decisions produced.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new GraphReadException("Graph read timed out; no decisions produced.");
        }
        catch (JsonException)
        {
            throw new GraphReadException("Graph returned invalid JSON; no decisions produced.");
        }
    }

    private static string Id(string value)
    {
        if (value.Length == 0 || value.Any(c => !char.IsAsciiDigit(c) && c != '_'))
            throw new GraphReadException("Graph returned an invalid object identifier; no decisions produced.");
        return value;
    }

    private static string Required(JsonElement record, string name) =>
        Optional(record, name) is { Length: > 0 } value ? value :
            throw new GraphReadException("Graph omitted a required inventory field; no decisions produced.");

    private static string? Optional(JsonElement record, string name)
    {
        if (!record.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.String)
            throw new GraphReadException("Graph returned an invalid inventory field; no decisions produced.");
        return value.GetString();
    }

    private static DateTimeOffset Timestamp(JsonElement record, string name)
    {
        var text = Required(record, name);
        // Graph commonly returns offsets as +0000 rather than ISO's +00:00.
        if (text.Length >= 5 && text[^5] is '+' or '-' && text[^3] != ':')
            text = text.Insert(text.Length - 2, ":");
        if (!DateTimeOffset.TryParseExact(text,
                ["yyyy-MM-dd'T'HH:mm:sszzz", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFzzz", "yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'"],
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var timestamp))
            throw new GraphReadException("Graph returned an invalid timestamp; no decisions produced.");
        return timestamp;
    }
}
