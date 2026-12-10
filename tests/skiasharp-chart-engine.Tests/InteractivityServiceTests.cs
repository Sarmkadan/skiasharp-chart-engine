// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Globalization;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharpChartEngine.Constants;
using SkiaSharpChartEngine.Models;
using SkiaSharpChartEngine.Services;
using SkiaSharp;
using Xunit;

/// <summary>
/// Tests that tooltip text does not depend on the host's current culture.
/// </summary>
public class InteractivityServiceTests
{
    private readonly InteractivityService _service = new(NullLogger<InteractivityService>.Instance);

    [Fact]
    public void FormatTooltip_WithTemplate_IgnoresCurrentCulture()
    {
        var hit = CreateHit();

        var deText = WithCulture("de-DE", () => _service.FormatTooltip(hit, new TooltipOptions { ContentTemplate = "{x}|{y}" }));
        var enText = WithCulture("en-US", () => _service.FormatTooltip(hit, new TooltipOptions { ContentTemplate = "{x}|{y}" }));

        deText.Should().Be("1.5|2.5");
        enText.Should().Be(deText);
    }

    [Fact]
    public void HitTest_TooltipText_UsesChartFormatCulture()
    {
        var chart = CreateChart();
        var pointerX = 800f - ChartConstants.DefaultMarginRight;
        var pointerY = (float)ChartConstants.DefaultMarginTop;

        var defaultText = _service.HitTest(chart, pointerX, pointerY, 800f, 600f).TooltipText;

        chart.Configuration.FormatCulture = CultureInfo.GetCultureInfo("de-DE");
        var germanText = _service.HitTest(chart, pointerX, pointerY, 800f, 600f).TooltipText;

        defaultText.Should().Contain("X: 1.5");
        germanText.Should().Contain("X: 1,5");
    }

    private static TooltipHitResult CreateHit()
    {
        var dataPoint = new DataPoint(1.5, 2.5);
        return new TooltipHitResult
        {
            IsHit = true,
            DataPoint = dataPoint,
            Series = new ChartSeries("Series A")
        };
    }

    private static Chart CreateChart()
    {
        var chart = new Chart("chart-culture");
        var series = new ChartSeries("Series A");
        series.AddDataPoint(0.0, 0.0);
        series.AddDataPoint(1.5, 2.5);
        chart.AddSeries(series);
        return chart;
    }

    private static string WithCulture(string name, Func<string> action)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
            return action();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
