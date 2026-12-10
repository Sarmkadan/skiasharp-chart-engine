// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharpChartEngine.Models;
using SkiaSharpChartEngine.Serializers;
using Xunit;

namespace SkiaSharpChartEngine.Tests.Serializers;

/// <summary>
/// Verifies <see cref="CsvDataSerializer.IsValidCsv"/> against RFC 4180 quoting, including output produced by <see cref="CsvDataSerializer.Serialize"/>.
/// </summary>
public class CsvDataSerializerTests
{
    private readonly CsvDataSerializer _serializer = new(NullLogger<CsvDataSerializer>.Instance);

    /// <summary>
    /// Tests that CSV produced by Serialize passes validation when series names contain commas and quotes.
    /// </summary>
    [Fact]
    public void IsValidCsv_SerializedOutputWithCommaAndQuoteNames_ReturnsTrue()
    {
        // Arrange
        var chart = new Chart();
        chart.AddSeries(CreateSeries("Sales, EU", 1, 2));
        chart.AddSeries(CreateSeries("Say \"hi\"", 3, 4));
        chart.AddSeries(CreateSeries("Plain", 5, 6));
        var csv = _serializer.Serialize(chart);

        // Act
        var result = _serializer.IsValidCsv(csv);

        // Assert
        result.Should().BeTrue();
    }

    /// <summary>
    /// Tests that a CSV whose data rows have a different cell count than the header is rejected.
    /// </summary>
    [Fact]
    public void IsValidCsv_RaggedRow_ReturnsFalse()
    {
        // Arrange
        var csv = "Index,A,B\n0,1,2\n1,3\n";

        // Act
        var result = _serializer.IsValidCsv(csv);

        // Assert
        result.Should().BeFalse();
    }

    /// <summary>
    /// Tests that a line break inside a quoted field does not split the record.
    /// </summary>
    [Fact]
    public void IsValidCsv_QuotedFieldWithNewline_ReturnsTrue()
    {
        // Arrange
        var csv = "Index,\"Sales\nEU\"\n0,1\n";

        // Act
        var result = _serializer.IsValidCsv(csv);

        // Assert
        result.Should().BeTrue();
    }

    /// <summary>
    /// Tests that a ragged row is still detected when the header contains a quoted newline.
    /// </summary>
    [Fact]
    public void IsValidCsv_QuotedFieldWithNewlineAndRaggedRow_ReturnsFalse()
    {
        // Arrange
        var csv = "Index,\"Sales\nEU\"\n0,1,2\n";

        // Act
        var result = _serializer.IsValidCsv(csv);

        // Assert
        result.Should().BeFalse();
    }

    /// <summary>
    /// Tests that doubled quotes inside a quoted field are treated as a single escaped quote.
    /// </summary>
    [Fact]
    public void IsValidCsv_EscapedQuotesInQuotedField_ReturnsTrue()
    {
        // Arrange
        var csv = "Index,\"say \"\"hi\"\"\"\n0,1\n";

        // Act
        var result = _serializer.IsValidCsv(csv);

        // Assert
        result.Should().BeTrue();
    }

    /// <summary>
    /// Tests that malformed quoting (unterminated field, stray quote, text after a closing quote) is rejected.
    /// </summary>
    [Theory]
    [InlineData("Index,A\n0,\"1\n")]
    [InlineData("Index,A\n0,a\"b\n")]
    [InlineData("Index,A\n0,\"x\"y\n")]
    public void IsValidCsv_MalformedQuoting_ReturnsFalse(string csv)
    {
        // Act
        var result = _serializer.IsValidCsv(csv);

        // Assert
        result.Should().BeFalse();
    }

    private static ChartSeries CreateSeries(string name, params double[] values)
    {
        var series = new ChartSeries(name);
        for (int i = 0; i < values.Length; i++)
        {
            series.DataPoints.Add(new DataPoint(i, values[i]));
        }

        return series;
    }
}
