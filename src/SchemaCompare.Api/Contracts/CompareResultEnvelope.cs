using SchemaLens.Core.Domain;

namespace SchemaLens.Api.Contracts;

/// <summary>
/// Wraps a <see cref="CompareResult"/> with the server-side session id so
/// clients can request derived artifacts (HTML report, deploy script,
/// canonical JSON, diagnostics ZIP) without re-uploading dacpacs.
/// </summary>
public sealed record CompareResultEnvelope(
    Guid SessionId,
    string SourceLabel,
    string TargetLabel,
    DateTimeOffset CreatedAt,
    CompareResult Result);
