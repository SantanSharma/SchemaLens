using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using SchemaLens.Api.Configuration;

namespace SchemaLens.Api.Security;

/// <summary>
/// Per-session bearer token check, scoped to <c>/api/*</c> routes (excluding
/// <c>/api/health</c>). Implements SEC-01..06: no secret is ever serialized
/// into a response, into logs, or into the WebView surface. The token is
/// generated at host startup and emitted to stdout exactly once for the
/// parent process to scrape.
/// </summary>
public sealed class BearerTokenMiddleware
{
    private const string AuthHeader = "Authorization";
    private const string BearerPrefix = "Bearer ";

    private readonly RequestDelegate _next;
    private readonly SchemaLensApiOptions _options;

    public BearerTokenMiddleware(RequestDelegate next, IOptions<SchemaLensApiOptions> options)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(options);
        this._next = next;
        this._options = options.Value;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? string.Empty;

        if (!path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
        {
            await this._next(context);
            return;
        }

        if (path.Equals("/api/health", StringComparison.OrdinalIgnoreCase))
        {
            await this._next(context);
            return;
        }

        if (string.IsNullOrEmpty(this._options.BearerToken))
        {
            // Misconfiguration — fail closed.
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await context.Response.WriteAsync("API token is not configured.");
            return;
        }

        if (!context.Request.Headers.TryGetValue(AuthHeader, out var headerValue))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        var raw = headerValue.ToString();
        if (!raw.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        var presented = raw[BearerPrefix.Length..].Trim();
        if (!ConstantTimeEquals(presented, this._options.BearerToken))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        await this._next(context);
    }

    private static bool ConstantTimeEquals(string a, string b)
    {
        var aBytes = System.Text.Encoding.UTF8.GetBytes(a);
        var bBytes = System.Text.Encoding.UTF8.GetBytes(b);
        return CryptographicOperations.FixedTimeEquals(aBytes, bBytes);
    }
}

public static class BearerTokenGenerator
{
    public static string Generate(int byteLength = 32)
    {
        Span<byte> buffer = stackalloc byte[byteLength];
        RandomNumberGenerator.Fill(buffer);
        return Convert.ToBase64String(buffer)
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }
}
