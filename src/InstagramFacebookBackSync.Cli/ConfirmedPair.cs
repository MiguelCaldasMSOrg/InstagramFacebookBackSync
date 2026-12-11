using System.Text.Json;
using System.Text.Json.Serialization;

namespace InstagramFacebookBackSync.Cli;

public sealed record ConfirmedPair(
    [property: JsonPropertyName("instagramMediaId")] string InstagramMediaId,
    [property: JsonPropertyName("facebookPostId")] string FacebookPostId)
{
    public static IReadOnlyList<ConfirmedPair> Read(string path)
    {
        using var stream = File.OpenRead(path);
        var pairs = JsonSerializer.Deserialize<List<ConfirmedPair>>(stream, new JsonSerializerOptions
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            AllowDuplicateProperties = false,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true
        });
        if (pairs is null || pairs.Any(pair => pair is null ||
            string.IsNullOrEmpty(pair.InstagramMediaId) || !pair.InstagramMediaId.All(char.IsAsciiDigit) ||
            string.IsNullOrEmpty(pair.FacebookPostId) || !pair.FacebookPostId.All(c => char.IsAsciiDigit(c) || c == '_') ||
            !pair.FacebookPostId.Any(char.IsAsciiDigit)))
            throw new JsonException("Invalid confirmed pairs.");
        return pairs;
    }
}

public sealed class ConfirmedPairIndex
{
    public IReadOnlyDictionary<string, string> Matches { get; }
    public IReadOnlySet<string> ProblemSources { get; }
    public IReadOnlyList<string> Warnings { get; }

    public ConfirmedPairIndex(
        IReadOnlyList<ConfirmedPair> pairs, IReadOnlyList<InstagramMedia> source, IReadOnlyList<FacebookPost> destination)
    {
        var sourceIds = source.Select(media => media.Id).ToHashSet(StringComparer.Ordinal);
        var destinationIds = destination.Select(post => post.Id).ToHashSet(StringComparer.Ordinal);
        var repeatedSources = pairs.GroupBy(pair => pair.InstagramMediaId).Where(group => group.Count() > 1)
            .Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        var repeatedDestinations = pairs.GroupBy(pair => pair.FacebookPostId).Where(group => group.Count() > 1)
            .Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        var matches = new Dictionary<string, string>(StringComparer.Ordinal);
        var problems = new HashSet<string>(StringComparer.Ordinal);
        var warnings = new List<string>();
        foreach (var pair in pairs)
        {
            var conflict = repeatedSources.Contains(pair.InstagramMediaId) || repeatedDestinations.Contains(pair.FacebookPostId);
            var missingPost = !destinationIds.Contains(pair.FacebookPostId);
            if (conflict || missingPost)
            {
                problems.Add(pair.InstagramMediaId);
                var postReference = missingPost ? $"Facebook post {pair.FacebookPostId}" :
                    destination.First(post => post.Id == pair.FacebookPostId).ReportReference;
                warnings.Add($"Confirmed pair {pair.InstagramMediaId} -> {postReference}: " +
                    (conflict ? "duplicate/conflicting mapping; not trusted. " : "") +
                    (missingPost ? "Facebook post not in fetched Page inventory (stale, inaccessible, or wrong Page); not trusted." : ""));
            }
            if (!sourceIds.Contains(pair.InstagramMediaId))
                warnings.Add($"Confirmed pair source {pair.InstagramMediaId} is not in the selected Instagram inventory (possibly outside the source range); not applied.");
            else if (!conflict && !missingPost)
                matches.Add(pair.InstagramMediaId, pair.FacebookPostId);
        }
        Matches = matches;
        ProblemSources = problems;
        Warnings = warnings;
    }
}
