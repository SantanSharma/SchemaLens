using FluentAssertions;
using SchemaLens.Core;
using SchemaLens.Core.Domain;
using SchemaLens.Core.Engine;
using Xunit.Abstractions;

namespace SchemaLens.Tests;

/// <summary>
/// Phase 1 — exercises <see cref="DacFxCompareEngine"/> against the same
/// fixture set as <see cref="GoldenFixtureTests"/>, but asserts on the
/// <see cref="CompareResult"/> normalized output instead of the raw
/// DacFx tree. These are the contract tests for the domain model.
/// </summary>
public class NormalizedCompareEngineTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _workDir;
    private readonly DacFxCompareEngine _engine;

    public NormalizedCompareEngineTests(ITestOutputHelper output)
    {
        _output = output;
        _workDir = Path.Combine(Path.GetTempPath(), "schemalens-norm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_workDir);
        _engine = new DacFxCompareEngine();
    }

    [Fact]
    public void F01_EmptyToBaseline_EmitsAddTable()
    {
        var result = RunFixture(
            "F01",
            sourceSql: Array.Empty<string>(),
            targetSql: new[]
            {
                "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NOT NULL);"
            });

        DumpResult(result);

        result.Changes.Should().HaveCount(1);
        var change = result.Changes[0];
        change.ObjectType.Should().Be(ObjectType.Table);
        change.Schema.Should().Be("dbo");
        change.Name.Should().Be("Customer");
        change.Action.Should().Be(ChangeAction.Add,
            "target has the table, source does not — UI direction is source -> target");
        change.Risk.Should().Be(RiskLevel.Low, "pure Add carries low risk");
        result.Summary.Add.Should().Be(1);
        result.Summary.Total.Should().Be(1);
    }

    [Fact]
    public void F02_BaselineAddTable_EmitsSingleAdd()
    {
        var baseline = "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NOT NULL);";
        var result = RunFixture(
            "F02",
            sourceSql: new[] { baseline },
            targetSql: new[]
            {
                baseline,
                "CREATE TABLE [dbo].[Orders] ([Id] INT NOT NULL PRIMARY KEY, [CustomerId] INT NOT NULL, [Total] DECIMAL(18, 2) NOT NULL);"
            });

        DumpResult(result);

        result.Changes.Should().ContainSingle();
        var change = result.Changes[0];
        change.ObjectType.Should().Be(ObjectType.Table);
        change.Schema.Should().Be("dbo");
        change.Name.Should().Be("Orders");
        change.Action.Should().Be(ChangeAction.Add);
        change.Risk.Should().Be(RiskLevel.Low);
    }

    [Fact]
    public void F03_AddNullableColumn_EmitsAlterTable_LowRisk()
    {
        var result = RunFixture(
            "F03",
            sourceSql: new[]
            {
                "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NOT NULL);"
            },
            targetSql: new[]
            {
                "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NOT NULL, [Email] NVARCHAR(256) NULL);"
            });

        DumpResult(result);

        result.Changes.Should().ContainSingle();
        var change = result.Changes[0];
        change.ObjectType.Should().Be(ObjectType.Table);
        change.Name.Should().Be("Customer");
        change.Action.Should().Be(ChangeAction.Alter);
        change.Risk.Should().Be(RiskLevel.Low, "adding a nullable column is metadata-only");
    }

    [Fact]
    public void F04_TightenNullable_EmitsAlter_MediumRisk()
    {
        var result = RunFixture(
            "F04",
            sourceSql: new[]
            {
                "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NULL);"
            },
            targetSql: new[]
            {
                "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NOT NULL);"
            });

        DumpResult(result);

        result.Changes.Should().ContainSingle();
        var change = result.Changes[0];
        change.ObjectType.Should().Be(ObjectType.Table);
        change.Action.Should().Be(ChangeAction.Alter);
        change.Risk.Should().Be(RiskLevel.Medium, "NULL -> NOT NULL fails when any existing row holds NULL");
        change.Notes.Should().NotBeNull();
        change.Notes!.Should().Contain(n => n.Contains("IsNullable", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void F05_ShrinkNvarchar_EmitsAlter_HighRisk()
    {
        var result = RunFixture(
            "F05",
            sourceSql: new[]
            {
                "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NOT NULL);"
            },
            targetSql: new[]
            {
                "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(50) NOT NULL);"
            });

        DumpResult(result);

        result.Changes.Should().ContainSingle();
        var change = result.Changes[0];
        change.ObjectType.Should().Be(ObjectType.Table);
        change.Action.Should().Be(ChangeAction.Alter);
        change.Risk.Should().Be(RiskLevel.High, "narrowing NVARCHAR is potentially destructive");
        change.Notes.Should().NotBeNull();
        change.Notes!.Should().Contain(n => n.Contains("Length", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void EngineInfo_IsPopulated()
    {
        var result = RunFixture(
            "engine-info-check",
            sourceSql: Array.Empty<string>(),
            targetSql: Array.Empty<string>());

        result.Engine.Name.Should().Be(SchemaLensEngineInfo.EngineName);
        result.Engine.Version.Should().Be(SchemaLensEngineInfo.Version);
        result.Changes.Should().BeEmpty();
        result.Summary.Should().Be(Summary.Empty);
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

    private CompareResult RunFixture(string id, IReadOnlyList<string> sourceSql, IReadOnlyList<string> targetSql)
    {
        var sourcePath = Path.Combine(_workDir, id + ".source.dacpac");
        var targetPath = Path.Combine(_workDir, id + ".target.dacpac");

        DacpacCompareSpike.BuildDacpacFromTSql(sourcePath, id + ".Source", sourceSql);
        DacpacCompareSpike.BuildDacpacFromTSql(targetPath, id + ".Target", targetSql);

        return _engine.CompareDacpacs(sourcePath, targetPath);
    }

    private void DumpResult(CompareResult result)
    {
        _output.WriteLine($"Engine: {result.Engine.Name} {result.Engine.Version}");
        _output.WriteLine($"Summary: total={result.Summary.Total} add={result.Summary.Add} drop={result.Summary.Drop} alter={result.Summary.Alter} | risk L/M/H/C = {result.Summary.RiskLow}/{result.Summary.RiskMedium}/{result.Summary.RiskHigh}/{result.Summary.RiskCritical}");
        foreach (var c in result.Changes)
        {
            _output.WriteLine($"  - [{c.Action}] {c.ObjectType} [{c.Schema}].[{c.Name}] risk={c.Risk}");
            _output.WriteLine($"      summary: {c.Summary}");
            if (c.Notes is not null)
            {
                foreach (var n in c.Notes)
                {
                    _output.WriteLine($"      note: {n}");
                }
            }
        }
        foreach (var w in result.Warnings)
        {
            _output.WriteLine($"  ! {w.Severity}: {w.Message}");
        }
    }
}
