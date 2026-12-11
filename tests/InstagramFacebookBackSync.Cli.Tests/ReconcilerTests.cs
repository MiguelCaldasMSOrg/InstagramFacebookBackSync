using System.Globalization;

namespace InstagramFacebookBackSync.Cli.Tests;

[TestClass]
public sealed class ReconcilerTests
{
    private static readonly DateTimeOffset SourceTime = DateTimeOffset.Parse("2024-01-02T12:00:00Z");
    private static InstagramMedia Photo(string id = "11") =>
        new(id, SourceTime, "IMAGE", "synthetic caption", "https://www.instagram.com/p/Synthetic_1/",
            "https://example.invalid/photo", []);

    [TestMethod]
    public void StrongLookingSignals_AreStillAmbiguous_NotConfirmedCopies()
    {
        var destination = new FacebookPost("2_21", SourceTime, " synthetic   caption ",
            [new("photo", "https://instagram.com/p/Synthetic_1/?tracking=x", "https://example.invalid/photo", [])]);
        var decision = Reconciler.Reconcile([Photo()], [destination]).Single();
        Assert.AreEqual("ambiguous", decision.Status);
        StringAssert.Contains(decision.Evidence, "Instagram permalink");
        StringAssert.Contains(decision.Evidence, "normalized caption");
        StringAssert.Contains(decision.Evidence, "same media URL");
        StringAssert.Contains(decision.Evidence, "same publication instant");
    }

    [TestMethod]
    public void LinkShareOutsideSourceDates_IsAmbiguous_NotAnAlreadyPresentCopy()
    {
        var destination = new FacebookPost("2_21", SourceTime.AddYears(2),
            "See https://www.instagram.com/p/Synthetic_1/", [new("share", null, null, [])]);
        Assert.AreEqual("ambiguous", Reconciler.Reconcile([Photo()], [destination]).Single().Status);
    }

    [TestMethod]
    public void UnmatchedPhoto_IsCandidate_NotProvedAbsent()
    {
        var decision = Reconciler.Reconcile([Photo()], []).Single();
        Assert.AreEqual("candidate", decision.Status);
        StringAssert.Contains(decision.Evidence, "NOT proved absent");
    }

    [TestMethod]
    public void AllPhotoCarousel_WithOnlyOneMatchingChild_IsAmbiguous()
    {
        var source = Photo() with { MediaType = "CAROUSEL_ALBUM", Children = [Photo("111"), Photo("112")] };
        var destination = new FacebookPost("2_21", SourceTime.AddYears(1), null,
            [new("album", null, null, [new("photo", null, Photo().MediaUrl, [])])]);
        var decision = Reconciler.Reconcile([source], [destination]).Single();
        Assert.AreEqual("ambiguous", decision.Status);
        StringAssert.Contains(decision.Evidence, "complete carousel");
    }

    [TestMethod]
    public void UnsupportedMedia_AreExplicit_RegardlessOfMatches()
    {
        var records = new[]
        {
            Photo() with { MediaType = "VIDEO" },
            Photo() with { MediaType = "STORY" },
            Photo() with { MediaType = "CAROUSEL_ALBUM" },
            Photo() with { MediaType = "CAROUSEL_ALBUM", Children = [Photo(), Photo() with { MediaType = "VIDEO" }] }
        };
        Assert.IsTrue(Reconciler.Reconcile(records, []).All(decision => decision.Status == "unsupported"));
    }

    [TestMethod]
    [DataRow("photo")]
    [DataRow("album")]
    [DataRow("unknown")]
    public void OpaqueFacebookAttachments_BlockUnmatchedCandidates(string type)
    {
        var post = new FacebookPost("2_21", SourceTime.AddYears(1), null, [new(type, null, null, [])]);
        Assert.AreEqual("ambiguous", Reconciler.Reconcile([Photo()], [post]).Single().Status);
    }

    [TestMethod]
    public void UnrelatedReadablePhoto_DoesNotMatchBySharedCdnPathOrDateAlone()
    {
        var post = new FacebookPost("2_21", SourceTime.AddHours(1), "different caption",
            [new("photo", null, "https://example.invalid/another-photo", [])]);
        Assert.AreEqual("candidate", Reconciler.Reconcile([Photo()], [post]).Single().Status);
    }

    [TestMethod]
    public void MissingSourcePhotoEvidence_IsAmbiguous_NotCandidate()
    {
        var records = new[]
        {
            Photo() with { MediaUrl = null },
            Photo() with { Permalink = null },
            Photo() with { MediaType = "CAROUSEL_ALBUM", Children = [Photo() with { MediaUrl = null }] }
        };
        Assert.IsTrue(Reconciler.Reconcile(records, []).All(decision => decision.Status == "ambiguous"));
    }

    [TestMethod]
    [DataRow("2025-01-15T23:30:45Z", "2025-01-16T01:30:45.0000000+02:00")]
    [DataRow("2025-07-15T23:30:45Z", "2025-07-16T02:30:45.0000000+03:00")]
    public void FacebookReference_UsesPostDateOffsetAndDst_Invariantly(string instant, string expectedLocalTime)
    {
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2020, 1, 1), new DateTime(2030, 12, 31), TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 11, 1));
        var zone = TimeZoneInfo.CreateCustomTimeZone(
            "Synthetic", TimeSpan.FromHours(2), "Synthetic", "Synthetic Standard", "Synthetic Daylight", [rule]);
        var post = new FacebookPost("2_21", DateTimeOffset.Parse(instant, CultureInfo.InvariantCulture), null, []);
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("th-TH");
            Assert.AreEqual($"Facebook post 2_21 (created_time local: {expectedLocalTime})",
                post.FormatReportReference(zone));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }
}
