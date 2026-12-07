using CasalPlanner.Application.Helpers;
using Xunit;

namespace CasalPlanner.Tests;

public class UrlSecurityHelperTests
{
    [Theory]
    [InlineData("http://localhost:5000/api")]
    [InlineData("http://127.0.0.1/admin")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("https://10.0.0.1/secret")]
    [InlineData("https://192.168.1.10/")]
    [InlineData("https://[::1]/")]
    [InlineData("file:///etc/passwd")]
    [InlineData("ftp://example.com/file")]
    [InlineData("")]
    public async Task IsSafePublicHttpUrlAsync_UnsafeOrNonPublic_ReturnsFalse(string url)
    {
        var safe = await UrlSecurityHelper.IsSafePublicHttpUrlAsync(url);
        Assert.False(safe);
    }

    [Fact]
    public async Task IsSafePublicHttpUrlAsync_RequireHttps_RejectsHttpIp()
    {
        var safe = await UrlSecurityHelper.IsSafePublicHttpUrlAsync("http://8.8.8.8/", requireHttps: true);
        Assert.False(safe);
    }

    [Fact]
    public async Task IsSafePublicHttpUrlAsync_PublicHttpsIp_ReturnsTrue()
    {
        var safe = await UrlSecurityHelper.IsSafePublicHttpUrlAsync("https://8.8.8.8/webhook", requireHttps: true);
        Assert.True(safe);
    }
}
