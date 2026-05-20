using System.Text;
using System.Text.Json;
using FluentAssertions;
using SchemaLens.Cli;
using SchemaLens.Core;
using Xunit.Abstractions;

namespace SchemaLens.Tests;

/// <summary>
/// Phase 4 — drives <see cref="CliApp.Run"/> in-process with captured stdout/stderr.
/// Avoids spawning a child process so tests stay fast and the exit-code contract
/// stays first-class.
/// </summary>
public class CliCompareTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _workDir;

    public CliCompareTests(ITestOutputHelper output)
    {
        _output = output;
        _workDir = Path.Combine(Path.GetTempPath(), "schemalens-cli-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_workDir);
    }

    [Fact]
    public void NoArgs_PrintsUsage_ReturnsZero()
    {
        var (exit, stdout, stderr) = RunCli();
        exit.Should().Be(0);
        stdout.Should().Contain("Usage:").And.Contain("schemalens compare");
        stderr.Should().BeEmpty();
    }

    [Fact]
    public void Engine_PrintsEngineIdentity()
    {
        var (exit, stdout, stderr) = RunCli("engine");
        exit.Should().Be(0);
        stderr.Should().BeEmpty();
        stdout.Should().Contain(SchemaLensEngineInfo.EngineName);
        stdout.Should().Contain(SchemaLensEngineInfo.Version);
    }

    [Fact]
    public void Compare_UnknownCommand_ReturnsOne()
    {
        var (exit, _, stderr) = RunCli("does-not-exist");
        exit.Should().Be(1);
        stderr.Should().Contain("Unknown command");
    }

    [Fact]
    public void Compare_MissingSource_ReturnsOne()
    {
        var (exit, _, stderr) = RunCli("compare");
        exit.Should().Be(1);
        stderr.Should().Contain("--source");
    }

    [Fact]
    public void Compare_SourceFileMissing_ReturnsOne()
    {
        var (exit, _, stderr) = RunCli(
            "compare",
            "--source", Path.Combine(_workDir, "missing.dacpac"),
            "--target", Path.Combine(_workDir, "also-missing.dacpac"));
        exit.Should().Be(1);
        stderr.Should().Contain("Source dacpac not found");
    }

    [Fact]
    public void Compare_JsonOutput_IsValid_AndContainsExpectedChange()
    {
        var (sourcePath, targetPath) = BuildShrinkFixture();
        var (exit, stdout, stderr) = RunCli("compare", "--source", sourcePath, "--target", targetPath, "--fail-on", "critical");
        DumpDiagnostics(exit, stdout, stderr);

        // shrink => High risk, default --fail-on=critical → exit 0
        exit.Should().Be(0);
        stderr.Should().BeEmpty();

        using var doc = JsonDocument.Parse(stdout);
        doc.RootElement.GetProperty("engine").GetProperty("name").GetString().Should().Be(SchemaLensEngineInfo.EngineName);
        doc.RootElement.GetProperty("summary").GetProperty("total").GetInt32().Should().Be(1);
        var change = doc.RootElement.GetProperty("changes")[0];
        change.GetProperty("schema").GetString().Should().Be("dbo");
        change.GetProperty("name").GetString().Should().Be("Customer");
        change.GetProperty("action").GetString().Should().Be("alter");
        change.GetProperty("risk").GetString().Should().Be("high");
    }

    [Fact]
    public void Compare_FailOnHigh_ReturnsTwo()
    {
        var (sourcePath, targetPath) = BuildShrinkFixture();
        var (exit, _, _) = RunCli("compare", "--source", sourcePath, "--target", targetPath, "--fail-on", "high");
        exit.Should().Be(2);
    }

    [Fact]
    public void Compare_MarkdownFormat_RendersTable()
    {
        var (sourcePath, targetPath) = BuildShrinkFixture();
        var (exit, stdout, _) = RunCli("compare", "--source", sourcePath, "--target", targetPath, "--format", "markdown");
        exit.Should().Be(0);
        stdout.Should().Contain("# SchemaLens compare");
        stdout.Should().Contain("| Action | Object | Type | Risk | Summary |");
        stdout.Should().Contain("`[dbo].[Customer]`");
    }

    [Fact]
    public void Compare_TableFormat_AlignsColumns()
    {
        var (sourcePath, targetPath) = BuildShrinkFixture();
        var (exit, stdout, _) = RunCli("compare", "--source", sourcePath, "--target", targetPath, "--format", "table");
        exit.Should().Be(0);
        stdout.Should().Contain("ACTION").And.Contain("OBJECT").And.Contain("[dbo].[Customer]");
    }

    [Fact]
    public void Compare_OutFile_WritesContent_AndSuppressesStdoutBody()
    {
        var (sourcePath, targetPath) = BuildShrinkFixture();
        var outPath = Path.Combine(_workDir, "result.json");
        var (exit, stdout, _) = RunCli(
            "compare",
            "--source", sourcePath,
            "--target", targetPath,
            "--out", outPath);
        exit.Should().Be(0);
        File.Exists(outPath).Should().BeTrue();
        var written = File.ReadAllText(outPath);
        written.Should().Contain("\"changes\"");
        // when --out is set the body is not echoed to stdout, just a one-line confirmation.
        stdout.Should().Contain("Wrote 1 change(s) to");
        stdout.Should().NotContain("\"engine\"");
    }

    [Fact]
    public void Compare_InvalidFormat_ReturnsOne()
    {
        var (exit, _, stderr) = RunCli(
            "compare",
            "--source", "x", "--target", "y", "--format", "xml");
        exit.Should().Be(1);
        stderr.Should().Contain("Invalid --format");
    }

    private (int exitCode, string stdout, string stderr) RunCli(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var exit = CliApp.Run(args, stdout, stderr);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    private (string sourcePath, string targetPath) BuildShrinkFixture()
    {
        var sourcePath = Path.Combine(_workDir, "source.dacpac");
        var targetPath = Path.Combine(_workDir, "target.dacpac");
        DacpacCompareSpike.BuildDacpacFromTSql(sourcePath, "CliTest.Source", new[]
        {
            "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NOT NULL);"
        });
        DacpacCompareSpike.BuildDacpacFromTSql(targetPath, "CliTest.Target", new[]
        {
            "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(50) NOT NULL);"
        });
        return (sourcePath, targetPath);
    }

    private void DumpDiagnostics(int exit, string stdout, string stderr)
    {
        _output.WriteLine("exit=" + exit);
        _output.WriteLine("--- stdout ---");
        _output.WriteLine(stdout);
        if (!string.IsNullOrWhiteSpace(stderr))
        {
            _output.WriteLine("--- stderr ---");
            _output.WriteLine(stderr);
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
}
