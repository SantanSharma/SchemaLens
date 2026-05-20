using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;
using SchemaLens.Api.Configuration;
using SchemaLens.Api.Contracts;
using SchemaLens.Api.Sessions;
using SchemaLens.Core;
using SchemaLens.Core.Artifacts;
using SchemaLens.Core.Domain;
using SchemaLens.Core.Engine;

namespace SchemaLens.Api;

/// <summary>
/// Wires up the SchemaLens HTTP surface. Endpoints fall into four buckets:
/// <list type="bullet">
///   <item><description><c>/api/health</c> — anonymous liveness probe.</description></item>
///   <item><description><c>/api/engine</c> — engine identity for handshake.</description></item>
///   <item><description><c>/api/compare/*</c> — the actual schema-compare work.</description></item>
///   <item><description><c>/api/sessions/*</c> — derived artifact downloads.</description></item>
/// </list>
/// Anything under <c>/api/*</c> (except <c>/api/health</c>) is gated by the
/// bearer token middleware.
/// </summary>
public static class CompareEndpoints
{
    public static IEndpointRouteBuilder MapSchemaLensEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/health", () => Results.Ok(new
        {
            status = "ok",
            engine = SchemaLensEngineInfo.EngineName,
            version = SchemaLensEngineInfo.Version
        })).WithName("Health");

        endpoints.MapGet("/api/engine", () => Results.Ok(
            new EngineInfo(SchemaLensEngineInfo.EngineName, SchemaLensEngineInfo.Version)))
            .WithName("EngineInfo");

        endpoints.MapPost("/api/compare/dacpacs", CompareDacpacs)
            .WithName("CompareDacpacs");

        endpoints.MapPost("/api/compare/upload", CompareUpload)
            .WithName("CompareUpload")
            .DisableAntiforgery();

        endpoints.MapGet("/api/sessions/{id:guid}", GetSession)
            .WithName("GetSession");
        endpoints.MapPost("/api/sessions/{id:guid}/script", DownloadScript)
            .WithName("DownloadScript");
        endpoints.MapPost("/api/sessions/{id:guid}/report", DownloadReport)
            .WithName("DownloadReport");
        endpoints.MapPost("/api/sessions/{id:guid}/json", DownloadJson)
            .WithName("DownloadJson");
        endpoints.MapPost("/api/sessions/{id:guid}/diagnostics", DownloadDiagnostics)
            .WithName("DownloadDiagnostics");

        return endpoints;
    }

    private static IResult CompareDacpacs(
        [FromBody] CompareDacpacsRequest request,
        [FromServices] DacFxCompareEngine engine,
        [FromServices] CompareSessionStore sessions,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return Results.BadRequest(new { error = "Request body is required." });
        }
        if (string.IsNullOrWhiteSpace(request.SourcePath) || string.IsNullOrWhiteSpace(request.TargetPath))
        {
            return Results.BadRequest(new { error = "Both sourcePath and targetPath are required." });
        }
        if (!File.Exists(request.SourcePath))
        {
            return Results.NotFound(new { error = "sourcePath does not exist.", path = request.SourcePath });
        }
        if (!File.Exists(request.TargetPath))
        {
            return Results.NotFound(new { error = "targetPath does not exist.", path = request.TargetPath });
        }

        var (normalized, raw) = engine.RunCompare(request.SourcePath, request.TargetPath, cancellationToken);
        var session = sessions.Add(
            normalized,
            raw,
            Path.GetFileName(request.SourcePath),
            Path.GetFileName(request.TargetPath));
        return Results.Ok(ToEnvelope(session));
    }

    private static async Task<IResult> CompareUpload(
        HttpRequest request,
        [FromServices] DacFxCompareEngine engine,
        [FromServices] CompareSessionStore sessions,
        [FromServices] IOptions<SchemaLensApiOptions> options,
        CancellationToken cancellationToken)
    {
        if (!request.HasFormContentType)
        {
            return Results.BadRequest(new { error = "multipart/form-data required." });
        }

        var form = await request.ReadFormAsync(cancellationToken);
        var source = form.Files.GetFile("source");
        var target = form.Files.GetFile("target");

        if (source is null || target is null)
        {
            return Results.BadRequest(new { error = "Two file parts named 'source' and 'target' are required." });
        }

        var maxBytes = options.Value.MaxUploadBytes;
        if (source.Length > maxBytes || target.Length > maxBytes)
        {
            return Results.BadRequest(new { error = $"File exceeds maximum upload size of {maxBytes} bytes." });
        }

        var workDir = Path.Combine(Path.GetTempPath(), "schemalens-upload-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workDir);

        try
        {
            var sourcePath = Path.Combine(workDir, "source.dacpac");
            var targetPath = Path.Combine(workDir, "target.dacpac");

            await SaveAsync(source, sourcePath, cancellationToken);
            await SaveAsync(target, targetPath, cancellationToken);

            var (normalized, raw) = engine.RunCompare(sourcePath, targetPath, cancellationToken);
            var session = sessions.Add(
                normalized,
                raw,
                string.IsNullOrWhiteSpace(source.FileName) ? "source.dacpac" : source.FileName,
                string.IsNullOrWhiteSpace(target.FileName) ? "target.dacpac" : target.FileName);
            return Results.Ok(ToEnvelope(session));
        }
        finally
        {
            try
            {
                Directory.Delete(workDir, recursive: true);
            }
            catch
            {
                // best-effort cleanup
            }
        }
    }

    private static IResult GetSession(Guid id, [FromServices] CompareSessionStore sessions)
    {
        if (!sessions.TryGet(id, out var session))
        {
            return Results.NotFound(new { error = "Session not found.", sessionId = id });
        }
        return Results.Ok(ToEnvelope(session));
    }

    private static IResult DownloadScript(
        Guid id,
        [FromServices] CompareSessionStore sessions,
        [FromServices] SqlScriptGenerator generator)
    {
        if (!sessions.TryGet(id, out var session))
        {
            return Results.NotFound(new { error = "Session not found.", sessionId = id });
        }
        var script = generator.GenerateDeployScript(session.Raw);
        return Results.Text(script, "text/plain; charset=utf-8");
    }

    private static IResult DownloadReport(
        Guid id,
        [FromServices] CompareSessionStore sessions,
        [FromServices] HtmlReportWriter writer)
    {
        if (!sessions.TryGet(id, out var session))
        {
            return Results.NotFound(new { error = "Session not found.", sessionId = id });
        }
        var html = writer.RenderReport(session.Result, new ReportMetadata(
            session.SourceLabel,
            session.TargetLabel,
            session.CreatedAt,
            session.Profile));
        return Results.Text(html, "text/html; charset=utf-8");
    }

    private static IResult DownloadJson(Guid id, [FromServices] CompareSessionStore sessions)
    {
        if (!sessions.TryGet(id, out var session))
        {
            return Results.NotFound(new { error = "Session not found.", sessionId = id });
        }
        return Results.Json(session.Result);
    }

    private static IResult DownloadDiagnostics(
        Guid id,
        [FromServices] CompareSessionStore sessions,
        [FromServices] DiagnosticsPackageBuilder builder)
    {
        if (!sessions.TryGet(id, out var session))
        {
            return Results.NotFound(new { error = "Session not found.", sessionId = id });
        }
        var bytes = builder.BuildZip(new DiagnosticsInput(
            session.Result,
            session.SourceLabel,
            session.TargetLabel,
            session.CreatedAt,
            session.Profile));
        return Results.File(bytes, "application/zip", $"schemalens-diagnostics-{id:N}.zip");
    }

    private static CompareResultEnvelope ToEnvelope(CompareSession session) =>
        new(session.Id, session.SourceLabel, session.TargetLabel, session.CreatedAt, session.Result);

    private static async Task SaveAsync(IFormFile file, string destination, CancellationToken cancellationToken)
    {
        await using var stream = File.Create(destination);
        await file.CopyToAsync(stream, cancellationToken);
    }
}
