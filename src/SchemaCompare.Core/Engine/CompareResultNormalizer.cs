using Microsoft.SqlServer.Dac.Compare;
using Microsoft.SqlServer.Dac.Model;
using SchemaLens.Core.Domain;

namespace SchemaLens.Core.Engine;

/// <summary>
/// Translates a raw DacFx <see cref="SchemaComparisonResult"/> into the
/// normalized <see cref="CompareResult"/> the rest of SchemaLens consumes.
///
/// <para>Two key transforms happen here:</para>
/// <list type="number">
///   <item><description>
///   <b>Direction flip.</b> DacFx expresses diffs in the deployment direction
///   ("update target to match source"). SchemaLens displays them in the
///   review direction ("what does the candidate target introduce over the
///   baseline source"). So <c>SchemaUpdateAction.Add</c> (source has it,
///   target missing) becomes <see cref="ChangeAction.Drop"/>, and
///   <c>SchemaUpdateAction.Delete</c> becomes <see cref="ChangeAction.Add"/>.
///   </description></item>
///   <item><description>
///   <b>Property-tree collapse.</b> DacFx emits per-property children
///   (<c>Table &gt; Column &gt; IsNullable</c>). We fold those into a single
///   top-level <see cref="ChangeItem"/> with a list of
///   <see cref="PropertyChange"/> notes, then ask the
///   <see cref="RiskClassifier"/> to score them.
///   </description></item>
/// </list>
/// </summary>
internal sealed class CompareResultNormalizer
{
    private readonly RiskClassifier _riskClassifier;

    public CompareResultNormalizer(RiskClassifier riskClassifier)
    {
        ArgumentNullException.ThrowIfNull(riskClassifier);
        _riskClassifier = riskClassifier;
    }

    public CompareResult Normalize(SchemaComparisonResult raw)
    {
        ArgumentNullException.ThrowIfNull(raw);

        var changes = new List<ChangeItem>();
        var warnings = new List<Warning>();

        if (!raw.IsValid)
        {
            warnings.Add(new Warning(
                WarningSeverity.Error,
                "Schema model is not valid; results may be incomplete."));
        }

        var topLevel = raw.Differences ?? Enumerable.Empty<SchemaDifference>();
        foreach (var diff in topLevel)
        {
            var item = TryNormalize(diff);
            if (item is not null)
            {
                changes.Add(item);
            }
        }

        var summary = BuildSummary(changes);
        var engine = new EngineInfo(SchemaLensEngineInfo.EngineName, SchemaLensEngineInfo.Version);
        return new CompareResult(engine, summary, changes, warnings);
    }

    private ChangeItem? TryNormalize(SchemaDifference diff)
    {
        var anchor = diff.SourceObject ?? diff.TargetObject;
        if (anchor is null)
        {
            // Property-only diff at top-level — nothing to anchor on.
            return null;
        }

        var (objectType, schema, name) = ExtractIdentity(anchor);
        var action = MapAction(diff.UpdateAction);
        var propertyChanges = CollectPropertyChanges(diff);
        var notes = propertyChanges
            .Select(BuildPropertyNote)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToList();

        var risk = _riskClassifier.Classify(action, objectType, propertyChanges);
        var qualifiedName = string.IsNullOrEmpty(schema) ? name : $"[{schema}].[{name}]";
        var changeWarnings = _riskClassifier.Explain(action, objectType, qualifiedName, propertyChanges);
        var sourceSql = SafeGetScript(diff.SourceObject);
        var targetSql = SafeGetScript(diff.TargetObject);

        // Guard: DacFx occasionally reports a Change diff whose property children
        // produce no collectible deltas AND whose script form is byte-identical
        // (model-only metadata that does not surface in the T-SQL we extract).
        // Surfacing such rows leads to an empty diff editor and a misleading
        // "alter" badge, so we suppress them at the engine boundary.
        if (action == ChangeAction.Alter
            && propertyChanges.Count == 0
            && string.Equals(sourceSql, targetSql, StringComparison.Ordinal))
        {
            return null;
        }

        var humanSummary = BuildSummaryLine(action, objectType, schema, name, propertyChanges);
        var id = BuildId(objectType, schema, name);

        return new ChangeItem(
            id,
            objectType,
            schema,
            name,
            action,
            risk,
            humanSummary,
            sourceSql,
            targetSql,
            notes.Count > 0 ? notes : null,
            changeWarnings.Count > 0 ? changeWarnings : null);
    }

