// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Globalization;
using FluentAssertions;
using SkiaSharpChartEngine.Models;
using Xunit;

/// <summary>
/// Tests for the <see cref="ChartConfiguration.FormatCulture"/> setting.
/// </summary>
public class ChartConfigurationTests
{
    [Fact]
    public void FormatCulture_DefaultsToInvariantCulture()
    {
        new ChartConfiguration().FormatCulture.Should().BeSameAs(CultureInfo.InvariantCulture);
    }

    [Fact]
    public void FormatCulture_Null_ThrowsArgumentNullException()
    {
        var config = new ChartConfiguration();

        Action act = () => config.FormatCulture = null!;

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Clone_PreservesFormatCulture()
    {
        var config = new ChartConfiguration { FormatCulture = CultureInfo.GetCultureInfo("de-DE") };

        config.Clone().FormatCulture.Name.Should().Be("de-DE");
    }
}
