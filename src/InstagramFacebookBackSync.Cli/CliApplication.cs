using System.Globalization;

namespace InstagramFacebookBackSync.Cli;

public static class CliApplication
{
    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        if (args.Length == 0 || (args.Length == 1 && args[0] is "--help" or "-h"))
        {
            WriteHelp(output);
            return 0;
        }

        if (args.Length != 3 || args[0] != "check" || args[1] != "--since")
        {
            error.WriteLine("Invalid arguments. Use: check --since YYYY-MM-DD");
            return 2;
        }

        if (!DateOnly.TryParseExact(
                args[2], "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var cutoff))
        {
            error.WriteLine("Invalid cutoff. Use a valid calendar date in YYYY-MM-DD format.");
            return 2;
        }

        var afterUtc = cutoff.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        output.WriteLine($"Cutoff validated: Instagram timestamps must be strictly after {afterUtc.ToString("O", CultureInfo.InvariantCulture)}.");
        output.WriteLine("Configuration check only: no accounts contacted, inventory fetched, or posts published.");
        output.WriteLine("SQLite mapping/journal, reconciliation, dry-run planning, and publishing are not implemented.");
        return 0;
    }

    private static void WriteHelp(TextWriter output)
    {
        output.WriteLine("InstagramFacebookBackSync - bootstrap CLI (not an operational backfill tool)");
        output.WriteLine();
        output.WriteLine("Usage:");
        output.WriteLine("  check --since YYYY-MM-DD   Validate an exclusive UTC cutoff date.");
        output.WriteLine("  --help, -h                Show help.");
        output.WriteLine();
        output.WriteLine("No Meta API access, database writes, media downloads, or publishing are implemented.");
    }
}