    private static ChangeAction MapAction(SchemaUpdateAction dacAction) => dacAction switch
    {
        SchemaUpdateAction.Add => ChangeAction.Drop,
        SchemaUpdateAction.Delete => ChangeAction.Add,
        SchemaUpdateAction.Change => ChangeAction.Alter,
        _ => ChangeAction.NoOp
    };

    private static (ObjectType ObjectType, string Schema, string Name) ExtractIdentity(TSqlObject obj)
    {
        var parts = obj.Name.Parts;
        string schema;
        string name;
        if (parts.Count >= 2)
        {
            schema = parts[^2];
            name = parts[^1];
        }
        else if (parts.Count == 1)
        {
            schema = string.Empty;
            name = parts[0];
        }
        else
        {
            schema = string.Empty;
            name = string.Empty;
        }

        var objectType = MapObjectType(obj.ObjectType?.Name);
        return (objectType, schema, name);
    }

    private static ObjectType MapObjectType(string? typeClassName) => typeClassName switch
    {
        "Table" => ObjectType.Table,
        "View" => ObjectType.View,
        "Procedure" => ObjectType.StoredProcedure,
        "Function" or "ScalarFunction" or "TableValuedFunction" or "InlineTableValuedFunction" => ObjectType.Function,
        "Index" or "PrimaryKeyConstraint" => ObjectType.Index,
        "ForeignKeyConstraint" or "CheckConstraint" or "DefaultConstraint" or "UniqueConstraint" => ObjectType.Constraint,
        "Schema" => ObjectType.Schema,
        "Sequence" => ObjectType.Sequence,
        "User" => ObjectType.User,
        "Role" or "ApplicationRole" or "DatabaseRole" => ObjectType.Role,
        "Permission" => ObjectType.Permission,
        "DmlTrigger" or "DdlTrigger" => ObjectType.Trigger,
        "Synonym" => ObjectType.Synonym,
        _ => ObjectType.Other
    };

    private static List<PropertyChange> CollectPropertyChanges(SchemaDifference root)
    {
        var collected = new List<PropertyChange>();
        Walk(root, root.SourceObject, root.TargetObject, collected);
        return collected;

        static void Walk(SchemaDifference node, TSqlObject? sourceAncestor, TSqlObject? targetAncestor, List<PropertyChange> sink)
        {
            if (node.Children is null)
            {
                return;
            }
            foreach (var child in node.Children)
            {
                var isPropertyDiff = child.SourceObject is null
                    && child.TargetObject is null
                    && !string.IsNullOrEmpty(child.Name);

                if (isPropertyDiff)
                {
                    var sourceValue = GetPropertyValueAsString(sourceAncestor, child.Name);
                    var targetValue = GetPropertyValueAsString(targetAncestor, child.Name);
                    sink.Add(new PropertyChange(child.Name, sourceValue, targetValue));
                    continue;
                }

                if (child.UpdateAction == SchemaUpdateAction.Change)
                {
                    Walk(
                        child,
                        child.SourceObject ?? sourceAncestor,
                        child.TargetObject ?? targetAncestor,
                        sink);
                }
            }
        }
    }

    // Retained for diagnostics; not used by Walk anymore but useful if the
    // explicit-ancestor approach ever needs to be cross-checked.
    private static TSqlObject? FindNearestSourceObject(SchemaDifference node)
    {
        var current = node.Parent;
        while (current is not null)
        {
            if (current.SourceObject is not null)
            {
                return current.SourceObject;
            }
            current = current.Parent;
        }
        return null;
    }

