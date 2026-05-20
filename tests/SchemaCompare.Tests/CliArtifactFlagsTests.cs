using FluentAssertions;
using SchemaLens.Cli;
using SchemaLens.Core;

namespace SchemaLens.Tests;

public class CliArtifactFlagsTests : IDisposable
{
    private readonly string _workDir;

    public CliArtifactFlagsTests()
    {
        _workDir = Path.Combine(Path.GetTempPath(), "schemalens-cli-art-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_workDir);
    }

    [Fact]
    public void OutHtml_WritesHtmlFile()
    {
        var (sourcePath, targetPath) = BuildShrinkFixture();
        var outHtml = Path.Combine(_workDir, "report.html");
        var (exit, _, _) = RunCli("compare", "--source", sourcePath, "--target", targetPath, "--out-html", outHtml);
        exit.Should().Be(0);
        File.Exists(outHtml).Should().BeTrue();
        File.ReadAllText(outHtml).Should().Contain("<title>SchemaLens compare report</title>");
    }

    [Fact]
    public void OutScript_WritesSqlFile()
    {
        var (sourcePath, targetPath) = BuildShrinkFixture();
        var outScript = Path.Combine(_workDir, "deploy.sql");
        var (exit, _, _) = RunCli("compare", "--source", sourcePath, "--target", targetPath, "--out-script", outScript);
        exit.Should().Be(0);
        File.Exists(outScript).Should().BeTrue();
        File.ReadAllText(outScript).Length.Should().BeGreaterThan(0);
    }

    [Fact]
    public void OutJson_WritesCanonicalJson()
    {
        var (sourcePath, targetPath) = BuildShrinkFixture();
        var outJson = Path.Combine(_workDir, "result.json");
        var (exit, _, _) = RunCli("compare", "--source", sourcePath, "--target", targetPath, "--out-json", outJson);
        exit.Should().Be(0);
        File.Exists(outJson).Should().BeTrue();
        File.ReadAllText(outJson).Should().Contain("\"engine\"");
    }

    [Fact]
    public void AllArtifactFlags_CoexistWithFormatAndFailOn()
    {
        var (sourcePath, targetPath) = BuildShrinkFixture();
        var outHtml = Path.Combine(_workDir, "r.html");
        var outScript = Path.Combine(_workDir, "d.sql");
        var outJson = Path.Combine(_workDir, "r.json");
        var (exit, _, _) = RunCli("compare",
            "--source", sourcePath,
            "--target", targetPath,
            "--format", "markdown",
            "--out-html", outHtml,
            "--out-script", outScript,
            "--out-json", outJson,
            "--fail-on", "critical");
        exit.Should().Be(0);
        File.Exists(outHtml).Should().BeTrue();
        File.Exists(outScript).Should().BeTrue();
        File.Exists(outJson).Should().BeTrue();
    }

    [Fact]
    public void FailOnDestructive_AliasesToHigh()
    {
        var (sourcePath, targetPath) = BuildShrinkFixture();
        var (exit, _, _) = RunCli("compare", "--source", sourcePath, "--target", targetPath, "--fail-on", "destructive");
        exit.Should().Be(2);
    }

    private (string sourcePath, string targetPath) BuildShrinkFixture()
    {
        var sourcePath = Path.Combine(_workDir, "source.dacpac");
        var targetPath = Path.Combine(_workDir, "target.dacpac");
        DacpacCompareSpike.BuildDacpacFromTSql(sourcePath, "CliArt.Source", new[]
        {
            "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NOT NULL);"
        });
        DacpacCompareSpike.BuildDacpacFromTSql(targetPath, "CliArt.Target", new[]
        {
            "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(50) NOT NULL);"
        });
        return (sourcePath, targetPath);
    }

    private (int exitCode, string stdout, string stderr) RunCli(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var exit = CliApp.Run(args, stdout, stderr);
        return (exit, stdout.ToString(), stderr.ToString());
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
