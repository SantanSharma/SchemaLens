using SchemaLens.Core.Domain;

namespace SchemaLens.Core.Engine;

/// <summary>
/// Rule-based first cut. Inputs are pre-collected so the classifier has no
/// dependency on DacFx types. Future iterations can layer in heuristics from
/// the DacDeployOptions warnings or static analysis of object dependencies.
/// </summary>
public sealed class RiskClassifier
{
    public RiskLevel Classify(ChangeAction action, ObjectType objectType, IReadOnlyList<PropertyChange> propertyChanges)
    {
        ArgumentNullException.ThrowIfNull(propertyChanges);

        // Drops are always at least High — data loss potential.
        if (action == ChangeAction.Drop)
        {
            return objectType == ObjectType.Table ? RiskLevel.Critical : RiskLevel.High;
        }

        // Property-level rules only fire for Alter. For Add/Rename/NoOp the
        // property children describe the initial shape of the new object,
        // not a delta — scoring them would produce false positives.
        if (action != ChangeAction.Alter)
        {
            return RiskLevel.Low;
        }

        var highest = RiskLevel.Low;

        foreach (var pc in propertyChanges)
        {
            var risk = ClassifyProperty(pc);
            if (risk > highest)
            {
                highest = risk;
            }
        }

        return highest;
    }

    /// <summary>
    /// Returns spec-defined risk warning codes (§6) that describe WHY a change
    /// scored its risk level. Pure projection over the same inputs as
    /// <see cref="Classify"/> — no side effects, safe to call twice.
    /// </summary>
    public IReadOnlyList<Warning> Explain(
        ChangeAction action,
        ObjectType objectType,
        string objectName,
        IReadOnlyList<PropertyChange> propertyChanges)
    {
        ArgumentNullException.ThrowIfNull(propertyChanges);
        var sink = new List<Warning>();

        if (action == ChangeAction.Drop)
        {
            if (objectType == ObjectType.Table)
            {
                sink.Add(new Warning(
                    WarningSeverity.Error,
                    "Dropping a table deletes all of its rows.",
                    objectName,
                    WarningCodes.DropTable));
            }
            else
            {
                sink.Add(new Warning(
                    WarningSeverity.Warning,
                    $"Dropping {objectType} '{objectName}' may break dependent objects.",
                    objectName,
                    WarningCodes.DropObject));
            }
            return sink;
        }

        if (action != ChangeAction.Alter)
        {
            return sink;
        }

        foreach (var pc in propertyChanges)
        {
            ExplainProperty(pc, objectName, sink);
        }
        return sink;
    }

    private static void ExplainProperty(PropertyChange pc, string objectName, List<Warning> sink)
    {
        if (pc.Name.Equals("Type", StringComparison.OrdinalIgnoreCase))
        {
            sink.Add(new Warning(
                WarningSeverity.Warning,
                $"Column type changed from '{pc.SourceValue}' to '{pc.TargetValue}'. Conversion may fail or lose data.",
                objectName,
                WarningCodes.ColumnTypeChange));
            return;
        }

        if (pc.Name.Equals("Length", StringComparison.OrdinalIgnoreCase))
        {
            if (int.TryParse(pc.SourceValue, out var src) && int.TryParse(pc.TargetValue, out var tgt) && tgt < src)
            {
                sink.Add(new Warning(
                    WarningSeverity.Warning,
                    $"Column length narrowed from {src} to {tgt}. Existing values longer than {tgt} will fail.",
                    objectName,
                    WarningCodes.ColumnNarrowing));
            }
            return;
        }

        if (pc.Name.Equals("Precision", StringComparison.OrdinalIgnoreCase))
        {
            if (int.TryParse(pc.SourceValue, out var src) && int.TryParse(pc.TargetValue, out var tgt) && tgt < src)
            {
                sink.Add(new Warning(
                    WarningSeverity.Warning,
                    $"Numeric precision narrowed from {src} to {tgt}.",
                    objectName,
                    WarningCodes.ColumnNarrowing));
            }
            return;
        }

        if (pc.Name.Equals("IsNullable", StringComparison.OrdinalIgnoreCase)
            && IsTruthy(pc.SourceValue) && !IsTruthy(pc.TargetValue))
        {
            sink.Add(new Warning(
                WarningSeverity.Warning,
                "Column changed from nullable to NOT NULL. Existing NULL rows will fail the constraint.",
                objectName,
                WarningCodes.NullableToNotNull));
            return;
        }

        if (pc.Name.Equals("Collation", StringComparison.OrdinalIgnoreCase))
        {
            sink.Add(new Warning(
                WarningSeverity.Info,
                $"Collation changed from '{pc.SourceValue}' to '{pc.TargetValue}'. Sort order and case-sensitivity may change.",
                objectName,
                WarningCodes.CollationChange));
        }
    }

