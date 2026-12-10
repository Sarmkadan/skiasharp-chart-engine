// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace SkiaSharpChartEngine.Workers;

/// <summary>
/// Background worker for processing chart rendering jobs
/// Handles async rendering without blocking main threads
/// </summary>
public class ChartProcessingWorker : IDisposable
{
    private readonly ILogger<ChartProcessingWorker> _logger;
    private readonly Channel<ChartProcessingJob> _jobChannel;
    private readonly CancellationTokenSource _cancellationTokenSource;
    private readonly Task _workerTask;
    private readonly int _concurrencyLevel;
    private int _pendingJobs;

    public ChartProcessingWorker(ILogger<ChartProcessingWorker> logger, int concurrencyLevel = 4)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _concurrencyLevel = Math.Max(1, concurrencyLevel);
        _jobChannel = Channel.CreateUnbounded<ChartProcessingJob>();
        _cancellationTokenSource = new CancellationTokenSource();
        _workerTask = StartWorkerAsync(_cancellationTokenSource.Token);

        _logger.LogInformation("Chart processing worker started with concurrency level {ConcurrencyLevel}",
            _concurrencyLevel);
    }

    /// <summary>
    /// Enqueues a chart for processing
    /// </summary>
    public string EnqueueJob(ChartProcessingJob job)
    {
        if (job == null)
            throw new ArgumentNullException(nameof(job));

        job.JobId ??= Guid.NewGuid().ToString();

        Interlocked.Increment(ref _pendingJobs);
        if (!_jobChannel.Writer.TryWrite(job))
        {
            Interlocked.Decrement(ref _pendingJobs);
            throw new InvalidOperationException("The chart processing worker is no longer accepting jobs.");
        }

        _logger.LogDebug("Chart processing job enqueued: {JobId}", job.JobId);
        return job.JobId;
    }

    /// <summary>
    /// Starts one consumer loop per concurrency slot; the returned task completes when all of them exit
    /// </summary>
    private Task StartWorkerAsync(CancellationToken cancellationToken)
    {
        var consumers = Enumerable.Range(0, _concurrencyLevel)
            .Select(_ => ConsumeJobsAsync(cancellationToken))
            .ToArray();

        return Task.WhenAll(consumers);
    }

    /// <summary>
    /// Reads jobs from the channel until it is completed or the token is cancelled
    /// </summary>
    private async Task ConsumeJobsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var job in _jobChannel.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
            {
                Interlocked.Decrement(ref _pendingJobs);
                cancellationToken.ThrowIfCancellationRequested();
                await ProcessJobAsync(job, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Chart processing worker cancelled");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in chart processing worker");
        }
    }

    /// <summary>
    /// Processes a single chart job
    /// </summary>
    private async Task ProcessJobAsync(ChartProcessingJob job, CancellationToken cancellationToken)
    {
        var startTime = DateTime.UtcNow;

        try
        {
            _logger.LogInformation("Processing chart job {JobId}: {Title}", job.JobId, job.ChartTitle);

            job.Status = JobStatus.Processing;
            job.StartedAt = startTime;

            if (job.ProcessingDelegate != null)
            {
                await job.ProcessingDelegate(job, cancellationToken);
            }

            job.Status = JobStatus.Completed;
            job.CompletedAt = DateTime.UtcNow;

            _logger.LogInformation("Chart job {JobId} completed in {Duration}ms",
                job.JobId, (DateTime.UtcNow - startTime).TotalMilliseconds);
        }
        catch (OperationCanceledException)
        {
            job.Status = JobStatus.Cancelled;
            _logger.LogWarning("Chart job {JobId} was cancelled", job.JobId);
            return;
        }
        catch (Exception ex)
        {
            job.Status = JobStatus.Failed;
            job.ErrorMessage = ex.Message;
            job.CompletedAt = DateTime.UtcNow;

            _logger.LogError(ex, "Error processing chart job {JobId}", job.JobId);
            try
            {
                job.OnError?.Invoke(job, ex);
            }
            catch (Exception callbackEx)
            {
                _logger.LogError(callbackEx, "OnError callback failed for chart job {JobId}", job.JobId);
            }
            return;
        }

        // Runs after Status is final, so a throwing callback cannot turn a Completed job into Failed.
        try
        {
            job.OnComplete?.Invoke(job);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "OnComplete callback failed for chart job {JobId}", job.JobId);
        }
    }

    /// <summary>
    /// Gets current queue statistics
    /// </summary>
    public WorkerStatistics GetStatistics()
    {
        return new WorkerStatistics
        {
            PendingJobs = Volatile.Read(ref _pendingJobs),
            ConcurrencyLevel = _concurrencyLevel,
            IsRunning = !_cancellationTokenSource.Token.IsCancellationRequested
        };
    }

    /// <summary>
    /// Gracefully shuts down the worker
    /// </summary>
    public async Task StopAsync()
    {
        _logger.LogInformation("Stopping chart processing worker...");
        _jobChannel.Writer.TryComplete();

        try
        {
            await _workerTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Expected when cancelling
        }
    }

    public void Dispose()
    {
        _cancellationTokenSource?.Cancel();
        _jobChannel.Writer.TryComplete();
        _cancellationTokenSource?.Dispose();
    }
}

/// <summary>
/// Represents a chart processing job
/// </summary>
public class ChartProcessingJob
{
    public string? JobId { get; set; }
    public string? ChartTitle { get; set; }
    public string? ChartId { get; set; }
    public JobStatus Status { get; set; } = JobStatus.Queued;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? ErrorMessage { get; set; }
    public Dictionary<string, object> Parameters { get; set; } = new();
    public object? Result { get; set; }

    public Func<ChartProcessingJob, CancellationToken, Task>? ProcessingDelegate { get; set; }
    public Action<ChartProcessingJob>? OnComplete { get; set; }
    public Action<ChartProcessingJob, Exception>? OnError { get; set; }

    /// <summary>
    /// Gets job execution duration
    /// </summary>
    public TimeSpan? GetDuration()
    {
        if (StartedAt.HasValue && CompletedAt.HasValue)
            return CompletedAt.Value - StartedAt.Value;

        if (StartedAt.HasValue)
            return DateTime.UtcNow - StartedAt.Value;

        return null;
    }
}

/// <summary>
/// Job processing status
/// </summary>
public enum JobStatus
{
    Queued,
    Processing,
    Completed,
    Failed,
    Cancelled
}

/// <summary>
/// Worker statistics
/// </summary>
public class WorkerStatistics
{
    public int PendingJobs { get; set; }
    public int ConcurrencyLevel { get; set; }
    public bool IsRunning { get; set; }
}
