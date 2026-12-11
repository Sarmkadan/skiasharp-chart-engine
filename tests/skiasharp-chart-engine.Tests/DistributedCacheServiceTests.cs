// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using SkiaSharpChartEngine.Caching;
using Xunit;

namespace SkiaSharpChartEngine.Tests.Caching;

/// <summary>
/// Contains unit tests for the <see cref="DistributedCacheService"/> class,
/// covering expiration, priority-based eviction, size accounting and typed round-trips.
/// Expiry tests use millisecond TTLs because the cache reads <c>DateTime.UtcNow</c> directly.
/// </summary>
public class DistributedCacheServiceTests
{
    private readonly Mock<ILogger<DistributedCacheService>> _loggerMock = new();

    /// <summary>
    /// Many parallel Set calls on a small set of keys must leave the reported total size
    /// equal to the sum of the sizes of the entries that are actually live in the cache.
    /// </summary>
    [Fact]
    public async Task Set_ConcurrentWritesToSameKeys_TotalSizeMatchesLiveEntries()
    {
        // Arrange
        using var cache = new DistributedCacheService(_loggerMock.Object);
        var keys = Enumerable.Range(0, 4).Select(i => $"key-{i}").ToArray();

        // Act
        var writers = Enumerable.Range(0, 16).Select(writer => Task.Run(() =>
        {
            for (var i = 0; i < 300; i++)
            {
                var key = keys[(writer + i) % keys.Length];
                var payload = new string('x', 1 + ((writer * 31 + i * 7) % 512));
                cache.Set(key, payload);
            }
        })).ToArray();

        await Task.WhenAll(writers);

        // Assert
        var liveSizes = cache.GetMetadata().Select(m => m.SizeInBytes ?? 0).ToList();
        var statistics = cache.GetStatistics();

        liveSizes.Should().HaveCount(keys.Length);
        statistics.EntryCount.Should().Be(keys.Length);
        statistics.SizeInBytes.Should().Be(liveSizes.Sum());
        statistics.SizeInBytes.Should().BeGreaterThan(0);
    }

    /// <summary>
    /// An entry whose absolute expiration has passed must be reported as a miss.
    /// </summary>
    [Fact]
    public async Task TryGet_AfterAbsoluteExpiration_ReturnsMiss()
    {
        // Arrange
        using var cache = CreateCache();
        var policy = CachePolicy.Create(absoluteExpiration: TimeSpan.FromMilliseconds(50));
        cache.Set("key", new string('a', 10), policy);

        // Act
        await Task.Delay(150);
        var found = cache.TryGet<string>("key", out var value);

        // Assert
        found.Should().BeFalse();
        value.Should().BeNull();
    }

    /// <summary>
    /// Each successful read extends a sliding entry, so it survives beyond its idle window
    /// while it is being accessed, and expires once it has been idle for longer than that window.
    /// </summary>
    [Fact]
    public async Task TryGet_SlidingExpiration_ExtendsOnAccessAndExpiresAfterIdle()
    {
        // Arrange
        using var cache = CreateCache();
        var policy = CachePolicy.Create(
            absoluteExpiration: TimeSpan.FromSeconds(30),
            slidingExpiration: TimeSpan.FromMilliseconds(300));
        cache.Set("key", new string('a', 10), policy);

        // Act & Assert: total access span (400ms) exceeds the sliding window (300ms), yet every read hits
        for (var i = 0; i < 4; i++)
        {
            await Task.Delay(100);
            cache.TryGet<string>("key", out _).Should().BeTrue();
        }

        // Idle for longer than the sliding window
        await Task.Delay(500);
        cache.TryGet<string>("key", out _).Should().BeFalse();
    }

    /// <summary>
    /// When the cache is over its size limit, lower-priority entries are evicted first,
    /// even if a higher-priority entry was accessed less recently.
    /// </summary>
    [Fact]
    public void Set_OverCapacity_EvictsLowerPriorityEntriesFirst()
    {
        // Arrange: each serialized 40-char string is 42 bytes; the limit fits two of them
        using var cache = CreateCache(maxSizeBytes: 100);
        var payload = new string('a', 40);
        var sizeOfPayload = SerializedSize(payload);

        cache.Set("high-older", payload, new CachePolicy { Priority = CachePriority.High });
        cache.Set("low", payload, new CachePolicy { Priority = CachePriority.Low });

        // Act: the third entry does not fit, so one entry must be evicted
        cache.Set("high-newer", payload, new CachePolicy { Priority = CachePriority.High });

        // Assert
        cache.TryGet<string>("low", out _).Should().BeFalse();
        cache.TryGet<string>("high-older", out _).Should().BeTrue();
        cache.TryGet<string>("high-newer", out _).Should().BeTrue();
        cache.GetStatistics().SizeInBytes.Should().Be(sizeOfPayload * 2);
    }

    /// <summary>
    /// Overwriting a key replaces its size instead of adding to it.
    /// </summary>
    [Fact]
    public void Set_OverwriteExistingKey_ReplacesTrackedSize()
    {
        // Arrange
        using var cache = CreateCache();
        var replacement = new string('b', 10);
        cache.Set("key", new string('a', 40));

        // Act
        cache.Set("key", replacement);

        // Assert
        var statistics = cache.GetStatistics();
        statistics.EntryCount.Should().Be(1);
        statistics.SizeInBytes.Should().Be(SerializedSize(replacement));
    }

    /// <summary>
    /// Removing a key subtracts exactly that entry's size and makes it unreadable.
    /// </summary>
    [Fact]
    public void Remove_ExistingKey_DecreasesTrackedSize()
    {
        // Arrange
        using var cache = CreateCache();
        var kept = new string('b', 10);
        cache.Set("removed", new string('a', 40));
        cache.Set("kept", kept);

        // Act
        cache.Remove("removed");

        // Assert
        var statistics = cache.GetStatistics();
        statistics.EntryCount.Should().Be(1);
        statistics.SizeInBytes.Should().Be(SerializedSize(kept));
        cache.TryGet<string>("removed", out _).Should().BeFalse();
    }

    /// <summary>
    /// A stored object comes back with the same property values after the serializer round-trip.
    /// </summary>
    [Fact]
    public void TryGet_TypedValue_RoundTripsThroughSerializer()
    {
        // Arrange
        using var cache = CreateCache();
        var original = new CachedChartInfo { Name = "revenue-2026", Points = 42 };
        cache.Set("info", original);

        // Act
        var found = cache.TryGet<CachedChartInfo>("info", out var restored);

        // Assert
        found.Should().BeTrue();
        restored.Should().NotBeNull();
        restored!.Name.Should().Be(original.Name);
        restored.Points.Should().Be(original.Points);
    }

    private DistributedCacheService CreateCache(long maxSizeBytes = 100_000_000) =>
        new(_loggerMock.Object, maxSizeBytes);

    private static int SerializedSize<T>(T value) =>
        Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(value));

    /// <summary>
    /// Simple payload type used to verify typed round-trips through the cache serializer.
    /// </summary>
    public sealed class CachedChartInfo
    {
        public string Name { get; set; } = string.Empty;
        public int Points { get; set; }
    }
}
