using FluentAssertions;
using SchemaLens.Core;

namespace SchemaLens.Tests;

public class SchemaLensEngineInfoTests
{
    [Fact]
    public void EngineInfo_HasExpectedIdentity()
    {
        SchemaLensEngineInfo.EngineName.Should().Be("SchemaLens.Core");
        SchemaLensEngineInfo.Version.Should().NotBeNullOrWhiteSpace();
    }
}
