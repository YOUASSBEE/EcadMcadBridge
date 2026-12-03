namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>
/// Durable identity record for one Bridge-owned SOLIDWORKS occurrence. The SOLIDWORKS component
/// ID is the durable key; Bridge identity remains in the side-car mapping, not in the name.
/// </summary>
public sealed record BridgeOccurrenceIdentity(
    int SolidWorksComponentId,
    string BridgeOccurrenceId,
    string BridgeComponentId,
    int BodyOrdinal,
    string BridgeSyncId,
    string PartFileName);

/// <summary>Read-only result of comparing the side-car identity map with the live assembly IDs.</summary>
public sealed record BridgeOccurrenceIdentityReconciliation(
    IReadOnlyList<int> MissingComponentIds,
    IReadOnlyList<int> UnknownComponentIds,
    IReadOnlyList<int> DuplicateComponentIds);

/// <summary>
/// Resolves a live occurrence through the durable GetID identity map. Occurrence names are used
/// only as a legacy fallback when the side-car has no identity map.
/// </summary>
public static class BridgeOccurrenceIdentityResolver
{
    public static BridgeOccurrenceIdentity? Board(BridgeAssemblyState state) =>
        state.Identities.FirstOrDefault(item =>
            string.Equals(item.BridgeComponentId, "board", StringComparison.Ordinal));

    public static BridgeOccurrenceIdentity? ForEntity(
        BridgeAssemblyState state,
        BridgeAssemblyEntity entity) =>
        state.Identities.FirstOrDefault(item =>
            string.Equals(item.BridgeComponentId, entity.ComponentId, StringComparison.Ordinal)
            && item.BodyOrdinal == entity.BodyOrdinal);

    public static SolidWorksAssemblyComponentSnapshot? FindActual(
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot> actual,
        BridgeOccurrenceIdentity? identity,
        string? fallbackOccurrenceName)
    {
        if (identity is not null && identity.SolidWorksComponentId > 0)
        {
            return actual.FirstOrDefault(item =>
                item.SolidWorksComponentId == identity.SolidWorksComponentId);
        }

        if (string.IsNullOrEmpty(fallbackOccurrenceName))
            return null;
        return actual.FirstOrDefault(item =>
            string.Equals(item.OccurrenceName, fallbackOccurrenceName, StringComparison.Ordinal));
    }
}

/// <summary>
/// Identity catalog persisted in the assembly side-car (schema 1.0.0). It validates and reconciles
/// the durable GetID mapping that replaced occurrence names as the ownership key.
/// </summary>
public sealed record BridgeOccurrenceIdentityCatalog(
    string Schema,
    string SchemaVersion,
    IReadOnlyList<BridgeOccurrenceIdentity> Occurrences)
{
    public const string SchemaName = "ecad-mcad-bridge/solidworks-occurrence-identity";

    public const string CurrentSchemaVersion = "1.0.0";

    public static BridgeOccurrenceIdentityCatalog Empty { get; } = new(
        SchemaName,
        CurrentSchemaVersion,
        Array.Empty<BridgeOccurrenceIdentity>());

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!string.Equals(Schema, SchemaName, StringComparison.Ordinal))
            errors.Add("The identity schema name is unsupported.");
        if (!string.Equals(SchemaVersion, CurrentSchemaVersion, StringComparison.Ordinal))
            errors.Add("The identity schema version is unsupported.");

        var componentIds = new HashSet<int>();
        var occurrenceIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var occurrence in Occurrences)
        {
            if (occurrence.SolidWorksComponentId <= 0)
                errors.Add("A SOLIDWORKS component ID is missing or invalid.");
            else if (!componentIds.Add(occurrence.SolidWorksComponentId))
                errors.Add("A SOLIDWORKS component ID is duplicated.");
            if (string.IsNullOrWhiteSpace(occurrence.BridgeOccurrenceId))
                errors.Add("A Bridge occurrence ID is missing.");
            else if (!occurrenceIds.Add(occurrence.BridgeOccurrenceId))
                errors.Add("A Bridge occurrence ID is duplicated.");
            if (string.IsNullOrWhiteSpace(occurrence.BridgeComponentId))
                errors.Add("A Bridge component ID is missing.");
            if (occurrence.BodyOrdinal < 0)
                errors.Add("A body ordinal is invalid.");
            if (string.IsNullOrWhiteSpace(occurrence.BridgeSyncId))
                errors.Add("A Bridge sync ID is missing.");
            if (string.IsNullOrWhiteSpace(occurrence.PartFileName))
                errors.Add("A native part file name is missing.");
        }

        return errors;
    }

    /// <summary>
    /// Replace keeps the SOLIDWORKS component ID and Bridge occurrence identity; only the native
    /// part reference changes.
    /// </summary>
    public BridgeOccurrenceIdentityCatalog ReplacePart(int componentId, string partFileName)
    {
        var updated = Occurrences
            .Select(item => item.SolidWorksComponentId == componentId
                ? item with { PartFileName = partFileName }
                : item)
            .ToArray();
        return this with { Occurrences = updated };
    }

    public BridgeOccurrenceIdentityReconciliation Reconcile(IEnumerable<int> actualComponentIds)
    {
        var actual = actualComponentIds.ToArray();
        var expected = Occurrences
            .Select(item => item.SolidWorksComponentId)
            .ToHashSet();
        var duplicates = actual
            .GroupBy(item => item)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .OrderBy(item => item)
            .ToArray();
        return new BridgeOccurrenceIdentityReconciliation(
            expected.Except(actual).OrderBy(item => item).ToArray(),
            actual.Where(item => !expected.Contains(item)).Distinct().OrderBy(item => item).ToArray(),
            duplicates);
    }
}
