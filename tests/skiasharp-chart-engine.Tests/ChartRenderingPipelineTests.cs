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
using SkiaSharpChartEngine.Models;
using SkiaSharpChartEngine.Pipeline;
using Xunit;

namespace SkiaSharpChartEngine.Tests.Pipeline;

/// <summary>
/// Unit tests for <see cref="ChartRenderingPipeline"/> covering stage ordering, failure propagation,
/// cancellation, empty charts and result metadata.
/// </summary>
public class ChartRenderingPipelineTests
{
    private readonly Mock<ILogger<ChartRenderingPipeline>> _loggerMock = new();

    private ChartRenderingPipeline CreatePipeline() => new(_loggerMock.Object);

    [Fact]
    public async Task ExecuteAsync_RunsStagesInDeclaredOrder()
    {
        var order = new List<string>();
        var pipeline = CreatePipeline()
            .AddStage(new DelegateStage("first", (_, _, _) => RecordStage(order, "first")))
            .AddStage(new DelegateStage("second", (_, _, _) => RecordStage(order, "second")))
            .AddStage(new DelegateStage("third", (_, _, _) => RecordStage(order, "third")));

        var result = await pipeline.ExecuteAsync(CreateChart(), new PipelineContext());

        result.Success.Should().BeTrue();
        order.Should().Equal("first", "second", "third");
        result.StageResults.Should().Equal(
            new[] { "first", "second", "third" },
            (actual, expected) => actual.StageName == expected);
    }

    [Fact]
    public async Task ExecuteAsync_RunsBeforeInterceptors_BeforeStages_AndAfterInterceptors_AfterStages()
    {
        var order = new List<string>();
        var interceptor = new Mock<IPipelineInterceptor>();
        interceptor.Setup(i => i.OnBeforeAsync(It.IsAny<PipelineContext>(), It.IsAny<CancellationToken>()))
            .Returns(() => Record(order, "before"));
        interceptor.Setup(i => i.OnAfterAsync(It.IsAny<PipelineResult>(), It.IsAny<PipelineContext>(), It.IsAny<CancellationToken>()))
            .Returns(() => Record(order, "after"));

        var pipeline = CreatePipeline()
            .AddInterceptor(interceptor.Object)
            .AddStage(new DelegateStage("stage", (_, _, _) => RecordStage(order, "stage")));

        await pipeline.ExecuteAsync(CreateChart(), new PipelineContext());

        order.Should().Equal("before", "stage", "after");
    }

    [Fact]
    public async Task ExecuteAsync_FailingStageResult_StopsPipelineAndReportsError()
    {
        var laterStageRan = false;
        var pipeline = CreatePipeline()
            .AddStage(new DelegateStage("ok", (_, _, _) => Task.FromResult(PipelineStageResult.Success())))
            .AddStage(new DelegateStage("fails", (_, _, _) => Task.FromResult(PipelineStageResult.Failure("boom"))))
            .AddStage(new DelegateStage("never", (_, _, _) =>
            {
                laterStageRan = true;
                return Task.FromResult(PipelineStageResult.Success());
            }));

        var result = await pipeline.ExecuteAsync(CreateChart(), new PipelineContext());

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Be("boom");
        result.Exception.Should().BeNull();
        laterStageRan.Should().BeFalse();
        result.StageResults.Should().HaveCount(2);
        result.FailedStages.Should().Be(1);
        result.StageResults[1].Success.Should().BeFalse();
        result.StageResults[1].Message.Should().Be("boom");
    }

    [Fact]
    public async Task ExecuteAsync_StageThrows_ExceptionIsSurfacedInResult_AndPipelineStops()
    {
        var exception = new InvalidOperationException("kaboom");
        var laterStageRan = false;
        var pipeline = CreatePipeline()
            .AddStage(new DelegateStage("throws", (_, _, _) => throw exception))
            .AddStage(new DelegateStage("never", (_, _, _) =>
            {
                laterStageRan = true;
                return Task.FromResult(PipelineStageResult.Success());
            }));

        var result = await pipeline.ExecuteAsync(CreateChart(), new PipelineContext());

        result.Success.Should().BeFalse();
        result.Exception.Should().BeSameAs(exception);
        result.ErrorMessage.Should().Be("kaboom");
        laterStageRan.Should().BeFalse();
        result.StageResults.Should().ContainSingle();
        result.StageResults[0].StageName.Should().Be("throws");
        result.StageResults[0].Success.Should().BeFalse();
    }

