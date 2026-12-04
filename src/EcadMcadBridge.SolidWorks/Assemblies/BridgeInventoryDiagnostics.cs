namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>
/// Counts captured while the live SOLIDWORKS assembly inventory is reduced to its top-level
/// occurrences. Nested occurrences are SOLIDWORKS subassembly structure, not additional Altium
/// logical occurrences; they are counted only to make the preview inventory boundary diagnosable.
/// </summary>
public sealed record BridgeInventoryDiagnostics(
    int TopLevelOccurrences,
    int NestedOccurrences,
    int CheckedComponentIds,
    IReadOnlyList<int> DuplicateComponentIds)
{
    public static BridgeInventoryDiagnostics None { get; } =
        new(0, 0, 0, Array.Empty<int>());

    public int DuplicateComponentCount => DuplicateComponentIds.Count;
}
