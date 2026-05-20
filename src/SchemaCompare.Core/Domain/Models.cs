namespace SchemaLens.Core.Domain;

public sealed record EngineInfo(string Name, string Version);

public sealed record Summary(
    int Total,
    int Add,
    int Drop,
    int Alter,
    int Rename,
    int RiskLow,
    int RiskMedium,
    int RiskHigh,
    int RiskCritical)
{
    public static Summary Empty { get; } = new Summary(0, 0, 0, 0, 0, 0, 0, 0, 0);
}

public sealed record Warning(
    WarningSeverity Severity,
    string Message,
    string? ObjectName = null,
    string? Code = null);

public sealed record ChangeItem(
    string Id,
    ObjectType ObjectType,
    string Schema,
    string Name,
    ChangeAction Action,
    RiskLevel Risk,
    string Summary,
    string SourceSql,
    string TargetSql,
    IReadOnlyList<string>? Notes = null,
    IReadOnlyList<Warning>? Warnings = null);

public sealed record CompareResult(
    EngineInfo Engine,
    Summary Summary,
    IReadOnlyList<ChangeItem> Changes,
    IReadOnlyList<Warning> Warnings);
