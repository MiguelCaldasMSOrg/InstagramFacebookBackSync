using System.Globalization;
using System.Text.Json;

namespace InstagramFacebookBackSync.Cli;

public static class CliApplication
{
    public static int Run(string[] args, TextWriter output, TextWriter error) =>
        RunAsync(args, output, error).GetAwaiter().GetResult();

    public static async Task<int> RunAsync(
        string[] args, TextWriter output, TextWriter error,
        Func<string, string?>? environment = null, HttpClient? http = null)
    {
        if (args.Length == 0 || (args.Length == 1 && args[0] is "--help" or "-h"))
        {
            WriteHelp(output);
            return 0;
        }

        if (args[0] is not ("check" or "dry-run") || args.Length % 2 != 1)
            return Usage(error);
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 1; i < args.Length; i += 2)
        {
            if ((args[i] is not ("--since" or "--until") &&
                !(args[0] == "dry-run" && args[i] == "--confirmed-pairs")) ||
                !options.TryAdd(args[i], args[i + 1]))
                return Usage(error);
        }
        if (!options.TryGetValue("--since", out var sinceText))
            return Usage(error);
        if (!SourceRange.TryParse(sinceText, out var since))
        {
            error.WriteLine("Invalid cutoff. Use a valid calendar date in YYYY-MM-DD format.");
            return 2;
        }
        DateOnly? until = null;
        if (options.TryGetValue("--until", out var untilText))
        {
            if (!SourceRange.TryParse(untilText, out var parsedUntil))
            {
                error.WriteLine("Invalid end date. Use a valid calendar date in YYYY-MM-DD format.");
                return 2;
            }
            if (parsedUntil < since)
            {
                error.WriteLine("Invalid range: --until must be on or after --since.");
                return 2;
            }
            until = parsedUntil;
        }
        var range = new SourceRange(since, until);
        if (args[0] == "check")
        {
            WriteRange(output, range);
            output.WriteLine("Configuration check only: no accounts contacted, inventory fetched, or posts published.");
            output.WriteLine("SQLite mapping/journal and publishing are not implemented. Use dry-run for read-only inventory.");
            return 0;
        }

        IReadOnlyList<ConfirmedPair> pairs = [];
        if (options.TryGetValue("--confirmed-pairs", out var pairsPath))
        {
            try
            {
                pairs = ConfirmedPair.Read(pairsPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
            {
                error.WriteLine("Invalid or unreadable confirmed-pairs file. Expected a JSON array of valid instagramMediaId/facebookPostId string pairs. No decisions produced.");
                return 2;
            }
        }

        environment ??= Environment.GetEnvironmentVariable;
        var instagramId = environment("BACKSYNC_INSTAGRAM_ACCOUNT_ID");
        var pageId = environment("BACKSYNC_FACEBOOK_PAGE_ID");
        var instagramToken = environment("BACKSYNC_INSTAGRAM_TOKEN");
        var pageToken = environment("BACKSYNC_FACEBOOK_PAGE_TOKEN");
        if (!ValidId(instagramId) || !ValidId(pageId) || !ValidToken(instagramToken) || !ValidToken(pageToken))
        {
            error.WriteLine("Set valid local BACKSYNC_INSTAGRAM_ACCOUNT_ID, BACKSYNC_FACEBOOK_PAGE_ID, " +
                "BACKSYNC_INSTAGRAM_TOKEN and BACKSYNC_FACEBOOK_PAGE_TOKEN environment variables. Values are never echoed.");
            return 2;
        }

        using var ownedHttp = http is null ? new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) : null;
        var client = new GraphInventoryClient(http ?? ownedHttp!);
        try
        {
            var source = await client.ReadInstagramAsync(instagramId!, instagramToken!, range);
            var destination = await client.ReadFacebookAsync(pageId!, pageToken!);
            var confirmedPairs = new ConfirmedPairIndex(pairs, source, destination);
            var decisions = Reconciler.Reconcile(source, destination, confirmedPairs);
            WriteRange(output, range);
            output.WriteLine("Read-only dry run: complete Graph GET inventories read; no publishing, media downloads, or local writes.");
            foreach (var warning in confirmedPairs.Warnings)
                output.WriteLine($"WARNING: {warning}");
            foreach (var decision in decisions)
                output.WriteLine($"{decision.SourceId}\t{decision.Status}\t{decision.Evidence}");
            output.WriteLine($"Summary: {decisions.Count} selected; " +
                $"{decisions.Count(d => d.Status == "already present")} already present; " +
                $"{decisions.Count(d => d.Status == "candidate")} candidate; " +
                $"{decisions.Count(d => d.Status == "ambiguous")} ambiguous; " +
                $"{decisions.Count(d => d.Status == "unsupported")} unsupported.");
            output.WriteLine("Candidates mean no credible match found, NOT proved absent. Review before any future copying.");
            return 0;
        }
        catch (GraphReadException exception)
        {
            error.WriteLine(exception.Message);
            return 3;
        }
    }

    private static bool ValidId(string? value) =>
        !string.IsNullOrEmpty(value) && value.All(char.IsAsciiDigit);

    private static bool ValidToken(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '~' or '+' or '/' or '=');

    private static int Usage(TextWriter error)
    {
        error.WriteLine("Invalid arguments. Use: check|dry-run --since YYYY-MM-DD [--until YYYY-MM-DD] [dry-run only: --confirmed-pairs PATH]");
        return 2;
    }

    private static void WriteRange(TextWriter output, SourceRange range)
    {
        var afterUtc = range.Since.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        output.WriteLine($"Cutoff validated: Instagram timestamps must be strictly after {afterUtc.ToString("O", CultureInfo.InvariantCulture)}.");
        output.WriteLine(range.Until is { } until
            ? $"End date: include the full UTC day {until.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}."
            : "End date: open-ended.");
        output.WriteLine("Source dates never restrict the Facebook duplicate inventory.");
    }

    private static void WriteHelp(TextWriter output)
    {
        output.WriteLine("InstagramFacebookBackSync - read-only reconciliation (not an operational backfill tool)");
        output.WriteLine();
        output.WriteLine("Usage:");
        output.WriteLine("  check --since YYYY-MM-DD [--until YYYY-MM-DD]    Offline date validation.");
        output.WriteLine("  dry-run --since YYYY-MM-DD [--until YYYY-MM-DD]  Read-only Meta inventories and conservative duplicate report.");
        output.WriteLine("    [--confirmed-pairs PATH]                     Optional read-only JSON file of user-confirmed ID pairs.");
        output.WriteLine("  --help, -h                                     Show help.");
        output.WriteLine();
        output.WriteLine("--since is exclusive midnight UTC; --until includes the full UTC end day; omitted means open-ended.");
        output.WriteLine("Facebook inventory is always unrestricted by source dates.");
        output.WriteLine("dry-run requires local environment variables BACKSYNC_INSTAGRAM_ACCOUNT_ID, BACKSYNC_FACEBOOK_PAGE_ID,");
        output.WriteLine("BACKSYNC_INSTAGRAM_TOKEN and BACKSYNC_FACEBOOK_PAGE_TOKEN (Page token, not User token).");
        output.WriteLine("Never pass tokens as arguments. No publishing, database writes, or media downloads.");
        output.WriteLine("Exit codes: 0 success/help, 2 invalid configuration, 3 incomplete/failed Graph reads.");
    }
}
