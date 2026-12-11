using System.Globalization;

namespace InstagramFacebookBackSync.Cli.Tests;

[TestClass]
public sealed class ConfirmedPairTests
{
    private static readonly DateTimeOffset Time = DateTimeOffset.Parse("2024-01-02T00:00:00Z");
    private static readonly InstagramMedia Source = new("11", Time, "IMAGE", null,
        "https://www.instagram.com/p/Synthetic_1/", "https://example.invalid/photo", []);
    private static readonly FacebookPost Post = new("2_21", Time.AddYears(1), null, []);

    [TestMethod]
    public void ConfirmedPair_ToFetchedPost_IsAlreadyPresent_RegardlessOfDates()
    {
        var index = new ConfirmedPairIndex([new("11", "2_21")], [Source], [Post]);
        var decision = Reconciler.Reconcile([Source], [Post], index).Single();
        Assert.AreEqual("already present", decision.Status);
        StringAssert.Contains(decision.Evidence, "User-confirmed ID pair");
        Assert.IsEmpty(index.Warnings);
    }

    [TestMethod]
    public void StalePair_IsAmbiguousAndWarned_NotCandidate()
    {
        var index = new ConfirmedPairIndex([new("11", "2_99")], [Source], [Post]);
        Assert.AreEqual("ambiguous", Reconciler.Reconcile([Source], [Post], index).Single().Status);
        StringAssert.Contains(index.Warnings.Single(), "stale, inaccessible, or wrong Page");
    }

    [TestMethod]
    public void MultipleDestinationsForSource_InvalidateEvenFetchedPair()
    {
        var index = new ConfirmedPairIndex([new("11", "2_21"), new("11", "2_22")], [Source], [Post]);
        Assert.AreEqual("ambiguous", Reconciler.Reconcile([Source], [Post], index).Single().Status);
        Assert.IsEmpty(index.Matches);
        Assert.IsTrue(index.Warnings.Any(warning => warning.Contains("conflicting")));
        var localTime = Post.Timestamp.ToLocalTime();
        StringAssert.Contains(index.Warnings[0], $"Facebook post 2_21 (created_time local: {localTime.ToString("O", CultureInfo.InvariantCulture)})");
        StringAssert.Contains(index.Warnings[1], "Facebook post 2_22");
        Assert.DoesNotContain("created_time", index.Warnings[1]);
    }

    [TestMethod]
    public void DestinationReusedByUnselectedSource_IsConflict_NotConfirmedMatch()
    {
        var index = new ConfirmedPairIndex([new("11", "2_21"), new("12", "2_21")], [Source], [Post]);
        Assert.AreEqual("ambiguous", Reconciler.Reconcile([Source], [Post], index).Single().Status);
        Assert.IsTrue(index.Warnings.Any(warning => warning.Contains("not in the selected")));
    }

    [TestMethod]
    public void IdenticalRepeatedPairs_AreExplicitlyFlagged_NotSilentlyAccepted()
    {
        var index = new ConfirmedPairIndex([new("11", "2_21"), new("11", "2_21")], [Source], [Post]);
        Assert.AreEqual("ambiguous", Reconciler.Reconcile([Source], [Post], index).Single().Status);
        Assert.IsTrue(index.Warnings.Any(warning => warning.Contains("duplicate")));
    }

    [TestMethod]
    public void PairForUnselectedSource_IsNotApplied_AndWarned()
    {
        var index = new ConfirmedPairIndex([new("12", "2_21")], [Source], [Post]);
        Assert.AreEqual("candidate", Reconciler.Reconcile([Source], [Post], index).Single().Status);
        StringAssert.Contains(index.Warnings.Single(), "possibly outside the source range");
    }

    [TestMethod]
    [DataRow("""null""")]
    [DataRow("""[null]""")]
    [DataRow("""[{"instagramMediaId":"11"}]""")]
    [DataRow("""[{"instagramMediaId":"11","facebookPostId":null}]""")]
    [DataRow("""[{"instagramMediaId":"bad\nid","facebookPostId":"2_21"}]""")]
    [DataRow("""[{"instagramMediaId":"11","facebookPostId":"__"}]""")]
    [DataRow("""[{"instagramMediaId":"11","facebookPostId":"2_21","unknown":"typo"}]""")]
    [DataRow("""[{"instagramMediaId":"11","instagramMediaId":"12","facebookPostId":"2_21"}]""")]
    public async Task InvalidPairFile_StopsBeforeEnvironmentOrNetwork_WithoutChangingFile(string json)
    {
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, json);
            using var output = new StringWriter();
            using var error = new StringWriter();
            Assert.AreEqual(2, await CliApplication.RunAsync(
                ["dry-run", "--since", "2024-01-01", "--confirmed-pairs", path], output, error,
                _ => throw new AssertFailedException("Invalid file must stop before environment lookup.")));
            Assert.AreEqual("", output.ToString());
            StringAssert.Contains(error.ToString(), "Invalid or unreadable confirmed-pairs file");
            Assert.AreEqual(json, await File.ReadAllTextAsync(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public void ValidPairFile_IsReadWithoutModification()
    {
        const string json = """[{"instagramMediaId":"11","facebookPostId":"2_21"}]""";
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, json);
            CollectionAssert.AreEqual(new[] { new ConfirmedPair("11", "2_21") }, ConfirmedPair.Read(path).ToArray());
            Assert.AreEqual(json, File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
