namespace InstagramFacebookBackSync.Cli.Tests;

[TestClass]
public sealed class CliApplicationTests
{
    [TestMethod]
    public void Check_ValidLeapDay_ReportsExclusiveUtcCutoffWithoutClaimingBackfill()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = CliApplication.Run(["check", "--since", "2024-02-29"], output, error);

        Assert.AreEqual(0, exitCode);
        StringAssert.Contains(output.ToString(), "strictly after 2024-02-29T00:00:00.0000000Z");
        StringAssert.Contains(output.ToString(), "no accounts contacted");
        StringAssert.Contains(output.ToString(), "are not implemented");
        Assert.AreEqual(string.Empty, error.ToString());
    }

    [TestMethod]
    [DataRow("2023-02-29")]
    [DataRow("2024-13-01")]
    [DataRow("01/02/2024")]
    [DataRow("2024-2-1")]
    [DataRow("2024-01-01T00:00:00Z")]
    [DataRow("")]
    public void Check_InvalidDate_ReturnsUsageError(string date)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        var exitCode = CliApplication.Run(["check", "--since", date], output, error);

        Assert.AreEqual(2, exitCode);
        StringAssert.Contains(error.ToString(), "Invalid cutoff");
        Assert.AreEqual(string.Empty, output.ToString());
    }

    [TestMethod]
    [DataRow(new string[] { "publish" })]
    [DataRow(new string[] { "check", "--since" })]
    [DataRow(new string[] { "check", "--since", "2024-01-01", "--publish" })]
    [DataRow(new string[] { "check", "--cutoff", "2024-01-01" })]
    public void UnknownOrIncompleteArguments_ReturnUsageError(string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        Assert.AreEqual(2, CliApplication.Run(args, output, error));
        StringAssert.Contains(error.ToString(), "Invalid arguments");
        Assert.AreEqual(string.Empty, output.ToString());
    }

    [TestMethod]
    [DataRow(new string[] { })]
    [DataRow(new string[] { "--help" })]
    [DataRow(new string[] { "-h" })]
    public void Help_ExplainsBootstrapLimitations(string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        Assert.AreEqual(0, CliApplication.Run(args, output, error));
        StringAssert.Contains(output.ToString(), "not an operational backfill tool");
        Assert.AreEqual(string.Empty, error.ToString());
    }
}
