namespace SchemaLens.Api.Configuration;

/// <summary>
/// Bound from the <c>SchemaLens</c> configuration section and any
/// <c>SCHEMALENS_*</c> environment variables. All defaults are tuned for
/// the local-only spawn from the VSIX or CLI (SEC-01..06).
/// </summary>
public sealed class SchemaLensApiOptions
{
    public const string SectionName = "SchemaLens";

    /// <summary>
    /// Loopback address. Public binding is not supported.
    /// </summary>
    public string Host { get; set; } = "127.0.0.1";

    /// <summary>
    /// 0 means "let the OS pick a free port" — the chosen port is printed to
    /// stdout in the format <c>SCHEMALENS_PORT=NNNN</c> so the parent process
    /// (VSIX/CLI) can scrape it.
    /// </summary>
    public int Port { get; set; }

    /// <summary>
    /// Bearer token required on every <c>/api/*</c> endpoint except
    /// <c>/api/health</c>. When empty at startup, a cryptographically random
    /// token is generated and printed to stdout as
    /// <c>SCHEMALENS_TOKEN=...</c>.
    /// </summary>
    public string BearerToken { get; set; } = string.Empty;

    /// <summary>
    /// Comma-separated list of origins allowed by CORS. Defaults cover the
    /// Vite dev server on both <c>localhost</c> and <c>127.0.0.1</c>.
    /// </summary>
    public string AllowedOrigins { get; set; } = "http://localhost:5173,http://127.0.0.1:5173";

    /// <summary>
    /// Maximum dacpac upload size in bytes. 100 MB by default — DacFx
    /// dacpacs are typically a few MB but generated ones can balloon.
    /// </summary>
    public long MaxUploadBytes { get; set; } = 100L * 1024 * 1024;

    public IReadOnlyList<string> GetAllowedOriginsList()
    {
        if (string.IsNullOrWhiteSpace(AllowedOrigins))
        {
            return Array.Empty<string>();
        }
        return AllowedOrigins
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToArray();
    }
}
