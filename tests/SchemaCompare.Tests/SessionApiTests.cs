using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using SchemaLens.Api.Contracts;
using SchemaLens.Core;
using SchemaLens.Core.Domain;

namespace SchemaLens.Tests;

public class SessionApiTests : IClassFixture<SchemaLensApiFactory>, IDisposable
{
    private const string TestToken = "phase-2-integration-test-token";

    private readonly SchemaLensApiFactory _factory;
    private readonly string _workDir;
    private readonly JsonSerializerOptions _json;

    public SessionApiTests(SchemaLensApiFactory factory)
    {
        _factory = factory;
        _workDir = Path.Combine(Path.GetTempPath(), "schemalens-session-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_workDir);
        _json = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
        };
    }

    [Fact]
    public async Task UploadThenDownloadAllArtifacts_RoundTrip()
    {
        using var client = CreateAuthenticatedClient();
        var sessionId = await UploadAndGetSessionId(client);

        var getSession = await client.GetAsync($"/api/sessions/{sessionId}");
        getSession.StatusCode.Should().Be(HttpStatusCode.OK);

        var report = await client.PostAsync($"/api/sessions/{sessionId}/report", content: null);
        report.StatusCode.Should().Be(HttpStatusCode.OK);
        report.Content.Headers.ContentType!.MediaType.Should().Be("text/html");
        (await report.Content.ReadAsStringAsync()).Should().Contain("<title>SchemaLens compare report</title>");

        var script = await client.PostAsync($"/api/sessions/{sessionId}/script", content: null);
        script.StatusCode.Should().Be(HttpStatusCode.OK);
        script.Content.Headers.ContentType!.MediaType.Should().Be("text/plain");
        (await script.Content.ReadAsStringAsync()).Length.Should().BeGreaterThan(0);

        var json = await client.PostAsync($"/api/sessions/{sessionId}/json", content: null);
        json.StatusCode.Should().Be(HttpStatusCode.OK);
        json.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        var roundTrip = await json.Content.ReadFromJsonAsync<CompareResult>(_json);
        roundTrip.Should().NotBeNull();
        roundTrip!.Changes.Should().ContainSingle();

        var diag = await client.PostAsync($"/api/sessions/{sessionId}/diagnostics", content: null);
        diag.StatusCode.Should().Be(HttpStatusCode.OK);
        diag.Content.Headers.ContentType!.MediaType.Should().Be("application/zip");
        var bytes = await diag.Content.ReadAsByteArrayAsync();
        bytes.Length.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task UnknownSessionId_Returns404()
    {
        using var client = CreateAuthenticatedClient();
        var nope = Guid.NewGuid();
        var response = await client.PostAsync($"/api/sessions/{nope}/report", content: null);
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task SessionEndpoints_RequireBearer()
    {
        using var client = _factory.CreateClient();
        var response = await client.GetAsync($"/api/sessions/{Guid.NewGuid()}");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private async Task<Guid> UploadAndGetSessionId(HttpClient client)
    {
        var sourcePath = Path.Combine(_workDir, "source.dacpac");
        var targetPath = Path.Combine(_workDir, "target.dacpac");
        DacpacCompareSpike.BuildDacpacFromTSql(sourcePath, "Sess.Source", new[]
        {
            "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(100) NOT NULL);"
        });
        DacpacCompareSpike.BuildDacpacFromTSql(targetPath, "Sess.Target", new[]
        {
            "CREATE TABLE [dbo].[Customer] ([Id] INT NOT NULL PRIMARY KEY, [Name] NVARCHAR(50) NOT NULL);"
        });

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
        response.EnsureSuccessStatusCode();
        var envelope = await response.Content.ReadFromJsonAsync<CompareResultEnvelope>(_json);
        envelope.Should().NotBeNull();
        return envelope!.SessionId;
    }

    private HttpClient CreateAuthenticatedClient()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestToken);
        return client;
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