    [Fact]
    public async Task ExecuteAsync_AlreadyCancelled_ThrowsOperationCanceledException_AndRunsNoStages()
    {
        var stageRan = false;
        var pipeline = CreatePipeline()
            .AddStage(new DelegateStage("stage", (_, _, _) =>
            {
                stageRan = true;
                return Task.FromResult(PipelineStageResult.Success());
            }));

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Func<Task> act = () => pipeline.ExecuteAsync(CreateChart(), new PipelineContext(), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        stageRan.Should().BeFalse();
    }

    [Fact]
    public async Task ExecuteAsync_CancelledDuringExecution_ThrowsOperationCanceledException_AndSkipsRemainingStages()
    {
        using var cts = new CancellationTokenSource();
        var secondStageRan = false;
        var pipeline = CreatePipeline()
            .AddStage(new DelegateStage("cancels", (_, _, _) =>
            {
                cts.Cancel();
                return Task.FromResult(PipelineStageResult.Success());
            }))
            .AddStage(new DelegateStage("never", (_, _, _) =>
            {
                secondStageRan = true;
                return Task.FromResult(PipelineStageResult.Success());
            }));

        Func<Task> act = () => pipeline.ExecuteAsync(CreateChart(), new PipelineContext(), cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        secondStageRan.Should().BeFalse();
    }

    [Fact]
    public async Task ExecuteAsync_EmptyChart_RunsStagesWithoutSeries()
    {
        var chart = CreateChart();
        int? seenSeriesCount = null;
        var pipeline = CreatePipeline()
            .AddStage(new DelegateStage("inspect", (c, _, _) =>
            {
                seenSeriesCount = c.Series.Count;
                return Task.FromResult(PipelineStageResult.Success());
            }));

        var result = await pipeline.ExecuteAsync(chart, new PipelineContext());

        chart.Series.Should().BeEmpty();
        seenSeriesCount.Should().Be(0);
        result.Success.Should().BeTrue();
        result.ErrorMessage.Should().BeNull();
        result.ChartId.Should().Be(chart.Id);
        result.StageResults.Should().ContainSingle().Which.Success.Should().BeTrue();
    }

    [Fact]
    public async Task ExecuteAsync_ReturnsNonZeroTimingsAndChartId()
    {
        var chart = CreateChart();
        var pipeline = CreatePipeline()
            .AddStage(new DelegateStage("slow", async (_, _, ct) =>
            {
                await Task.Delay(20, ct);
                return PipelineStageResult.Success();
            }));

        var result = await pipeline.ExecuteAsync(chart, new PipelineContext());

        result.ChartId.Should().Be(chart.Id);
        result.TotalDurationMs.Should().BeGreaterThan(0);
        result.StageResults.Should().ContainSingle().Which.DurationMs.Should().BeGreaterThan(0);
        result.TotalDurationMs.Should().BeGreaterThanOrEqualTo(result.StageResults[0].DurationMs);
    }

    [Fact]
    public async Task ExecuteAsync_NullChart_ThrowsArgumentNullException()
    {
        var pipeline = CreatePipeline();

        Func<Task> act = () => pipeline.ExecuteAsync(null!, new PipelineContext());

        await act.Should().ThrowAsync<ArgumentNullException>();
    }

    private static Chart CreateChart() => new();

    private static Task Record(List<string> order, string name)
    {
        order.Add(name);
        return Task.CompletedTask;
    }

    private static Task<PipelineStageResult> RecordStage(List<string> order, string name)
    {
        order.Add(name);
        return Task.FromResult(PipelineStageResult.Success());
    }

    /// <summary>
    /// Stage implementation whose behaviour is supplied by a delegate, so each test controls its result.
    /// </summary>
    private sealed class DelegateStage : IPipelineStage
    {
        private readonly Func<Chart, PipelineContext, CancellationToken, Task<PipelineStageResult>> _execute;

        public DelegateStage(string name, Func<Chart, PipelineContext, CancellationToken, Task<PipelineStageResult>> execute)
        {
            Name = name;
            _execute = execute;
        }

        public string Name { get; }

        public Task<PipelineStageResult> ExecuteAsync(Chart chart, PipelineContext context, CancellationToken cancellationToken)
            => _execute(chart, context, cancellationToken);
    }
}