    private static RiskLevel ClassifyProperty(PropertyChange pc)
    {
        // SQL data-type change — almost always High (silent truncation, conversion loss).
        if (pc.Name.Equals("Type", StringComparison.OrdinalIgnoreCase))
        {
            return RiskLevel.High;
        }

        // Length shrink (NVARCHAR(100) -> NVARCHAR(50)) — High.
        if (pc.Name.Equals("Length", StringComparison.OrdinalIgnoreCase))
        {
            if (TryParseInt(pc.SourceValue, out var src) && TryParseInt(pc.TargetValue, out var tgt))
            {
                if (tgt < src)
                {
                    return RiskLevel.High;
                }
                return RiskLevel.Low;
            }
            return RiskLevel.Medium;
        }

        // Precision shrink on numeric — High.
        if (pc.Name.Equals("Precision", StringComparison.OrdinalIgnoreCase))
        {
            if (TryParseInt(pc.SourceValue, out var src) && TryParseInt(pc.TargetValue, out var tgt) && tgt < src)
            {
                return RiskLevel.High;
            }
            return RiskLevel.Low;
        }

        // Nullable tightened (true -> false) — Medium (existing nulls would fail).
        if (pc.Name.Equals("IsNullable", StringComparison.OrdinalIgnoreCase))
        {
            if (IsTruthy(pc.SourceValue) && !IsTruthy(pc.TargetValue))
            {
                return RiskLevel.Medium;
            }
            return RiskLevel.Low;
        }

        // Collation change — Medium.
        if (pc.Name.Equals("Collation", StringComparison.OrdinalIgnoreCase))
        {
            return RiskLevel.Medium;
        }

        return RiskLevel.Low;
    }

    private static bool TryParseInt(string? value, out int result)
    {
        return int.TryParse(value, out result);
    }

    private static bool IsTruthy(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }
        return value.Equals("True", StringComparison.OrdinalIgnoreCase)
            || value.Equals("1", StringComparison.Ordinal);
    }
}

/// <summary>
/// Property-level delta extracted from a DacFx child <c>SchemaDifference</c>.
/// Kept DacFx-free so it can be unit-tested without DacFx fixtures.
/// </summary>
public sealed record PropertyChange(string Name, string? SourceValue, string? TargetValue);

/// <summary>
/// Spec §6 warning codes attached to <see cref="Warning.Code"/> so cockpit
/// and CLI consumers can render documentation links / filtering.
/// </summary>
public static class WarningCodes
{
    public const string DropTable = "DROP_TABLE";
    public const string DropObject = "DROP_OBJECT";
    public const string DropColumn = "DROP_COLUMN";
    public const string ColumnNarrowing = "COLUMN_NARROWING";
    public const string ColumnTypeChange = "COLUMN_TYPE_CHANGE";
    public const string NullableToNotNull = "NULLABLE_TO_NOT_NULL";
    public const string CollationChange = "COLLATION_CHANGE";
}
