// =============================================================================
// Author: Vladyslav Zaiets | https://sarmkadan.com
// CTO & Software Architect
// =============================================================================

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using SkiaSharpChartEngine.API.Controllers;
using SkiaSharpChartEngine.API.Requests;
using SkiaSharpChartEngine.Constants;
using SkiaSharpChartEngine.Models;
using SkiaSharpChartEngine.Repository;
using SkiaSharpChartEngine.Services;
using Xunit;

namespace SkiaSharpChartEngine.Tests;

/// <summary>
/// Unit tests for <see cref="ExportController"/>. The controller is driven through a real
/// <see cref="ChartEngine"/> whose collaborators are mocked, so no production seam is required.
/// </summary>
public class ExportControllerTests
{
    private const string ChartId = "chart-1";
    private const string SvgContent = "<svg xmlns=\"http://www.w3.org/2000/svg\"/>";

    private readonly Mock<IChartRepository> _repositoryMock = new();
    private readonly Mock<IExportService> _exportServiceMock = new();

    private ExportController CreateController(params ExportFormat[] formats)
    {
        _exportServiceMock.Setup(s => s.GetSupportedFormats()).Returns(formats);

        var services = new ServiceCollection();
        services.AddSingleton(new Mock<IChartRenderingService>().Object);
        services.AddSingleton<IChartRepository>(_repositoryMock.Object);
        services.AddSingleton<IExportService>(_exportServiceMock.Object);
        services.AddSingleton(new Mock<IConfigurationService>().Object);
        services.AddSingleton(new Mock<IChartDataService>().Object);
        services.AddSingleton(new Mock<ILogger<ChartEngine>>().Object);

        var engine = new ChartEngine(services.BuildServiceProvider());
        return new ExportController(engine, new Mock<ILogger<ExportController>>().Object);
    }

