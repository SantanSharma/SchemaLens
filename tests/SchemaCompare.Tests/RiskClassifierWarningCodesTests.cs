using FluentAssertions;
using SchemaLens.Core.Domain;
using SchemaLens.Core.Engine;

namespace SchemaLens.Tests;

public class RiskClassifierWarningCodesTests
{
    private readonly RiskClassifier _classifier = new();

    [Fact]
    public void DropTable_EmitsDropTableCode()
    {
        var warnings = _classifier.Explain(ChangeAction.Drop, ObjectType.Table, "[dbo].[Customer]", Array.Empty<PropertyChange>());
        warnings.Should().ContainSingle(w => w.Code == WarningCodes.DropTable && w.Severity == WarningSeverity.Error);
    }

    [Fact]
    public void DropNonTable_EmitsDropObjectCode()
    {
        var warnings = _classifier.Explain(ChangeAction.Drop, ObjectType.View, "[dbo].[v_Customers]", Array.Empty<PropertyChange>());
        warnings.Should().ContainSingle(w => w.Code == WarningCodes.DropObject);
    }

    [Fact]
    public void ColumnLengthNarrowing_EmitsColumnNarrowingCode()
    {
        var pcs = new[] { new PropertyChange("Length", "100", "50") };
        var warnings = _classifier.Explain(ChangeAction.Alter, ObjectType.Table, "[dbo].[Customer].Name", pcs);
        warnings.Should().ContainSingle(w => w.Code == WarningCodes.ColumnNarrowing);
    }

    [Fact]
    public void ColumnTypeChange_EmitsColumnTypeChangeCode()
    {
        var pcs = new[] { new PropertyChange("Type", "int", "bigint") };
        var warnings = _classifier.Explain(ChangeAction.Alter, ObjectType.Table, "x", pcs);
        warnings.Should().ContainSingle(w => w.Code == WarningCodes.ColumnTypeChange);
    }

    [Fact]
    public void NullableToNotNull_EmitsNullableToNotNullCode()
    {
        var pcs = new[] { new PropertyChange("IsNullable", "True", "False") };
        var warnings = _classifier.Explain(ChangeAction.Alter, ObjectType.Table, "x", pcs);
        warnings.Should().ContainSingle(w => w.Code == WarningCodes.NullableToNotNull);
    }

    [Fact]
    public void CollationChange_EmitsCollationChangeCode()
    {
        var pcs = new[] { new PropertyChange("Collation", "SQL_Latin1_General_CP1_CI_AS", "Latin1_General_CS_AS") };
        var warnings = _classifier.Explain(ChangeAction.Alter, ObjectType.Table, "x", pcs);
        warnings.Should().ContainSingle(w => w.Code == WarningCodes.CollationChange);
    }

    [Fact]
    public void LengthWidening_EmitsNoWarning()
    {
        var pcs = new[] { new PropertyChange("Length", "50", "100") };
        var warnings = _classifier.Explain(ChangeAction.Alter, ObjectType.Table, "x", pcs);
        warnings.Should().BeEmpty();
    }
}
