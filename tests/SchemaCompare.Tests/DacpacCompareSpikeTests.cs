using FluentAssertions;
using Microsoft.SqlServer.Dac.Compare;
using SchemaLens.Core;

namespace SchemaLens.Tests;

/// <summary>
/// Phase 0.4 spike — proves that the SchemaLens process can:
///   1. author two .dacpac files in-process from T-SQL
///   2. invoke DacFx <see cref="SchemaComparison"/>
///   3. observe schema differences between them
/// This is the runway for the golden fixture suite (Phase 0.7 / §10).
/// </summary>
public class DacpacCompareSpikeTests : IDisposable
{
    private readonly string _workDir;

    public DacpacCompareSpikeTests()
    {
        _workDir = Path.Combine(Path.GetTempPath(), "schemalens-spike-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_workDir);
    }

    [Fact]
    public void Empty_vs_OneTable_DetectsAddedTable()
    {
        var sourcePath = Path.Combine(_workDir, "empty.dacpac");
        var targetPath = Path.Combine(_workDir, "with-table.dacpac");

        DacpacCompareSpike.BuildDacpacFromTSql(sourcePath, "Source.Empty", Array.Empty<string>());
        DacpacCompareSpike.BuildDacpacFromTSql(targetPath, "Target.WithTable", new[]
        {
            "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NOT NULL);"
        });

        var result = DacpacCompareSpike.CompareDacpacs(sourcePath, targetPath);

        result.IsValid.Should().BeTrue("the model should be syntactically valid");
        result.IsEqual.Should().BeFalse("the two dacpacs differ");
        result.Differences.Should().NotBeNull();

        var flattened = Flatten(result.Differences).ToList();
        flattened.Should().NotBeEmpty("DacFx should report at least one difference between an empty and a non-empty dacpac");
    }

    [Fact]
    public void Baseline_vs_AddedColumn_DetectsChange()
    {
        var sourcePath = Path.Combine(_workDir, "baseline.dacpac");
        var targetPath = Path.Combine(_workDir, "added-column.dacpac");

        DacpacCompareSpike.BuildDacpacFromTSql(sourcePath, "Source.Baseline", new[]
        {
            "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NOT NULL);"
        });
        DacpacCompareSpike.BuildDacpacFromTSql(targetPath, "Target.AddedColumn", new[]
        {
            "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NOT NULL, [Email] NVARCHAR(256) NULL);"
        });

        var result = DacpacCompareSpike.CompareDacpacs(sourcePath, targetPath);

        result.IsEqual.Should().BeFalse();
        Flatten(result.Differences).Should().NotBeEmpty();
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

    private static IEnumerable<SchemaDifference> Flatten(IEnumerable<SchemaDifference> differences)
    {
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