    private void SetupChartExists()
    {
        _repositoryMock
            .Setup(r => r.GetByIdAsync(ChartId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Chart(ChartId));
    }

    /// <summary>
    /// Makes the export service write the SVG content to the requested output path and report success.
    /// Returns the list that receives every <see cref="ExportOptions"/> passed to the engine.
    /// </summary>
    private List<ExportOptions> SetupSuccessfulSvgExport()
    {
        var captured = new List<ExportOptions>();
        _exportServiceMock
            .Setup(s => s.ExportAsync(It.IsAny<Chart>(), It.IsAny<ExportOptions>(), It.IsAny<CancellationToken>()))
            .Returns(async (Chart chart, ExportOptions options, CancellationToken _) =>
            {
                captured.Add(options);
                var path = options.GetFullPath();
                await File.WriteAllTextAsync(path, SvgContent);
                return RenderResult.CreateSuccess(chart.Id, path, 0, ExportFormat.SVG);
            });
        return captured;
    }

    // ---------------------------------------------------------------
    // ExportSvgAsync: request validation and chart lookup
    // ---------------------------------------------------------------

    [Fact]
    public async Task ExportSvgAsync_InvalidRequest_ReturnsBadRequestWithValidationMessage()
    {
        // Arrange
        var controller = CreateController(ExportFormat.SVG);
        var request = new RenderChartRequest { ChartId = " " };

        // Act
        var response = await controller.ExportSvgAsync(request);

        // Assert
        response.StatusCode.Should().Be(400);
        response.Success.Should().BeFalse();
        response.Message.Should().Be("Chart ID is required");
        _repositoryMock.Verify(r => r.GetByIdAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ExportSvgAsync_UnknownChartId_ReturnsNotFound()
    {
        // Arrange
        var controller = CreateController(ExportFormat.SVG);
        _repositoryMock
            .Setup(r => r.GetByIdAsync(ChartId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Chart?)null);
        var request = new RenderChartRequest { ChartId = ChartId };

        // Act
        var response = await controller.ExportSvgAsync(request);

        // Assert
        response.StatusCode.Should().Be(404);
        response.Success.Should().BeFalse();
        response.Message.Should().Be($"Chart {ChartId} not found");
    }

    // ---------------------------------------------------------------
    // ExportSvgAsync: engine failures
    // ---------------------------------------------------------------

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task ExportSvgAsync_EngineFailure_ReturnsInternalError(bool success, bool hasOutputPath)
    {
        // Arrange
        var controller = CreateController(ExportFormat.SVG);
        SetupChartExists();
        var engineResult = new RenderResult(ChartId, success)
        {
            OutputPath = hasOutputPath ? Path.Combine(Path.GetTempPath(), "unused.svg") : null
        };
        _exportServiceMock
            .Setup(s => s.ExportAsync(It.IsAny<Chart>(), It.IsAny<ExportOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(engineResult);
        var request = new RenderChartRequest { ChartId = ChartId };

        // Act
        var response = await controller.ExportSvgAsync(request);

        // Assert
        response.StatusCode.Should().Be(500);
        response.Success.Should().BeFalse();
        response.Message.Should().Be("Failed to export SVG");
    }

    // ---------------------------------------------------------------
    // ExportSvgAsync: DPI handling and success path
    // ---------------------------------------------------------------

    [Fact]
    public async Task ExportSvgAsync_NaNDpi_FallsBackTo96InExportOptions()
    {
        // Arrange: NaN fails both range comparisons in RenderChartRequest.IsValid, so it reaches the controller's fallback.
        var controller = CreateController(ExportFormat.SVG);
        SetupChartExists();
        var captured = SetupSuccessfulSvgExport();
        var request = new RenderChartRequest { ChartId = ChartId, Dpi = float.NaN };

        // Act
        var response = await controller.ExportSvgAsync(request);

        // Assert
        response.Success.Should().BeTrue();
        captured.Should().ContainSingle().Which.DPI.Should().Be(96);
    }

    [Fact]
    public async Task ExportSvgAsync_ZeroDpi_IsRejectedBeforeReachingEngine()
    {
        // Arrange
        var controller = CreateController(ExportFormat.SVG);
        var request = new RenderChartRequest { ChartId = ChartId, Dpi = 0f };

        // Act
        var response = await controller.ExportSvgAsync(request);

        // Assert
        response.StatusCode.Should().Be(400);
        response.Message.Should().Be("DPI must be between 72 and 600");
        _exportServiceMock.Verify(
            s => s.ExportAsync(It.IsAny<Chart>(), It.IsAny<ExportOptions>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ExportSvgAsync_ValidDpi_IsPassedToEngineUnchanged()
    {
        // Arrange
        var controller = CreateController(ExportFormat.SVG);
        SetupChartExists();
        var captured = SetupSuccessfulSvgExport();
        var request = new RenderChartRequest { ChartId = ChartId, Dpi = 150f };

        // Act
        await controller.ExportSvgAsync(request);

        // Assert
        captured.Should().ContainSingle().Which.DPI.Should().Be(150);
    }

    [Fact]
    public async Task ExportSvgAsync_SuccessfulExport_ReturnsSvgFileContent()
    {
        // Arrange
        var controller = CreateController(ExportFormat.SVG);
        SetupChartExists();
        SetupSuccessfulSvgExport();
        var request = new RenderChartRequest { ChartId = ChartId };

        // Act
        var response = await controller.ExportSvgAsync(request);

        // Assert
        response.StatusCode.Should().Be(200);
        response.Success.Should().BeTrue();
        response.Data.Should().Be(SvgContent);
    }

    // ---------------------------------------------------------------
    // GetSupportedFormats
    // ---------------------------------------------------------------

    [Fact]
    public void GetSupportedFormats_ReturnsEveryConfiguredFormat()
    {
        // Arrange
        var formats = new[]
        {
            ExportFormat.PNG, ExportFormat.SVG, ExportFormat.PDF, ExportFormat.JPEG, ExportFormat.WEBP
        };
        var controller = CreateController(formats);

        // Act
        var response = controller.GetSupportedFormats();

        // Assert
        response.Success.Should().BeTrue();
        response.Data.Should().NotBeNull();
        response.Data!.Select(f => f.Format).Should().Equal(formats.Select(f => f.ToString()));
    }

    [Theory]
    [InlineData(ExportFormat.PNG, "image/png", ".png")]
    [InlineData(ExportFormat.SVG, "image/svg+xml", ".svg")]
    [InlineData(ExportFormat.PDF, "application/pdf", ".pdf")]
    [InlineData(ExportFormat.JPEG, "image/jpeg", ".jpg")]
    public void GetSupportedFormats_ReturnsCorrectMimeTypeAndExtension(
        ExportFormat format,
        string expectedMimeType,
        string expectedExtension)
    {
        // Arrange
        var controller = CreateController(format);

        // Act
        var response = controller.GetSupportedFormats();

        // Assert
        var info = response.Data.Should().ContainSingle().Subject;
        info.Format.Should().Be(format.ToString());
        info.MimeType.Should().Be(expectedMimeType);
        info.FileExtension.Should().Be(expectedExtension);
    }
}
