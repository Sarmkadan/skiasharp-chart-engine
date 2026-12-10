// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using SkiaSharpChartEngine.Caching;
using Xunit;

namespace SkiaSharpChartEngine.Tests.Caching;

/// <summary>
/// Contains unit tests for the <see cref="DistributedCacheService"/> class,
/// focusing on size accounting under concurrent writes.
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
}
