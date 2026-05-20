using FluentAssertions;
using Microsoft.SqlServer.Dac.Compare;
using SchemaLens.Core;
using Xunit.Abstractions;

namespace SchemaLens.Tests;

/// <summary>
/// Phase 0.7 — first slice of the golden fixture suite (spec §10).
/// Each fixture authors a source and target dacpac in-process, runs the DacFx
/// compare, and asserts coarse-grained expectations (count of diffs, etc.).
/// Phase 1 tightens these assertions against the normalized domain model.
/// </summary>
public class GoldenFixtureTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _workDir;

    public GoldenFixtureTests(ITestOutputHelper output)
    {
        _output = output;
        _workDir = Path.Combine(Path.GetTempPath(), "schemalens-fixtures-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_workDir);
    }

    public static IEnumerable<object[]> Fixtures()
    {
        yield return new object[]
        {
            new GoldenFixture(
                Id: "F01-empty-to-baseline",
                Description: "Empty source dacpac vs. a baseline target containing a single table.",
                SourceSql: Array.Empty<string>(),
                TargetSql: new[]
                {
                    "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NOT NULL);"
                },
                ExpectsAnyDifferences: true)
        };

        yield return new object[]
        {
            new GoldenFixture(
                Id: "F02-baseline-add-table",
                Description: "Add a new [dbo].[Order] table on top of the baseline.",
                SourceSql: new[]
                {
                    "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NOT NULL);"
                },
                TargetSql: new[]
                {
                    "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NOT NULL);",
                    "CREATE TABLE [dbo].[Order] ([Id] INT NOT NULL PRIMARY KEY, [CustomerId] INT NOT NULL, [Total] DECIMAL(18, 2) NOT NULL);"
                },
                ExpectsAnyDifferences: true)
        };

        yield return new object[]
        {
            new GoldenFixture(
                Id: "F03-baseline-add-nullable-column",
                Description: "Add a nullable [Email] column to [dbo].[Customer].",
                SourceSql: new[]
                {
                    "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NOT NULL);"
                },
                TargetSql: new[]
                {
                    "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NOT NULL, [Email] NVARCHAR(256) NULL);"
                },
                ExpectsAnyDifferences: true)
        };

        yield return new object[]
        {
            new GoldenFixture(
                Id: "F04-alter-nullable-to-not-nullable",
                Description: "Tighten [dbo].[Customer].[Name] from nullable to NOT NULL.",
                SourceSql: new[]
                {
                    "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NULL);"
                },
                TargetSql: new[]
                {
                    "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NOT NULL);"
                },
                ExpectsAnyDifferences: true)
        };

        yield return new object[]
        {
            new GoldenFixture(
                Id: "F05-shrink-nvarchar",
                Description: "Shrink [dbo].[Customer].[Name] from NVARCHAR(100) to NVARCHAR(50) (high-risk).",
                SourceSql: new[]
                {
                    "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NOT NULL);"
                },
                TargetSql: new[]
                {
                    "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(50) NOT NULL);"
                },
                ExpectsAnyDifferences: true)
        };
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Fixture_Compares_Successfully(GoldenFixture fixture)
    {
        var sourcePath = Path.Combine(_workDir, fixture.Id + ".source.dacpac");
        var targetPath = Path.Combine(_workDir, fixture.Id + ".target.dacpac");

        DacpacCompareSpike.BuildDacpacFromTSql(sourcePath, fixture.Id + ".Source", fixture.SourceSql);
        DacpacCompareSpike.BuildDacpacFromTSql(targetPath, fixture.Id + ".Target", fixture.TargetSql);

        var result = DacpacCompareSpike.CompareDacpacs(sourcePath, targetPath);

        result.IsValid.Should().BeTrue("model should parse cleanly");
        var diffs = Flatten(result.Differences).ToList();

        _output.WriteLine($"[{fixture.Id}] {fixture.Description}");
        _output.WriteLine($"[{fixture.Id}] IsEqual={result.IsEqual}, top-level diffs={result.Differences?.Count() ?? 0}, flattened={diffs.Count}");
        foreach (var d in diffs.Take(10))
        {
            _output.WriteLine($"[{fixture.Id}]   - {d.UpdateAction} '{d.Name}'");
        }

        if (fixture.ExpectsAnyDifferences)
        {
            result.IsEqual.Should().BeFalse(fixture.Description);
            diffs.Should().NotBeEmpty();
        }
        else
        {
            result.IsEqual.Should().BeTrue(fixture.Description);
        }
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_workDir))
            {
                Directory.Delete(_workDir, recursive: true);
            }
        }
        catch
        {
            // best-effort cleanup
        }
        GC.SuppressFinalize(this);
    }

    private static IEnumerable<SchemaDifference> Flatten(IEnumerable<SchemaDifference>? differences)
    {
        if (differences is null)
        {
            yield break;
        }
        foreach (var diff in differences)
        {
            yield return diff;
            if (diff.Children is not null)
            {
                foreach (var child in Flatten(diff.Children))
                {
                    yield return child;
                }
            }
        }
    }
}

public sealed record GoldenFixture(
    string Id,
    string Description,
    IReadOnlyList<string> SourceSql,
    IReadOnlyList<string> TargetSql,
    bool ExpectsAnyDifferences)
{
    public override string ToString() => Id;
}