    private static TSqlObject? FindNearestTargetObject(SchemaDifference node)
    {
        var current = node.Parent;
        while (current is not null)
        {
            if (current.TargetObject is not null)
            {
                return current.TargetObject;
            }
            current = current.Parent;
        }
        return null;
    }

    /// <summary>
    /// DacFx <see cref="SchemaDifference"/> child names don't always match the
    /// <see cref="ModelPropertyClass"/> name on the owning <see cref="TSqlObject"/>.
    /// Known divergences are aliased here.
    /// </summary>
    private static readonly Dictionary<string, string> _propertyAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["IsNullable"] = "Nullable"
    };

    private static string? GetPropertyValueAsString(TSqlObject? owner, string propertyName)
    {
        if (owner is null)
        {
            return null;
        }

        try
        {
            var lookupName = _propertyAliases.TryGetValue(propertyName, out var alias)
                ? alias
                : propertyName;

            var propClass = owner.ObjectType?.Properties?
                .FirstOrDefault(p => string.Equals(p.Name, lookupName, StringComparison.OrdinalIgnoreCase));
            if (propClass is null)
            {
                return null;
            }
            var value = owner.GetProperty(propClass);
            return value?.ToString();
        }
        catch
        {
            return null;
        }
    }

    private static string SafeGetScript(TSqlObject? obj)
    {
        if (obj is null)
        {
            return string.Empty;
        }

        try
        {
            if (obj.TryGetScript(out var script))
            {
                return script ?? string.Empty;
            }
        }
        catch
        {
            // Fall through.
        }
        return string.Empty;
    }

    private static string BuildPropertyNote(PropertyChange pc)
    {
        var src = pc.SourceValue ?? "?";
        var tgt = pc.TargetValue ?? "?";
        // We're describing source -> target, so display old (source) -> new (target).
        return $"{pc.Name}: {src} -> {tgt}";
    }

    private static string BuildSummaryLine(ChangeAction action, ObjectType objectType, string schema, string name, IReadOnlyList<PropertyChange> propertyChanges)
    {
        var qualified = string.IsNullOrEmpty(schema) ? $"[{name}]" : $"[{schema}].[{name}]";
        var verb = action switch
        {
            ChangeAction.Add => "Add",
            ChangeAction.Drop => "Drop",
            ChangeAction.Alter => "Alter",
            ChangeAction.Rename => "Rename",
            _ => "No-op"
        };

        if (action == ChangeAction.Alter && propertyChanges.Count > 0)
        {
            var topProps = string.Join(", ", propertyChanges.Take(3).Select(p => p.Name));
            return $"{verb} {objectType} {qualified} ({topProps})";
        }
        return $"{verb} {objectType} {qualified}";
    }

    private static string BuildId(ObjectType objectType, string schema, string name)
    {
        return string.IsNullOrEmpty(schema)
            ? $"{objectType}:{name}"
            : $"{objectType}:{schema}.{name}";
    }

    private static Summary BuildSummary(IReadOnlyList<ChangeItem> changes)
    {
        int add = 0, drop = 0, alter = 0, rename = 0;
        int low = 0, medium = 0, high = 0, critical = 0;

        foreach (var c in changes)
        {
            switch (c.Action)
            {
                case ChangeAction.Add: add++; break;
                case ChangeAction.Drop: drop++; break;
                case ChangeAction.Alter: alter++; break;
                case ChangeAction.Rename: rename++; break;
            }
            switch (c.Risk)
            {
                case RiskLevel.Low: low++; break;
                case RiskLevel.Medium: medium++; break;
                case RiskLevel.High: high++; break;
                case RiskLevel.Critical: critical++; break;
            }
        }

        return new Summary(changes.Count, add, drop, alter, rename, low, medium, high, critical);
    }
}
