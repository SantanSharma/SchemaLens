using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using SchemaLens.Api.Contracts;
using SchemaLens.Core;
using SchemaLens.Core.Domain;
using Xunit.Abstractions;

namespace SchemaLens.Tests;

/// <summary>
/// Phase 2 integration tests for the local-only SchemaLens API.
/// Verifies:
///  * <c>/api/health</c> is anonymous (SEC: liveness allowed without token).
///  * Every other <c>/api/*</c> requires a valid bearer token.
///  * <c>/api/compare/dacpacs</c> returns a normalized <see cref="CompareResult"/>.
///  * <c>/api/compare/upload</c> handles multipart dacpac uploads.
/// </summary>
public class ApiCompareEndpointsTests : IClassFixture<SchemaLensApiFactory>, IDisposable
{
    private const string TestToken = "phase-2-integration-test-token";

    private readonly SchemaLensApiFactory _factory;
    private readonly ITestOutputHelper _output;
    private readonly string _workDir;
    private readonly JsonSerializerOptions _json;

    public ApiCompareEndpointsTests(SchemaLensApiFactory factory, ITestOutputHelper output)
    {
        _factory = factory;
        _output = output;
        _workDir = Path.Combine(Path.GetTempPath(), "schemalens-api-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_workDir);
        _json = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
        };
    }

    [Fact]
    public async Task Health_DoesNotRequireAuth()
    {
        using var client = _factory.CreateClient();
        var response = await client.GetAsync("/api/health");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task EngineInfo_WithoutAuth_Returns401()
    {
        using var client = _factory.CreateClient();
        var response = await client.GetAsync("/api/engine");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task EngineInfo_WithBogusToken_Returns401()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "nope");
        var response = await client.GetAsync("/api/engine");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task EngineInfo_WithValidToken_Returns200_AndCorrectIdentity()
    {
        using var client = CreateAuthenticatedClient();
        var info = await client.GetFromJsonAsync<EngineInfo>("/api/engine", _json);

        info.Should().NotBeNull();
        info!.Name.Should().Be(SchemaLensEngineInfo.EngineName);
        info.Version.Should().Be(SchemaLensEngineInfo.Version);
    }

    [Fact]
    public async Task CompareDacpacs_HappyPath_ReturnsNormalizedResult()
    {
        var (sourcePath, targetPath) = BuildShrinkFixture();

        using var client = CreateAuthenticatedClient();
        var response = await client.PostAsJsonAsync("/api/compare/dacpacs", new
        {
            sourcePath,
            targetPath
        }, _json);

        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var envelope = await response.Content.ReadFromJsonAsync<CompareResultEnvelope>(_json);
        envelope.Should().NotBeNull();
        envelope!.SessionId.Should().NotBe(Guid.Empty);
        var result = envelope.Result;
        DumpResult(result);

        result.Should().NotBeNull();
        result!.Engine.Name.Should().Be(SchemaLensEngineInfo.EngineName);
        result.Changes.Should().ContainSingle();
        var change = result.Changes[0];
        change.Schema.Should().Be("dbo");
        change.Name.Should().Be("Customer");
        change.Action.Should().Be(ChangeAction.Alter);
        change.Risk.Should().Be(RiskLevel.High);
        result.Summary.Total.Should().Be(1);
        result.Summary.RiskHigh.Should().Be(1);
    }

    [Fact]
    public async Task CompareDacpacs_MissingSourcePath_Returns404()
    {
        using var client = CreateAuthenticatedClient();
        var response = await client.PostAsJsonAsync("/api/compare/dacpacs", new
        {
            sourcePath = Path.Combine(_workDir, "does-not-exist.dacpac"),
            targetPath = Path.Combine(_workDir, "also-not-real.dacpac")
        }, _json);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CompareDacpacs_EmptyBody_Returns400()
    {
        using var client = CreateAuthenticatedClient();
        var response = await client.PostAsJsonAsync("/api/compare/dacpacs", new
        {
            sourcePath = "",
            targetPath = ""
        }, _json);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task CompareUpload_HappyPath_ReturnsNormalizedResult()
    {
        var (sourcePath, targetPath) = BuildShrinkFixture();

        using var client = CreateAuthenticatedClient();
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(await File.ReadAllBytesAsync(sourcePath))
        {
            Headers = { ContentType = new MediaTypeHeaderValue("application/octet-stream") }
        }, "source", "source.dacpac");
        form.Add(new ByteArrayContent(await File.ReadAllBytesAsync(targetPath))
        {
            Headers = { ContentType = new MediaTypeHeaderValue("application/octet-stream") }
        }, "target", "target.dacpac");

        var response = await client.PostAsync("/api/compare/upload", form);
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var envelope = await response.Content.ReadFromJsonAsync<CompareResultEnvelope>(_json);
        envelope.Should().NotBeNull();
        envelope!.SessionId.Should().NotBe(Guid.Empty);
        envelope.Result.Changes.Should().ContainSingle(c => c.Name == "Customer" && c.Risk == RiskLevel.High);
    }

    [Fact]
    public async Task CompareUpload_MissingPart_Returns400()
    {
        using var client = CreateAuthenticatedClient();
        using var form = new MultipartFormDataContent
        {
            { new ByteArrayContent(new byte[] { 1, 2, 3 }), "source", "source.dacpac" }
        };

        var response = await client.PostAsync("/api/compare/upload", form);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    private HttpClient CreateAuthenticatedClient()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestToken);
        return client;
    }

    private (string sourcePath, string targetPath) BuildShrinkFixture()
    {
        var sourcePath = Path.Combine(_workDir, "source.dacpac");
        var targetPath = Path.Combine(_workDir, "target.dacpac");
        DacpacCompareSpike.BuildDacpacFromTSql(sourcePath, "ApiTest.Source", new[]
        {
            "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NOT NULL);"
        });
        DacpacCompareSpike.BuildDacpacFromTSql(targetPath, "ApiTest.Target", new[]
        {
            "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(50) NOT NULL);"
        });
        return (sourcePath, targetPath);
    }

    private void DumpResult(CompareResult? result)
    {
        if (result is null)
        {
            _output.WriteLine("<null result>");
            return;
        }
        _output.WriteLine($"Engine: {result.Engine.Name} {result.Engine.Version}");
        _output.WriteLine($"Summary: total={result.Summary.Total} risk H={result.Summary.RiskHigh}");
        foreach (var c in result.Changes)
        {
            _output.WriteLine($"  - [{c.Action}] {c.ObjectType} [{c.Schema}].[{c.Name}] risk={c.Risk}");
        }
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_workDir))
            {
                Directory.Delete(_workDir, recursive: true);
            }
        }
        catch
        {
            // best-effort cleanup
        }
        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// Configures <see cref="WebApplicationFactory{TEntryPoint}"/> with a known
/// bearer token so the integration tests don't have to scrape stdout.
/// </summary>
public sealed class SchemaLensApiFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SchemaLens:BearerToken"] = "phase-2-integration-test-token"
            });
        });
    }
}
