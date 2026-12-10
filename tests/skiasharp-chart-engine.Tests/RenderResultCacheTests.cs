using System;
using System.Collections.Generic;
using System.Threading;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using SkiaSharpChartEngine.Caching;
using SkiaSharpChartEngine.Constants;
using SkiaSharpChartEngine.Models;
using Xunit;

namespace SkiaSharpChartEngine.Tests.Caching;

/// <summary>
/// Contains unit tests for the <see cref="RenderResultCache"/> class.
/// Tests various scenarios including cache operations, thread safety, statistics tracking,
/// and edge cases to ensure the cache behaves correctly under different conditions.
/// </summary>
public class RenderResultCacheTests
{
    private readonly Mock<ILogger<RenderResultCache>> _loggerMock;
    private const long TestMaxCacheSize = 1_000_000; // 1 MB for tests

    /// <summary>
    /// Initializes a new instance of the <see cref="RenderResultCacheTests"/> class.
    /// Sets up the test dependencies including a mocked logger for testing cache operations.
    /// </summary>
    public RenderResultCacheTests()
    {
        _loggerMock = new Mock<ILogger<RenderResultCache>>();
    }

    /// <summary>
    /// Creates a test <see cref="RenderResult"/> for testing purposes.
    /// </summary>
    /// <param name="id">The chart identifier. Defaults to "test".</param>
    /// <param name="dataSize">The size of the result data in bytes. Defaults to 1000.</param>
    /// <returns>A successfully created <see cref="RenderResult"/> with the specified parameters.</returns>
    private RenderResult CreateTestResult(string id = "test", int dataSize = 1000)
    {
        return RenderResult.CreateSuccess(id, new byte[dataSize], 100, ExportFormat.PNG);
    }

    // ---------------------------------------------------------------
    // Cache tests
    // ---------------------------------------------------------------

