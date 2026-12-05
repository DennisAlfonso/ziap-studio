using ZiapStudio.Core.Git;
using ZiapStudio.Services.Git;

namespace ZiapStudio.Services.Tests;

public sealed class GitCloneProgressModelTests
{
    private const long MB = 1024 * 1024;

    private static GitTransferProgress Down(long objects, long total, long bytes) =>
        new(GitTransferPhase.Downloading, objects, total, bytes, 0, 0);

    [Fact]
    public void BeforeTotalIsKnown_ShowsConnectingAndIndeterminate()
    {
        var model = new GitCloneProgressModel();
        model.Apply(Down(0, 0, 0), TimeSpan.Zero);
        Assert.True(model.IsIndeterminate);
        Assert.Contains("Connessione", model.Title);
    }

    [Fact]
    public void ShowsPercentSizeSpeedAndEta()
    {
        var model = new GitCloneProgressModel();
        model.Apply(Down(1000, 10000, 100 * MB), TimeSpan.FromSeconds(0));
        model.Apply(Down(2000, 10000, 200 * MB), TimeSpan.FromSeconds(5));

        Assert.False(model.IsIndeterminate);
        Assert.Equal(20, model.Percent, 3);
        Assert.Equal("20%", model.PercentText);
        Assert.Equal("200,0 MB di circa 1000,0 MB", model.SizeText);
        Assert.Equal("20,0 MB/s", model.SpeedText);   // 100 MB in 5 s
        Assert.Equal("Tempo rimasto: circa 40 s", model.EtaText); // 800 MB a 20 MB/s
    }

    [Fact]
    public void BelowFivePercent_DoesNotInventATotal()
    {
        var model = new GitCloneProgressModel();
        model.Apply(Down(100, 10000, 5 * MB), TimeSpan.FromSeconds(2));
        Assert.DoesNotContain("circa", model.SizeText);
        Assert.Contains("Stima", model.EtaText);
    }

    [Fact]
    public void AllObjectsReceived_ShowsVerificationInsteadOfEta()
    {
        var model = new GitCloneProgressModel();
        model.Apply(Down(9000, 10000, 900 * MB), TimeSpan.FromSeconds(10));
        model.Apply(Down(10000, 10000, 1000 * MB), TimeSpan.FromSeconds(12));
        Assert.Contains("Verifica", model.Title);
        Assert.Equal(string.Empty, model.EtaText);
    }

    [Fact]
    public void Checkout_ShowsFilesAndDisablesCancel()
    {
        var model = new GitCloneProgressModel();
        model.Apply(new GitTransferProgress(GitTransferPhase.CheckingOut, 0, 0, 0, 3500, 7000), TimeSpan.FromSeconds(60));
        Assert.Equal(50, model.Percent, 3);
        Assert.Equal("3.500 di 7.000 file", model.SizeText);
        Assert.False(model.CanCancel);
    }

    [Theory]
    [InlineData(500 * 1024, "500 KB")]
    [InlineData(200, "1 KB")]
    [InlineData(5 * MB, "5,0 MB")]
    [InlineData(1280 * MB, "1,25 GB")]
    public void FormatBytes_UsesItalianUnits(long bytes, string expected) =>
        Assert.Equal(expected, GitCloneProgressModel.FormatBytes(bytes));

    [Theory]
    [InlineData(0.2, "1 s")]
    [InlineData(45, "45 s")]
    [InlineData(130, "2 min 10 s")]
    [InlineData(7500, "2 h 5 min")]
    public void FormatDuration_IsReadable(double seconds, string expected) =>
        Assert.Equal(expected, GitCloneProgressModel.FormatDuration(TimeSpan.FromSeconds(seconds)));
}
