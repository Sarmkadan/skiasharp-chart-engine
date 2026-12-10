// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System;
using System.IO;
using FluentAssertions;
using SkiaSharpChartEngine.Constants;
using SkiaSharpChartEngine.Models;
using Xunit;

namespace SkiaSharpChartEngine.Tests.Models;

/// <summary>
/// Unit tests for <see cref="ExportOptions.GetFullPath"/> file name and output directory checks.
/// </summary>
public class ExportOptionsTests
{
    private static readonly string OutputDir = Path.Combine(Path.GetTempPath(), "chart-export-tests");

    [Theory]
    [InlineData("../escape")]
    [InlineData("..\\escape")]
    [InlineData("../../etc/x")]
    [InlineData("..")]
    [InlineData("chart..v2")]
    public void GetFullPath_NameWithDotDot_Throws(string filename)
    {
        var options = new ExportOptions(filename, ExportFormat.SVG) { OutputDirectory = OutputDir };

        var act = () => options.GetFullPath();

        act.Should().Throw<ArgumentException>().WithParameterName(nameof(ExportOptions.Filename));
    }

    [Theory]
    [InlineData("sub/chart")]
    [InlineData("sub\\chart")]
    [InlineData("/etc/chart")]
    [InlineData("\\\\server\\share\\chart")]
    public void GetFullPath_NameWithSeparatorOrAbsolutePath_Throws(string filename)
    {
        var options = new ExportOptions(filename, ExportFormat.PNG) { OutputDirectory = OutputDir };

        var act = () => options.GetFullPath();

        act.Should().Throw<ArgumentException>().WithParameterName(nameof(ExportOptions.Filename));
    }

    [Fact]
    public void GetFullPath_AbsoluteFilenameOutsideDirectory_Throws()
    {
        var absolute = Path.Combine(Path.GetTempPath(), "outside-output", "x");
        var options = new ExportOptions(absolute, ExportFormat.PNG) { OutputDirectory = OutputDir };

        var act = () => options.GetFullPath();

        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("monthly_sales", ExportFormat.PNG, "monthly_sales.png")]
    [InlineData("chart", ExportFormat.SVG, "chart.svg")]
    [InlineData("chart.svg", ExportFormat.SVG, "chart.svg")]
    [InlineData("Q3 revenue 2026", ExportFormat.JPEG, "Q3 revenue 2026.jpg")]
    public void GetFullPath_PlainName_ReturnsPathInsideOutputDirectory(string filename, ExportFormat format, string expectedFile)
    {
        var options = new ExportOptions(filename, format) { OutputDirectory = OutputDir };

        var path = options.GetFullPath();

        path.Should().Be(Path.Combine(OutputDir, expectedFile));
        Path.GetFullPath(path).Should().StartWith(Path.GetFullPath(OutputDir) + Path.DirectorySeparatorChar);
    }

    [Fact]
    public void GetFullPath_NoOutputDirectory_UsesCurrentDirectory()
    {
        var options = new ExportOptions("chart", ExportFormat.PNG);

        options.GetFullPath().Should().Be(Path.Combine(Environment.CurrentDirectory, "chart.png"));
    }
}