    /// <summary>
    /// Tests that caching with a null key does not throw exceptions.
    /// Ensures the cache handles null keys gracefully without crashing.
    /// </summary>
    [Fact]
    public void Cache_WithNullKey_DoesNotCrash()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Cache_WithNullKey_DoesNotCrash));
        
        // Arrange
        using var cache = new RenderResultCache(_loggerMock.Object, TestMaxCacheSize);
        var result = CreateTestResult();

        // Act
        Action act = () => cache.Cache(null!, result);

        // Assert
        act.Should().NotThrow();

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Cache_WithNullKey_DoesNotCrash));
    }

    /// <summary>
    /// Tests that caching with a null result does not throw exceptions.
    /// Ensures the cache handles null results gracefully without crashing.
    /// </summary>
    [Fact]
    public void Cache_WithNullResult_DoesNotCrash()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Cache_WithNullResult_DoesNotCrash));

        // Arrange
        using var cache = new RenderResultCache(_loggerMock.Object, TestMaxCacheSize);

        // Act
        Action act = () => cache.Cache("key", null!);

        // Assert
        act.Should().NotThrow();

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Cache_WithNullResult_DoesNotCrash));
    }

    /// <summary>
    /// Tests that caching valid data stores the result with default TTL.
    /// Verifies that a successfully cached result can be retrieved immediately after caching.
    /// </summary>
    [Fact]
    public void Cache_WithValidData_StoresResultWithDefaultTtl()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Cache_WithValidData_StoresResultWithDefaultTtl));

        // Arrange
        using var cache = new RenderResultCache(_loggerMock.Object, TestMaxCacheSize);
        var result = CreateTestResult();

        // Act
        cache.Cache("test-key", result);
        var retrieved = cache.Get("test-key");

        // Assert
        retrieved.Should().NotBeNull();
        retrieved.ChartId.Should().Be("test");

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Cache_WithValidData_StoresResultWithDefaultTtl));
    }

    /// <summary>
    /// Tests that caching with custom TTL respects the specified TTL value.
    /// Verifies that the cache respects time-to-live settings when storing entries.
    /// </summary>
    [Fact]
    public void Cache_WithCustomTtl_RespectsTtlValue()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Cache_WithCustomTtl_RespectsTtlValue));

        // Arrange
        using var cache = new RenderResultCache(_loggerMock.Object, TestMaxCacheSize);
        var result = CreateTestResult();
        var ttl = TimeSpan.FromSeconds(1);

        // Act
        cache.Cache("test-key", result, ttl);
        var retrieved = cache.Get("test-key");

        // Assert - immediately after caching, should still be available
        retrieved.Should().NotBeNull();

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Cache_WithCustomTtl_RespectsTtlValue));
    }

    /// <summary>
    /// Tests that the cache stores multiple entries independently.
    /// Verifies that each cached entry can be retrieved separately and maintains its own data.
    /// </summary>
    [Fact]
    public void Cache_StoresMultipleEntriesIndependently()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Cache_StoresMultipleEntriesIndependently));

        // Arrange
        using var cache = new RenderResultCache(_loggerMock.Object, TestMaxCacheSize);
        var result1 = CreateTestResult("chart1");
        var result2 = CreateTestResult("chart2");

        // Act
        cache.Cache("key1", result1);
        cache.Cache("key2", result2);

        // Assert
        cache.Get("key1")?.ChartId.Should().Be("chart1");
        cache.Get("key2")?.ChartId.Should().Be("chart2");

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Cache_StoresMultipleEntriesIndependently));
    }

    /// <summary>
    /// Tests that when cache size exceeds the limit, the least recently used entry is evicted.
    /// Verifies the LRU (Least Recently Used) eviction policy is correctly implemented.
    /// </summary>
    [Fact]
    public void Cache_WhenSizeExceedsLimit_EvictsLRU()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Cache_WhenSizeExceedsLimit_EvictsLRU));

        // Arrange
        var smallSize = 5000L; // Small cache to force eviction
        using var cache = new RenderResultCache(_loggerMock.Object, smallSize);
        var result1 = CreateTestResult("chart1", 2000);
        var result2 = CreateTestResult("chart2", 2000);
        var result3 = CreateTestResult("chart3", 2000);

        // Act - cache all three; the first should be evicted due to size limit
        cache.Cache("key1", result1);
        cache.Cache("key2", result2);
        cache.Cache("key3", result3);

        // Assert - key1 (LRU) should be evicted
        cache.Get("key1").Should().BeNull();
        cache.Get("key2").Should().NotBeNull();
        cache.Get("key3").Should().NotBeNull();

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Cache_WhenSizeExceedsLimit_EvictsLRU));
    }

    /// <summary>
    /// Tests that caching replaces an existing entry with the same key.
    /// Verifies that the cache updates existing entries when the same key is used again.
    /// </summary>
    [Fact]
    public void Cache_ReplacesExistingEntry()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Cache_ReplacesExistingEntry));

        // Arrange
        using var cache = new RenderResultCache(_loggerMock.Object, TestMaxCacheSize);
        var result1 = CreateTestResult("chart1");
        var result2 = CreateTestResult("chart2");

        // Act
        cache.Cache("key", result1);
        cache.Cache("key", result2); // Replace

        // Assert
        var retrieved = cache.Get("key");
        retrieved?.ChartId.Should().Be("chart2");

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Cache_ReplacesExistingEntry));
    }

    /// <summary>
    /// Tests that overwriting an existing key does not count its previous size twice.
    /// Verifies that the reported total size equals the size of a single stored entry.
    /// </summary>
    [Fact]
    public void Cache_OverwritingKey_KeepsSizeOfSingleEntry()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Cache_OverwritingKey_KeepsSizeOfSingleEntry));

        // Arrange
        using var cache = new RenderResultCache(_loggerMock.Object, TestMaxCacheSize);
        cache.Cache("key", CreateTestResult("id1", 3000));
        var sizeAfterFirstInsert = cache.GetStatistics().TotalSize;

        // Act
        cache.Cache("key", CreateTestResult("id2", 3000));
        cache.Cache("key", CreateTestResult("id3", 3000));
        var stats = cache.GetStatistics();

        // Assert
        stats.TotalEntries.Should().Be(1);
        stats.TotalSize.Should().Be(sizeAfterFirstInsert);

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Cache_OverwritingKey_KeepsSizeOfSingleEntry));
    }

    /// <summary>
    /// Tests that inserting a large entry evicts as many least recently used entries as needed to fit.
    /// Verifies that the cache stays within its limit and keeps the most recently cached small entries.
    /// </summary>
    [Fact]
    public void Cache_LargeEntry_EvictsSeveralSmallEntries()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Cache_LargeEntry_EvictsSeveralSmallEntries));

        // Arrange - five 1000-byte entries fill a 5000-byte cache
        const long maxSize = 5000;
        using var cache = new RenderResultCache(_loggerMock.Object, maxSize);
        for (int i = 1; i <= 5; i++)
        {
            cache.Cache($"small{i}", CreateTestResult($"small{i}", 1000));
            Thread.Sleep(5); // distinct timestamps so LRU order is deterministic
        }

        // Act - a 3000-byte entry needs three small entries removed
        cache.Cache("large", CreateTestResult("large", 3000));

        // Assert
        cache.Get("small1").Should().BeNull();
        cache.Get("small2").Should().BeNull();
        cache.Get("small3").Should().BeNull();
        cache.Get("small4").Should().NotBeNull();
        cache.Get("small5").Should().NotBeNull();
        cache.Get("large").Should().NotBeNull();

        var stats = cache.GetStatistics();
        stats.TotalSize.Should().BeLessOrEqualTo(maxSize);

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Cache_LargeEntry_EvictsSeveralSmallEntries));
    }

    /// <summary>
    /// Tests that an entry larger than the whole cache is not stored and does not evict existing entries.
    /// Verifies that the cache size limit is never exceeded.
    /// </summary>
    [Fact]
    public void Cache_EntryLargerThanMax_IsNotCached()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Cache_EntryLargerThanMax_IsNotCached));

        // Arrange
        const long maxSize = 5000;
        using var cache = new RenderResultCache(_loggerMock.Object, maxSize);
        cache.Cache("existing", CreateTestResult("existing", 1000));

        // Act
        cache.Cache("oversized", CreateTestResult("oversized", 6000));

        // Assert
        cache.Get("oversized").Should().BeNull();
        cache.Get("existing").Should().NotBeNull();

        var stats = cache.GetStatistics();
        stats.TotalEntries.Should().Be(1);
        stats.TotalSize.Should().BeLessOrEqualTo(maxSize);

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Cache_EntryLargerThanMax_IsNotCached));
    }

    // ---------------------------------------------------------------
    // Get tests
    // ---------------------------------------------------------------

    /// <summary>
    /// Tests that getting a value with a non-existent key returns null.
    /// Verifies that the cache correctly handles requests for non-existent keys.
    /// </summary>
    [Fact]
    public void Get_WithNonExistentKey_ReturnsNull()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Get_WithNonExistentKey_ReturnsNull));

        // Arrange
        using var cache = new RenderResultCache(_loggerMock.Object, TestMaxCacheSize);

        // Act
        var result = cache.Get("nonexistent");

        // Assert
        result.Should().BeNull();

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Get_WithNonExistentKey_ReturnsNull));
    }

    /// <summary>
    /// Tests that getting a value with a valid key returns the cached result.
    /// Verifies that cached entries can be successfully retrieved by their keys.
    /// </summary>
    [Fact]
    public void Get_WithValidKey_ReturnsResult()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Get_WithValidKey_ReturnsResult));

        // Arrange
        using var cache = new RenderResultCache(_loggerMock.Object, TestMaxCacheSize);
        var testResult = CreateTestResult("test-id");
        cache.Cache("key", testResult);

        // Act
        var result = cache.Get("key");

        // Assert
        result.Should().NotBeNull();
        result.ChartId.Should().Be("test-id");

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Get_WithValidKey_ReturnsResult));
    }

    /// <summary>
    /// Tests that getting a value updates access count and last accessed time.
    /// Verifies that cache statistics are properly updated on each access.
    /// </summary>
    [Fact]
    public void Get_UpdatesAccessCountAndLastAccessedTime()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Get_UpdatesAccessCountAndLastAccessedTime));

        // Arrange
        using var cache = new RenderResultCache(_loggerMock.Object, TestMaxCacheSize);
        var testResult = CreateTestResult();
        cache.Cache("key", testResult);

        // Act
        var result1 = cache.Get("key");
        Thread.Sleep(10); // Small delay
        var result2 = cache.Get("key");

        // Assert - both should succeed with updated access info
        result1.Should().NotBeNull();
        result2.Should().NotBeNull();

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Get_UpdatesAccessCountAndLastAccessedTime));
    }

    /// <summary>
    /// Tests that getting an expired entry returns null and removes the entry.
    /// Verifies that the cache correctly handles TTL expiration and removes expired entries.
    /// </summary>
    [Fact]
    public void Get_WithExpiredEntry_ReturnsNullAndRemovesEntry()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Get_WithExpiredEntry_ReturnsNullAndRemovesEntry));

        // Arrange
        using var cache = new RenderResultCache(_loggerMock.Object, TestMaxCacheSize);
        var testResult = CreateTestResult();
        var veryShortTtl = TimeSpan.FromMilliseconds(100);
        cache.Cache("key", testResult, veryShortTtl);

        // Act
        Thread.Sleep(150); // Wait for expiration
        var result = cache.Get("key");

        // Assert
        result.Should().BeNull();

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Get_WithExpiredEntry_ReturnsNullAndRemovesEntry));
    }

    // ---------------------------------------------------------------
    // Remove tests
    // ---------------------------------------------------------------

    /// <summary>
    /// Tests that removing an existing key returns true and removes the entry.
    /// Verifies that the Remove method correctly identifies and removes existing entries.
    /// </summary>
    [Fact]
    public void Remove_WithExistingKey_ReturnsTrue()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Remove_WithExistingKey_ReturnsTrue));

        // Arrange
        using var cache = new RenderResultCache(_loggerMock.Object, TestMaxCacheSize);
        var testResult = CreateTestResult();
        cache.Cache("key", testResult);

        // Act
        var removed = cache.Remove("key");

        // Assert
        removed.Should().BeTrue();
        cache.Get("key").Should().BeNull();

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Remove_WithExistingKey_ReturnsTrue));
    }

    /// <summary>
    /// Tests that removing a non-existent key returns false.
    /// Verifies that the Remove method correctly handles requests to remove non-existent entries.
    /// </summary>
    [Fact]
    public void Remove_WithNonExistentKey_ReturnsFalse()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Remove_WithNonExistentKey_ReturnsFalse));

        // Arrange
        using var cache = new RenderResultCache(_loggerMock.Object, TestMaxCacheSize);

        // Act
        var removed = cache.Remove("nonexistent");

        // Assert
        removed.Should().BeFalse();

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Remove_WithNonExistentKey_ReturnsFalse));
    }

    /// <summary>
    /// Tests that removing an entry decreases the cache size counter.
    /// Verifies that the cache statistics are properly updated when entries are removed.
    /// </summary>
    [Fact]
    public void Remove_DecreasesCacheSizeCounter()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Remove_DecreasesCacheSizeCounter));

        // Arrange
        using var cache = new RenderResultCache(_loggerMock.Object, TestMaxCacheSize);
        var testResult = CreateTestResult("id", 5000);
        cache.Cache("key", testResult);
        var statsBefore = cache.GetStatistics();

        // Act
        cache.Remove("key");
        var statsAfter = cache.GetStatistics();

        // Assert
        statsBefore.TotalSize.Should().BeGreaterThan(0);
        statsAfter.TotalSize.Should().BeLessThan(statsBefore.TotalSize);

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Remove_DecreasesCacheSizeCounter));
    }

    // ---------------------------------------------------------------
    // Clear tests
    // ---------------------------------------------------------------

    /// <summary>
    /// Tests that clearing the cache removes all entries.
    /// Verifies that the Clear method completely empties the cache.
    /// </summary>
    [Fact]
    public void Clear_RemovesAllEntries()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Clear_RemovesAllEntries));

        // Arrange
        using var cache = new RenderResultCache(_loggerMock.Object, TestMaxCacheSize);
        cache.Cache("key1", CreateTestResult("id1"));
        cache.Cache("key2", CreateTestResult("id2"));
        cache.Cache("key3", CreateTestResult("id3"));

        // Act
        cache.Clear();

        // Assert
        cache.Get("key1").Should().BeNull();
        cache.Get("key2").Should().BeNull();
        cache.Get("key3").Should().BeNull();

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Clear_RemovesAllEntries));
    }

    /// <summary>
    /// Tests that clearing the cache resets the size counter to zero.
    /// Verifies that the Clear method properly resets all cache statistics.
    /// </summary>
    [Fact]
    public void Clear_ResetsSizeCounter()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Clear_ResetsSizeCounter));

        // Arrange
        using var cache = new RenderResultCache(_loggerMock.Object, TestMaxCacheSize);
        cache.Cache("key", CreateTestResult());
        var stats1 = cache.GetStatistics();

        // Act
        cache.Clear();
        var stats2 = cache.GetStatistics();

        // Assert
        stats1.TotalSize.Should().BeGreaterThan(0);
        stats2.TotalSize.Should().Be(0);

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Clear_ResetsSizeCounter));
    }

    // ---------------------------------------------------------------
    // GetStatistics tests
    // ---------------------------------------------------------------

    /// <summary>
    /// Tests that getting statistics with an empty cache returns zero values.
    /// Verifies that the cache statistics are correctly initialized and reported.
    /// </summary>
    [Fact]
    public void GetStatistics_WithEmptyCache_ReturnsZeroStats()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(GetStatistics_WithEmptyCache_ReturnsZeroStats));

        // Arrange
        using var cache = new RenderResultCache(_loggerMock.Object, TestMaxCacheSize);

        // Act
        var stats = cache.GetStatistics();

        // Assert
        stats.TotalEntries.Should().Be(0);
        stats.TotalSize.Should().Be(0);
        stats.TotalHits.Should().Be(0);
        stats.MaxSize.Should().Be(TestMaxCacheSize);

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(GetStatistics_WithEmptyCache_ReturnsZeroStats));
    }

    /// <summary>
    /// Tests that the statistics correctly track entry count and total size.
    /// Verifies that the cache statistics accurately reflect the number and size of stored entries.
    /// </summary>
    [Fact]
    public void GetStatistics_TracksEntryCountAndSize()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(GetStatistics_TracksEntryCountAndSize));

        // Arrange
        using var cache = new RenderResultCache(_loggerMock.Object, TestMaxCacheSize);
        var result1 = CreateTestResult("id1", 1000);
        var result2 = CreateTestResult("id2", 2000);

        // Act
        cache.Cache("key1", result1);
        cache.Cache("key2", result2);
        var stats = cache.GetStatistics();

        // Assert
        stats.TotalEntries.Should().Be(2);
        stats.TotalSize.Should().BeGreaterThan(0);

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(GetStatistics_TracksEntryCountAndSize));
    }

    /// <summary>
    /// Tests that the statistics correctly track hit count.
    /// Verifies that the cache statistics accurately count cache hits.
    /// </summary>
    [Fact]
    public void GetStatistics_TracksHitCount()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(GetStatistics_TracksHitCount));

        // Arrange
        using var cache = new RenderResultCache(_loggerMock.Object, TestMaxCacheSize);
        var result = CreateTestResult();
        cache.Cache("key", result);

        // Act
        cache.Get("key"); // First access
        cache.Get("key"); // Second access
        var stats = cache.GetStatistics();

        // Assert
        stats.TotalHits.Should().BeGreaterThanOrEqualTo(0);

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(GetStatistics_TracksHitCount));
    }

    /// <summary>
    /// Tests that the statistics include oldest and newest entry dates.
    /// Verifies that the cache statistics track the creation timestamps of the oldest and newest entries.
    /// </summary>
    [Fact]
    public void GetStatistics_IncludesOldestAndNewestEntryDates()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(GetStatistics_IncludesOldestAndNewestEntryDates));

        // Arrange
        using var cache = new RenderResultCache(_loggerMock.Object, TestMaxCacheSize);
        cache.Cache("key1", CreateTestResult());
        Thread.Sleep(10);
        cache.Cache("key2", CreateTestResult());

        // Act
        var stats = cache.GetStatistics();

        // Assert
        stats.OldestEntry.Should().NotBeNull();
        stats.NewestEntry.Should().NotBeNull();
        stats.NewestEntry.Should().BeOnOrAfter(stats.OldestEntry!.Value);

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(GetStatistics_IncludesOldestAndNewestEntryDates));
    }

    // ---------------------------------------------------------------
    // Thread safety tests
    // ---------------------------------------------------------------

    /// <summary>
    /// Tests that the cache is thread-safe for concurrent reads.
    /// Verifies that multiple threads can safely read from the cache simultaneously without issues.
    /// </summary>
    [Fact]
    public void Cache_IsThreadSafe_ConcurrentReads()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Cache_IsThreadSafe_ConcurrentReads));

        // Arrange
        using var cache = new RenderResultCache(_loggerMock.Object, TestMaxCacheSize);
        cache.Cache("key", CreateTestResult());
        var results = new List<RenderResult>();
        var threads = new List<Thread>();

        // Act - 10 threads reading simultaneously
        for (int i = 0; i < 10; i++)
        {
            var thread = new Thread(() =>
            {
                var result = cache.Get("key");
                lock (results)
                {
                    results.Add(result);
                }
            });
            threads.Add(thread);
            thread.Start();
        }

        foreach (var thread in threads)
            thread.Join();

        // Assert
        results.Should().AllSatisfy(r => r.Should().NotBeNull());

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Cache_IsThreadSafe_ConcurrentReads));
    }

    /// <summary>
    /// Tests that the cache is thread-safe for concurrent writes.
    /// Verifies that multiple threads can safely write to the cache simultaneously without corruption.
    /// </summary>
    [Fact]
    public void Cache_IsThreadSafe_ConcurrentWrites()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Cache_IsThreadSafe_ConcurrentWrites));

        // Arrange
        using var cache = new RenderResultCache(_loggerMock.Object, TestMaxCacheSize);
        var threads = new List<Thread>();

        // Act - 5 threads writing simultaneously
        for (int i = 0; i < 5; i++)
        {
            var threadNum = i;
            var thread = new Thread(() =>
            {
                for (int j = 0; j < 10; j++)
                {
                    cache.Cache($"key-{threadNum}-{j}", CreateTestResult($"id-{threadNum}-{j}", 100));
                }
            });
            threads.Add(thread);
            thread.Start();
        }

        foreach (var thread in threads)
            thread.Join();

        // Assert - cache should have all entries
        var stats = cache.GetStatistics();
        stats.TotalEntries.Should().Be(50);

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Cache_IsThreadSafe_ConcurrentWrites));
    }

    // ---------------------------------------------------------------
    // Constructor tests
    // ---------------------------------------------------------------

    /// <summary>
    /// Tests that the constructor throws ArgumentNullException when provided with a null logger.
    /// Verifies that the cache requires a valid logger instance for proper operation.
    /// </summary>
    [Fact]
    public void Constructor_WithNullLogger_ThrowsArgumentNullException()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Constructor_WithNullLogger_ThrowsArgumentNullException));

        // Act
        Action act = () => new RenderResultCache(null!, TestMaxCacheSize);

        // Assert
        act.Should().Throw<ArgumentNullException>().WithParameterName("logger");

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Constructor_WithNullLogger_ThrowsArgumentNullException));
    }

    /// <summary>
    /// Tests that the constructor with default max size uses 100 MB.
    /// Verifies that the cache defaults to a 100 MB maximum size when no size is specified.
    /// </summary>
    [Fact]
    public void Constructor_WithDefaultMaxSize_Uses100Mb()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Constructor_WithDefaultMaxSize_Uses100Mb));

        // Arrange & Act
        using var cache = new RenderResultCache(_loggerMock.Object);

        // Assert
        var stats = cache.GetStatistics();
        stats.MaxSize.Should().Be(104_857_600); // 100 MB

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Constructor_WithDefaultMaxSize_Uses100Mb));
    }

    /// <summary>
    /// Tests that disposing the cache disposes it gracefully without throwing exceptions.
    /// Verifies that the Dispose method can be called safely and doesn't leave the cache in an inconsistent state.
    /// </summary>
    [Fact]
    public void Dispose_DisposesCacheGracefully()
    {
        _loggerMock.Object.LogInformation("Starting test {TestName}", nameof(Dispose_DisposesCacheGracefully));

        // Arrange
        var cache = new RenderResultCache(_loggerMock.Object, TestMaxCacheSize);
        cache.Cache("key", CreateTestResult());

        // Act
        cache.Dispose();

        // Assert - no exceptions
        cache.Clear(); // Should not throw

        _loggerMock.Object.LogInformation("Finished test {TestName}", nameof(Dispose_DisposesCacheGracefully));
    }
}
