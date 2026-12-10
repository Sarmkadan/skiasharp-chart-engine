// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using SkiaSharpChartEngine.Workers;
using Xunit;

namespace SkiaSharpChartEngine.Tests.Workers;

/// <summary>
/// Unit tests for the <see cref="ChartProcessingWorker"/> class.
/// Covers parallel consumption, cancellation on dispose, and callback exception handling.
/// </summary>
public class ChartProcessingWorkerTests
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(10);

    private static ChartProcessingWorker CreateWorker(int concurrencyLevel)
    {
        var logger = new Mock<ILogger<ChartProcessingWorker>>();
        return new ChartProcessingWorker(logger.Object, concurrencyLevel);
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + WaitTimeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                return false;

            await Task.Delay(10);
        }

        return true;
    }

    [Fact]
    public void EnqueueJob_WithConcurrencyFour_RunsFourJobsInParallel()
    {
        // Each job waits until all four have started; this only succeeds if they run concurrently.
        using var worker = CreateWorker(4);
        const int jobCount = 4;
        var arrived = 0;
        var allArrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var finished = new CountdownEvent(jobCount);
        var jobs = new List<ChartProcessingJob>();

        async Task WaitForAllJobsAsync(ChartProcessingJob job, CancellationToken ct)
        {
            if (Interlocked.Increment(ref arrived) == jobCount)
                allArrived.TrySetResult();

            await allArrived.Task.WaitAsync(WaitTimeout, ct);
        }

        for (var i = 0; i < jobCount; i++)
        {
            var job = new ChartProcessingJob
            {
                ChartTitle = $"barrier-{i}",
                ProcessingDelegate = WaitForAllJobsAsync,
                OnComplete = _ => finished.Signal()
            };
            jobs.Add(job);
            worker.EnqueueJob(job);
        }

        finished.Wait(WaitTimeout).Should().BeTrue("all four jobs should reach the barrier and complete");
        jobs.Should().OnlyContain(j => j.Status == JobStatus.Completed);
    }

    [Fact]
    public async Task Dispose_CancelsRunningJob_AndDoesNotStartQueuedJobs()
    {
        var worker = CreateWorker(1);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var queuedJobRan = false;

        var runningJob = new ChartProcessingJob
        {
            ChartTitle = "cancel-me",
            ProcessingDelegate = async (_, ct) =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
            }
        };
        var queuedJob = new ChartProcessingJob
        {
            ChartTitle = "queued",
            ProcessingDelegate = (_, _) =>
            {
                queuedJobRan = true;
                return Task.CompletedTask;
            }
        };

        worker.EnqueueJob(runningJob);
        worker.EnqueueJob(queuedJob);
        await started.Task.WaitAsync(WaitTimeout);

        worker.Dispose();

        (await WaitUntilAsync(() => runningJob.Status == JobStatus.Cancelled))
            .Should().BeTrue("the running job should observe cancellation");

        // Give the consumer a chance to (incorrectly) pick up the queued job.
        await Task.Delay(100);

        queuedJobRan.Should().BeFalse();
        queuedJob.Status.Should().Be(JobStatus.Queued);
    }

    [Fact]
    public async Task OnCompleteThrows_JobStaysCompleted_AndOnErrorIsNotInvoked()
    {
        using var worker = CreateWorker(1);
        var completeCalls = 0;
        var errorCalls = 0;

        var job = new ChartProcessingJob
        {
            ChartTitle = "throwing-callback",
            ProcessingDelegate = (_, _) => Task.CompletedTask,
            OnComplete = _ =>
            {
                Interlocked.Increment(ref completeCalls);
                throw new InvalidOperationException("callback failed");
            },
            OnError = (_, _) => Interlocked.Increment(ref errorCalls)
        };

        // Concurrency is 1, so the sentinel finishing proves the throwing job's post-processing is done.
        using var sentinelDone = new ManualResetEventSlim(false);
        var sentinel = new ChartProcessingJob
        {
            ChartTitle = "sentinel",
            ProcessingDelegate = (_, _) => Task.CompletedTask,
            OnComplete = _ => sentinelDone.Set()
        };

        worker.EnqueueJob(job);
        worker.EnqueueJob(sentinel);

        sentinelDone.Wait(WaitTimeout).Should().BeTrue();

        completeCalls.Should().Be(1);
        job.Status.Should().Be(JobStatus.Completed);
        job.ErrorMessage.Should().BeNull();
        errorCalls.Should().Be(0);
    }
}
