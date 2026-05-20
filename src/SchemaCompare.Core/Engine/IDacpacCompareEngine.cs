using SchemaLens.Core.Domain;

namespace SchemaLens.Core.Engine;

/// <summary>
/// Public engine surface. Implementations MUST NOT leak any DacFx types
/// (Microsoft.SqlServer.Dac.*) — that boundary is enforced by Decision 4 so
/// the API, CLI, and VSIX never take a hard dependency on DacFx.
/// </summary>
public interface IDacpacCompareEngine
{
    CompareResult CompareDacpacs(string sourcePath, string targetPath, CancellationToken cancellationToken = default);
}
