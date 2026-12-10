// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharpChartEngine.Middleware;
using Xunit;

namespace SkiaSharpChartEngine.Tests.Middleware;

public class RateLimitingMiddlewareTests
{
    private const string Client = "client-1";

    [Fact]
    public void CleanupExpiredBuckets_BucketActiveWithinLastHour_IsNotRemoved()
    {
        // Refill interval is longer than the test so only access time can keep the bucket alive.
        var time = new ManualTimeProvider();
        var policy = new RateLimitPolicy { MaxTokens = 10, RefillIntervalSeconds = 3600 };
        using var middleware = new RateLimitingMiddleware(NullLogger<RateLimitingMiddleware>.Instance, policy, time);

        middleware.AllowRequest(Client, out _).Should().BeTrue();

        time.Advance(TimeSpan.FromMinutes(30));
        middleware.AllowRequest(Client, out _).Should().BeTrue();

        time.Advance(TimeSpan.FromMinutes(40)); // 70 minutes since the last refill, 40 since the last access
        middleware.CleanupExpiredBuckets();

        middleware.GetRateLimitInfo(Client).Should().NotBeNull();
    }

    [Fact]
    public void CleanupExpiredBuckets_IdleBucket_IsRemoved()
    {
        var time = new ManualTimeProvider();
        using var middleware = new RateLimitingMiddleware(NullLogger<RateLimitingMiddleware>.Instance, null, time);

        middleware.AllowRequest(Client, out _).Should().BeTrue();

        time.Advance(TimeSpan.FromMinutes(61));
        middleware.CleanupExpiredBuckets();

        middleware.GetRateLimitInfo(Client).Should().BeNull();
    }

    [Fact]
    public void AllowRequest_AfterRefillIntervalElapses_ResetsTokens()
    {
        var time = new ManualTimeProvider();
        var policy = new RateLimitPolicy { MaxTokens = 2, RefillIntervalSeconds = 60 };
        using var middleware = new RateLimitingMiddleware(NullLogger<RateLimitingMiddleware>.Instance, policy, time);

        middleware.AllowRequest(Client, out _).Should().BeTrue();
        middleware.AllowRequest(Client, out _).Should().BeTrue();
        middleware.AllowRequest(Client, out _).Should().BeFalse();

        time.Advance(TimeSpan.FromSeconds(59));
        middleware.AllowRequest(Client, out _).Should().BeFalse();

        time.Advance(TimeSpan.FromSeconds(1));
        middleware.AllowRequest(Client, out var info).Should().BeTrue();

        info.Should().NotBeNull();
        info!.AvailableTokens.Should().Be(1);
        info.MaxTokens.Should().Be(2);
    }

    [Fact]
    public void Type_ImplementsIDisposable()
    {
        typeof(IDisposable).IsAssignableFrom(typeof(RateLimitingMiddleware)).Should().BeTrue();
    }

    /// <summary>
    /// Time source whose current instant only moves when the test advances it.
    /// </summary>
    private sealed class ManualTimeProvider : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan by) => _now = _now.Add(by);
    }
}
