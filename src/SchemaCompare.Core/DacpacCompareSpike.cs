using Microsoft.SqlServer.Dac;
using Microsoft.SqlServer.Dac.Compare;
using Microsoft.SqlServer.Dac.Model;

namespace SchemaLens.Core;

/// <summary>
/// Phase 0 spike. Thin wrapper around DacFx <see cref="SchemaComparison"/> used
/// to validate the engine end-to-end before the normalized domain model (Phase 1)
/// lands. Returns the raw DacFx result; no DacFx types are intended to leak out
/// of <see cref="SchemaCompare.Core"/> in the final design (Decision 4).
/// </summary>
public static class DacpacCompareSpike
{
    public static SchemaComparisonResult CompareDacpacs(string sourcePath, string targetPath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);
        if (!File.Exists(sourcePath))
        {
            throw new FileNotFoundException("Source dacpac not found.", sourcePath);
        }
        if (!File.Exists(targetPath))
        {
            throw new FileNotFoundException("Target dacpac not found.", targetPath);
        }

        var source = new SchemaCompareDacpacEndpoint(sourcePath);
        var target = new SchemaCompareDacpacEndpoint(targetPath);
        var comparison = new SchemaComparison(source, target);
        return comparison.Compare(cancellationToken);
    }

    /// <summary>
    /// Builds a <c>.dacpac</c> on disk from a sequence of T-SQL CREATE statements.
    /// Used by the test fixtures to author throwaway models without requiring SSDT.
    /// </summary>
    public static void BuildDacpacFromTSql(string outputPath, string modelName, IEnumerable<string> tsqlScripts, SqlServerVersion sqlVersion = SqlServerVersion.Sql160)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelName);
        ArgumentNullException.ThrowIfNull(tsqlScripts);

        var outputDir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(outputDir) && !Directory.Exists(outputDir))
        {
            Directory.CreateDirectory(outputDir);
        }

        using var model = new TSqlModel(sqlVersion, new TSqlModelOptions());
        foreach (var script in tsqlScripts)
        {
            if (!string.IsNullOrWhiteSpace(script))
            {
                model.AddObjects(script);
            }
        }

        var metadata = new PackageMetadata
        {
            Name = modelName,
            Version = "1.0.0",
            Description = "SchemaLens spike fixture"
        };

        DacPackageExtensions.BuildPackage(outputPath, model, metadata);
    }
}
