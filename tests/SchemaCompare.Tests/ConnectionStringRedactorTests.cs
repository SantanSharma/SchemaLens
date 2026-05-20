using FluentAssertions;
using SchemaLens.Core.Security;

namespace SchemaLens.Tests;

public class ConnectionStringRedactorTests
{
    private readonly ConnectionStringRedactor _redactor = new();

    [Fact]
    public void Redact_SqlAuthPassword_IsMasked()
    {
        var cs = "Server=tcp:db.example.com;Database=AppDb;User ID=sa;Password=hunter2;";
        var redacted = _redactor.Redact(cs);
        redacted.Should().NotContain("hunter2");
        redacted.Should().Contain(ConnectionStringRedactor.RedactedMarker);
    }

    [Fact]
    public void Redact_IntegratedSecurity_PassesThroughWithoutSecrets()
    {
        var cs = "Server=.;Database=AppDb;Integrated Security=true;";
        var redacted = _redactor.Redact(cs);
        redacted.Should().Contain("AppDb");
        redacted.Should().NotContain(ConnectionStringRedactor.RedactedMarker);
    }

    [Fact]
    public void RedactArbitrary_AccessToken_IsMasked()
    {
        var text = "AccessToken=eyJabc.def.ghi; other=ok";
        var redacted = _redactor.RedactArbitrary(text);
        redacted.Should().NotContain("eyJabc.def.ghi");
        redacted.Should().Contain(ConnectionStringRedactor.RedactedMarker);
        redacted.Should().Contain("other=ok");
    }

    [Fact]
    public void RedactArbitrary_FreeFormPassword_IsMasked()
    {
        var text = "Server=db;pwd=secret123;Database=AppDb";
        var redacted = _redactor.RedactArbitrary(text);
        redacted.Should().NotContain("secret123");
        redacted.Should().Contain("Database=AppDb");
    }

    [Fact]
    public void RedactArbitrary_Idempotent()
    {
        var text = "Password=hunter2;X=1";
        var once = _redactor.RedactArbitrary(text);
        var twice = _redactor.RedactArbitrary(once);
        twice.Should().Be(once);
        twice.Should().NotContain("hunter2");
    }

    [Fact]
    public void Redact_NullOrEmpty_ReturnsEmpty()
    {
        _redactor.Redact(null).Should().Be(string.Empty);
        _redactor.Redact("   ").Should().Be(string.Empty);
    }
}
