using ZiapStudio.Services.Diagnostics;

namespace ZiapStudio.Services.Tests;

public sealed class StudioDiagnosticLogTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ziap-diagnostics-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void ReportContainsVersionHresultInnerExceptionAndRecentOperation()
    {
        var log = new StudioDiagnosticLog(_root, "0.3.3", 6);
        log.Record("Git.PrepareRemoteResetAsync.Start");
        var error = new InvalidOperationException("outer", new IOException("inner"));

        var path = log.WriteException(error, "WinUI.UnhandledException");

        Assert.NotNull(path);
        var text = File.ReadAllText(path);
        Assert.Contains("0.3.3", text);
        Assert.Contains("build 6", text);
        Assert.Contains("0x80131509", text);
        Assert.Contains("Git.PrepareRemoteResetAsync.Start", text);
        Assert.Contains("outer", text);
        Assert.Contains("inner", text);
        Assert.Contains("WinUI.UnhandledException", text);
    }

    [Fact]
    public void FailureToWriteDoesNotThrowOrHideTheOriginalFailure()
    {
        Directory.CreateDirectory(_root);
        var blocked = Path.Combine(_root, "not-a-folder");
        File.WriteAllText(blocked, "file");
        var log = new StudioDiagnosticLog(blocked, "0.3.3", 6);
        log.Record("operation");
        Assert.Null(log.WriteException(new InvalidOperationException("original"), "test"));
    }

    [Theory]
    [InlineData("Authorization: Bearer abc.xyz.123", "abc.xyz.123")]
    [InlineData("https://example.invalid/?access_token=secret123&mode=read", "secret123")]
    [InlineData("https://example.invalid/?X-Goog-Signature=secret123", "secret123")]
    [InlineData("token=secret123", "secret123")]
    [InlineData("ghs_secrettoken", "ghs_secrettoken")]
    [InlineData("github_pat_secrettoken", "github_pat_secrettoken")]
    [InlineData("-----BEGIN PRIVATE KEY-----\nsecret123\n-----END PRIVATE KEY-----", "secret123")]
    public void CredentialsAreRedactedFromSessionAndException(string message, string secret)
    {
        var log = new StudioDiagnosticLog(_root, "0.3.3", 6);
        log.Record(message);
        var path = log.WriteException(new Exception(message), "test");
        Assert.DoesNotContain(secret, File.ReadAllText(log.SessionPath));
        Assert.DoesNotContain(secret, File.ReadAllText(path!));
        Assert.Contains("redacted", File.ReadAllText(path!));
    }

    [Fact]
    public void ReportsAreUniqueAndKeepOnlyRecentBreadcrumbs()
    {
        var log = new StudioDiagnosticLog(_root, "0.3.3", 6);
        for (var i = 0; i < 50; i++) log.Record($"Operation.{i:D3}");
        var first = log.WriteException(new Exception("first"), "test");
        var second = log.WriteException(new Exception("second"), "test");
        Assert.NotEqual(first, second);
        Assert.DoesNotContain("Operation.000", File.ReadAllText(first!));
        Assert.Contains("Operation.049", File.ReadAllText(first!));
    }

    [Fact]
    public void FirstChanceCaptureIsBoundedAndOnlyRecordsTheTargetExceptionType()
    {
        var log = new StudioDiagnosticLog(_root, "0.3.3", 6);
        Assert.Null(log.WriteFirstChance(new IOException("not targeted")));
        for (var i = 0; i < 20; i++) log.WriteFirstChance(new InvalidOperationException("failure " + i));
        var reports = Directory.GetFiles(_root, "firstchance-*.log");
        Assert.Equal(8, reports.Length);
        Assert.Contains(reports, path => File.ReadAllText(path).Contains("failure 19"));
        Assert.All(reports, path => Assert.Contains("può essere gestita", File.ReadAllText(path)));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }
}
