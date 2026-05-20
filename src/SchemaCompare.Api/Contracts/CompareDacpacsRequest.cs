namespace SchemaLens.Api.Contracts;

/// <summary>
/// Body for <c>POST /api/compare/dacpacs</c>. Paths must be absolute and
/// readable by the API process. The endpoint is loopback-only, so accepting
/// local file paths is consistent with the threat model — but the paths are
/// validated before the engine touches them.
/// </summary>
public sealed record CompareDacpacsRequest(string SourcePath, string TargetPath);
