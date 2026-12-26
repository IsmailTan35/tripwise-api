using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using TripWise.Api.Common.RateLimiting;

namespace TripWise.UnitTests.Auth;

public sealed class AuthRateLimiterPolicyTests
{
    [Fact]
    public void Partition_is_per_endpoint_and_per_client_ip()
    {
        var policy = new AuthRateLimiterPolicy(Options.Create(new AuthRateLimitOptions()));

        var login = policy.GetPartition(Request("/api/auth/login", "10.0.0.1")).PartitionKey;

        Assert.Equal(login, policy.GetPartition(Request("/api/auth/LOGIN", "10.0.0.1")).PartitionKey);
        Assert.NotEqual(login, policy.GetPartition(Request("/api/auth/refresh", "10.0.0.1")).PartitionKey);
        Assert.NotEqual(login, policy.GetPartition(Request("/api/auth/login", "10.0.0.2")).PartitionKey);
    }

    [Fact]
    public void Disabled_policy_puts_every_request_in_one_unlimited_partition()
    {
        var policy = new AuthRateLimiterPolicy(Options.Create(new AuthRateLimitOptions { Enabled = false }));

        var first = policy.GetPartition(Request("/api/auth/login", "10.0.0.1"));
        var second = policy.GetPartition(Request("/api/auth/refresh", "10.0.0.2"));

        Assert.Equal(first.PartitionKey, second.PartitionKey);
    }

    [Fact]
    public async Task Limiter_allows_the_configured_number_of_requests_per_window()
    {
        var policy = new AuthRateLimiterPolicy(Options.Create(new AuthRateLimitOptions { PermitLimit = 2, WindowSeconds = 300 }));
        var partition = policy.GetPartition(Request("/api/auth/login", "10.0.0.1"));

        using var limiter = partition.Factory(partition.PartitionKey);

        using var first = await limiter.AcquireAsync(1, TestContext.Current.CancellationToken);
        using var second = await limiter.AcquireAsync(1, TestContext.Current.CancellationToken);
        using var third = await limiter.AcquireAsync(1, TestContext.Current.CancellationToken);

        Assert.True(first.IsAcquired);
        Assert.True(second.IsAcquired);
        Assert.False(third.IsAcquired);
    }

    private static DefaultHttpContext Request(string path, string ip)
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Connection.RemoteIpAddress = IPAddress.Parse(ip);
        return context;
    }
}
