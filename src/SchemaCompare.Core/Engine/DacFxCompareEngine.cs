using Microsoft.SqlServer.Dac.Compare;
using SchemaLens.Core.Domain;

namespace SchemaLens.Core.Engine;

/// <summary>
/// DacFx-backed implementation of <see cref="IDacpacCompareEngine"/>.
/// Loads two <c>.dacpac</c> endpoints, runs DacFx <see cref="SchemaComparison"/>,
/// and hands the raw result to <see cref="CompareResultNormalizer"/> for
/// translation into the normalized domain model.
/// </summary>
public sealed class DacFxCompareEngine : IDacpacCompareEngine
{
    private readonly RiskClassifier _riskClassifier;

    public DacFxCompareEngine() : this(new RiskClassifier())
    {
    }

    public DacFxCompareEngine(RiskClassifier riskClassifier)
    {
        ArgumentNullException.ThrowIfNull(riskClassifier);
        _riskClassifier = riskClassifier;
    }

    public CompareResult CompareDacpacs(string sourcePath, string targetPath, CancellationToken cancellationToken = default)
    {
        var (normalized, _) = RunCompare(sourcePath, targetPath, cancellationToken);
        return normalized;
    }

    /// <summary>
    /// Internal twin of <see cref="CompareDacpacs"/> that also returns the live
    /// DacFx <see cref="SchemaComparisonResult"/> so downstream artifact
    /// writers (e.g. <c>SqlScriptGenerator</c>) can call
    /// <c>GenerateScript</c> without re-running the compare.
    /// </summary>
    internal (CompareResult Normalized, SchemaComparisonResult Raw) RunCompare(
        string sourcePath,
        string targetPath,
        CancellationToken cancellationToken = default)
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

        var sourceEndpoint = new SchemaCompareDacpacEndpoint(sourcePath);
        var targetEndpoint = new SchemaCompareDacpacEndpoint(targetPath);
        var comparison = new SchemaComparison(sourceEndpoint, targetEndpoint);
        var raw = comparison.Compare(cancellationToken);

        var normalizer = new CompareResultNormalizer(_riskClassifier);
        return (normalizer.Normalize(raw), raw);
    }
}
