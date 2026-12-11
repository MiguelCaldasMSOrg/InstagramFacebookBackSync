using System.Text.RegularExpressions;

namespace InstagramFacebookBackSync.Cli;

public sealed record ReconciliationDecision(string SourceId, string Status, string Evidence);

public static partial class Reconciler
{
    public static IReadOnlyList<ReconciliationDecision> Reconcile(
        IReadOnlyList<InstagramMedia> source, IReadOnlyList<FacebookPost> destination,
        ConfirmedPairIndex? confirmedPairs = null)
    {
        var result = new List<ReconciliationDecision>();
        var opaqueInventory = destination.Any(post => post.Attachments.Any(IsOpaque));
        foreach (var media in source)
        {
            if (media.MediaType != "IMAGE" && (media.MediaType != "CAROUSEL_ALBUM" ||
                media.Children.Count == 0 || media.Children.Any(child => child.MediaType != "IMAGE")))
            {
                result.Add(new(media.Id, "unsupported", "Only photos and nonempty all-photo carousels are supported."));
                continue;
            }

            if (confirmedPairs?.ProblemSources.Contains(media.Id) == true)
            {
                result.Add(new(media.Id, "ambiguous", "User-confirmed pair is stale, duplicated, or conflicting; review mapping warnings before copying."));
                continue;
            }
            if (confirmedPairs?.Matches.TryGetValue(media.Id, out var confirmedPost) == true)
            {
                var post = destination.First(post => post.Id == confirmedPost);
                result.Add(new(media.Id, "already present", $"User-confirmed ID pair to {post.ReportReference}, present in the fetched Page inventory. User assertion, not an independent media verification."));
                continue;
            }

            if (InstagramPermalink(media.Permalink) is null ||
                (media.MediaType == "IMAGE" && string.IsNullOrEmpty(media.MediaUrl)) ||
                (media.MediaType == "CAROUSEL_ALBUM" && media.Children.Any(child => string.IsNullOrEmpty(child.MediaUrl))))
            {
                result.Add(new(media.Id, "ambiguous", "Source permalink or photo media URL is unavailable; incomplete evidence prevents a candidate decision."));
                continue;
            }

            var urls = (media.MediaType == "IMAGE" ? [media] : media.Children)
                .Select(photo => photo.MediaUrl).Where(url => !string.IsNullOrEmpty(url)).ToHashSet(StringComparer.Ordinal);
            var evidence = new List<string>();
            foreach (var post in destination)
            {
                var signals = new List<string>();
                var attachments = post.Attachments.SelectMany(Flatten).ToList();
                var permalink = InstagramPermalink(media.Permalink);
                if (permalink is not null &&
                    (Links().Matches(post.Message ?? "").Any(match => InstagramPermalink(match.Value) == permalink) ||
                    attachments.Any(attachment => InstagramPermalink(attachment.Url) == permalink)))
                    signals.Add("Instagram permalink reference (may only be a link share)");
                if (!string.IsNullOrWhiteSpace(media.Caption) &&
                    NormalizeCaption(media.Caption) == NormalizeCaption(post.Message ?? ""))
                    signals.Add("same normalized caption");
                if (attachments.Any(attachment => attachment.MediaUrl is { } url && urls.Contains(url)))
                    signals.Add("same media URL (not verified media identity)");
                if (post.Timestamp == media.Timestamp)
                    signals.Add("same publication instant");
                if (signals.Count > 0)
                    evidence.Add($"{post.ReportReference}: {string.Join(", ", signals)}");
            }
            if (evidence.Count > 0)
                result.Add(new(media.Id, "ambiguous", string.Join("; ", evidence) + ". Weak signals do not prove a copied post or complete carousel."));
            else if (opaqueInventory)
                result.Add(new(media.Id, "ambiguous", "Facebook contains opaque/unsupported attachments; no reliable absence decision is possible."));
            else
                result.Add(new(media.Id, "candidate", "No credible match found in the complete readable Facebook inventory; NOT proved absent."));
        }
        return result;
    }

    private static IEnumerable<FacebookAttachment> Flatten(FacebookAttachment attachment)
    {
        yield return attachment;
        foreach (var child in attachment.Children.SelectMany(Flatten))
            yield return child;
    }

    private static bool IsOpaque(FacebookAttachment attachment) =>
        attachment.Type switch
        {
            "photo" => string.IsNullOrEmpty(attachment.MediaUrl),
            "album" => attachment.Children.Count == 0 || attachment.Children.Any(IsOpaque),
            "video_inline" or "video" or "share" => attachment.Children.Any(IsOpaque),
            _ => true
        };

    private static string NormalizeCaption(string value) => Whitespace().Replace(value.Trim(), " ");

    private static string? InstagramPermalink(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") ||
            (uri.Host != "www.instagram.com" && uri.Host != "instagram.com"))
            return null;
        var parts = uri.AbsolutePath.Trim('/').Split('/');
        return parts.Length == 2 && parts[0] is "p" or "reel" or "tv" && parts[1].Length > 0
            ? string.Join("/", parts) : null;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"https?://(?:www\.)?instagram\.com/(?:p|reel|tv)/[A-Za-z0-9_-]+/?", RegexOptions.IgnoreCase)]
    private static partial Regex Links();
}
