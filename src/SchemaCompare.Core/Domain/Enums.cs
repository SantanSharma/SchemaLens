namespace SchemaLens.Core.Domain;

/// <summary>
/// Action this change applies to the target, expressed in the
/// <c>source -&gt; target</c> direction (i.e. "what the candidate target
/// introduces relative to the baseline source"). Note that this is the
/// inverse of <c>Microsoft.SqlServer.Dac.Compare.SchemaUpdateAction</c>,
/// which is expressed in the deployment direction (target updated to match
/// source). See <see cref="SchemaLens.Core.Engine.CompareResultNormalizer"/>.
/// </summary>
public enum ChangeAction
{
    NoOp = 0,
    Add,
    Drop,
    Alter,
    Rename
}

public enum RiskLevel
{
    Low = 0,
    Medium,
    High,
    Critical
}

public enum ObjectType
{
    Other = 0,
    Table,
    View,
    StoredProcedure,
    Function,
    Index,
    Constraint,
    Schema,
    Sequence,
    User,
    Role,
    Permission,
    Trigger,
    Synonym
}

public enum WarningSeverity
{
    Info = 0,
    Warning,
    Error
}
