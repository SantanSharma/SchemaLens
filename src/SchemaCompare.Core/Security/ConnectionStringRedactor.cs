using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace SchemaLens.Core.Security;

/// <summary>
/// Redacts secrets from connection strings and arbitrary text. Used to make
/// sure passwords / tokens never make it into HTML reports, diagnostics
/// bundles, or persisted artifacts.
/// </summary>
public sealed class ConnectionStringRedactor
{
    public const string RedactedMarker = "[REDACTED]";

    private static readonly Regex _freeFormPattern = new(
        @"\b(password|pwd|access[\s_-]?token|user\s*id|uid)\s*=\s*[^;]*",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Parses the given connection string and replaces sensitive properties
    /// with <see cref="RedactedMarker"/>. If the string is not a valid SQL
    /// connection string, falls back to <see cref="RedactArbitrary"/>.
    /// </summary>
    public string Redact(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return string.Empty;
        }

        try
        {
            var builder = new SqlConnectionStringBuilder(connectionString);
            var hasPassword = !string.IsNullOrEmpty(builder.Password);
            var hasUser = !string.IsNullOrEmpty(builder.UserID);

            if (hasPassword)
            {
                builder.Password = RedactedMarker;
            }
            if (hasUser)
            {
                builder.UserID = RedactedMarker;
            }

            // SqlConnectionStringBuilder does not expose AccessToken as a
            // property — handle via the generic regex sweep below.
            return RedactArbitrary(builder.ConnectionString);
        }
        catch (Exception)
        {
            return RedactArbitrary(connectionString);
        }
    }

    /// <summary>
    /// Sweeps arbitrary text (logs, error messages, exception stacks) for
    /// <c>password=...;</c> / <c>pwd=...;</c> / <c>user id=...;</c> /
    /// <c>access token=...;</c> style fragments and replaces the value
    /// portion with <see cref="RedactedMarker"/>. Idempotent — running this
    /// twice has the same effect as running it once.
    /// </summary>
    public string RedactArbitrary(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text ?? string.Empty;
        }

        return _freeFormPattern.Replace(text, match =>
        {
            var key = match.Value.Split('=', 2)[0];
            return $"{key}={RedactedMarker}";
        });
    }
}
