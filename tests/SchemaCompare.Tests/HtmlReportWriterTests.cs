using FluentAssertions;
using SchemaLens.Core;
using SchemaLens.Core.Artifacts;
using SchemaLens.Core.Domain;

namespace SchemaLens.Tests;

public class HtmlReportWriterTests
{
    [Fact]
    public void RenderReport_ContainsAllSections()
    {
        var writer = new HtmlReportWriter();
        var result = BuildSampleResult();
        var html = writer.RenderReport(result, new ReportMetadata(
            "source.dacpac",
            "target.dacpac",
            new DateTimeOffset(2026, 5, 20, 12, 0, 0, TimeSpan.Zero)));

        html.Should().Contain("<title>SchemaLens compare report</title>");
        html.Should().Contain("Endpoints");
        html.Should().Contain("source.dacpac");
        html.Should().Contain("target.dacpac");
        html.Should().Contain("Summary");
        html.Should().Contain("Changes");
        html.Should().Contain("[dbo].[Customer]");
        html.Should().Contain("Warnings");
        html.Should().Contain(SchemaLensEngineInfo.EngineName);
    }

    [Fact]
    public void RenderReport_HtmlEncodesInjection()
    {
        var writer = new HtmlReportWriter();
        var change = new ChangeItem(
            "x",
            ObjectType.Table,
            "<script>",
            "Customer",
            ChangeAction.Alter,
            RiskLevel.Low,
            "<img src=x onerror=alert(1)>",
            string.Empty,
            string.Empty);
        var result = new CompareResult(
            new EngineInfo("Test", "0.0.0"),
            Summary.Empty with { Total = 1, Alter = 1, RiskLow = 1 },
            new[] { change },
            Array.Empty<Warning>());
        var html = writer.RenderReport(result, new ReportMetadata("s", "t", DateTimeOffset.UtcNow));

        html.Should().NotContain("<script>");
        html.Should().NotContain("<img src=x");
        html.Should().Contain("&lt;script&gt;");
        html.Should().Contain("&lt;img src=x onerror=alert(1)&gt;");
    }

    private static CompareResult BuildSampleResult()
    {
        var change = new ChangeItem(
            "table:dbo.Customer",
            ObjectType.Table,
            "dbo",
            "Customer",
            ChangeAction.Alter,
            RiskLevel.High,
            "Column Name length narrowed.",
            string.Empty,
            string.Empty,
            new[] { "Length: 100 -> 50" },
            new[]
            {
                new Warning(WarningSeverity.Warning, "Column length narrowed from 100 to 50.", "[dbo].[Customer]", "COLUMN_NARROWING")
            });

        return new CompareResult(
            new EngineInfo(SchemaLensEngineInfo.EngineName, SchemaLensEngineInfo.Version),
            Summary.Empty with { Total = 1, Alter = 1, RiskHigh = 1 },
            new[] { change },
            Array.Empty<Warning>());
    }
}
