using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Options;
using SchemaLens.Api;
using SchemaLens.Api.Configuration;
using SchemaLens.Api.Security;
using SchemaLens.Api.Sessions;
using SchemaLens.Core.Artifacts;
using SchemaLens.Core.Engine;
using SchemaLens.Core.Security;

var builder = WebApplication.CreateBuilder(args);

// --- options ---------------------------------------------------------------

builder.Services
    .AddOptions<SchemaLensApiOptions>()
    .Bind(builder.Configuration.GetSection(SchemaLensApiOptions.SectionName))
    .Configure(opts =>
    {
        var envToken = Environment.GetEnvironmentVariable("SCHEMALENS_TOKEN");
        if (!string.IsNullOrWhiteSpace(envToken))
        {
            opts.BearerToken = envToken;
        }
        if (string.IsNullOrWhiteSpace(opts.BearerToken))
        {
            opts.BearerToken = BearerTokenGenerator.Generate();
        }

        var envPort = Environment.GetEnvironmentVariable("SCHEMALENS_PORT");
        if (int.TryParse(envPort, out var port) && port is > 0 and < 65536)
        {
            opts.Port = port;
        }
    });

// --- json -----------------------------------------------------------------

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.SerializerOptions.DictionaryKeyPolicy = JsonNamingPolicy.CamelCase;
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});

// --- core services --------------------------------------------------------

builder.Services.AddSingleton<RiskClassifier>();
builder.Services.AddSingleton<DacFxCompareEngine>();
builder.Services.AddSingleton<IDacpacCompareEngine>(sp => sp.GetRequiredService<DacFxCompareEngine>());
builder.Services.AddSingleton<CompareSessionStore>();
builder.Services.AddSingleton<ConnectionStringRedactor>();
builder.Services.AddSingleton<HtmlReportWriter>();
builder.Services.AddSingleton<SqlScriptGenerator>();
builder.Services.AddSingleton<DiagnosticsPackageBuilder>();

// --- cors -----------------------------------------------------------------

const string CorsPolicy = "SchemaLensCockpit";
builder.Services.AddCors(options =>
{
    options.AddPolicy(CorsPolicy, policy =>
    {
        var origins = builder.Configuration
            .GetSection(SchemaLensApiOptions.SectionName)
            .Get<SchemaLensApiOptions>()?
            .GetAllowedOriginsList()
            ?? new SchemaLensApiOptions().GetAllowedOriginsList();

        policy
            .WithOrigins(origins.ToArray())
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

// --- swagger (dev only) ---------------------------------------------------

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// --- kestrel binding (loopback only) --------------------------------------
// WebApplicationFactory swaps in TestServer for integration tests; these
// Kestrel options are ignored in that path so no test-host detection needed.

builder.WebHost.UseKestrel(kestrel =>
{
    var options = kestrel.ApplicationServices
        .GetRequiredService<IOptions<SchemaLensApiOptions>>().Value;
    var address = System.Net.IPAddress.Parse(options.Host);
    kestrel.Listen(address, options.Port, listenOptions =>
    {
        listenOptions.Protocols = HttpProtocols.Http1AndHttp2;
    });
});

var app = builder.Build();

// --- startup banner (token + port) ---------------------------------------

var resolvedOptions = app.Services.GetRequiredService<IOptions<SchemaLensApiOptions>>().Value;
var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
lifetime.ApplicationStarted.Register(() =>
{
    var addresses = app.Services.GetService<Microsoft.AspNetCore.Hosting.Server.IServer>()?
        .Features
        .Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()?
        .Addresses;
    var bound = addresses?.FirstOrDefault() ?? $"http://{resolvedOptions.Host}:{resolvedOptions.Port}";

    // SEC-04: the token is emitted on stdout exactly once for the parent
    // process to consume. It is never written to ILogger and never returned
    // in any HTTP response.
    Console.Out.WriteLine($"SCHEMALENS_URL={bound}");
    Console.Out.WriteLine($"SCHEMALENS_TOKEN={resolvedOptions.BearerToken}");
    Console.Out.Flush();
});

// --- pipeline -------------------------------------------------------------

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors(CorsPolicy);
app.UseMiddleware<BearerTokenMiddleware>();
app.MapSchemaLensEndpoints();

app.Run();

// Exposed so WebApplicationFactory<Program> can pick it up from the test project.
public partial class Program;


