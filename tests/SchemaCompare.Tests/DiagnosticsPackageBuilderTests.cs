using System.IO.Compression;
using System.Text;
using FluentAssertions;
using SchemaLens.Core;
using SchemaLens.Core.Artifacts;
using SchemaLens.Core.Domain;
using SchemaLens.Core.Security;

namespace SchemaLens.Tests;

public class DiagnosticsPackageBuilderTests
{
    [Fact]
    public void BuildZip_ContainsExpectedEntries_AndRedactsSecrets()
    {
        var result = new CompareResult(
            new EngineInfo(SchemaLensEngineInfo.EngineName, SchemaLensEngineInfo.Version),
            Summary.Empty,
            Array.Empty<ChangeItem>(),
            new[] { new Warning(WarningSeverity.Info, "Server=db;Password=hunter2;", null, null) });

        var builder = new DiagnosticsPackageBuilder(new ConnectionStringRedactor());
        var bytes = builder.BuildZip(new DiagnosticsInput(
            result,
            "source.dacpac",
            "target.dacpac",
            DateTimeOffset.UtcNow,
            "Drift Audit",
            "Server=db;Password=topsecret;"));

        using var ms = new MemoryStream(bytes);
        using var zip = new ZipArchive(ms, ZipArchiveMode.Read);

        zip.Entries.Select(e => e.FullName).Should().BeEquivalentTo(new[]
        {
            "result.json", "engine-info.json", "summary.txt", "options.json", "error.txt"
        });

        var resultJson = ReadEntry(zip, "result.json");
        resultJson.Should().NotContain("hunter2");
        resultJson.Should().Contain(ConnectionStringRedactor.RedactedMarker);

        var errorTxt = ReadEntry(zip, "error.txt");
        errorTxt.Should().NotContain("topsecret");
        errorTxt.Should().Contain(ConnectionStringRedactor.RedactedMarker);
    }

    private static string ReadEntry(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name)!;
        using var stream = entry.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
