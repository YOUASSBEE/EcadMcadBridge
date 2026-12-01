using EcadMcadBridge.SolidWorks.Assemblies;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class BridgeOccurrenceIdentityTests
{
    [Fact]
    public void Catalog_DistinguishesTwoOccurrencesOfSamePart()
    {
        var catalog = Catalog(
            Entry(27, "BRIDGE-a", "component-a", 0, "part-a.SLDPRT"),
            Entry(28, "BRIDGE-b", "component-a", 1, "part-a.SLDPRT"),
            Entry(29, "BRIDGE-c", "component-b", 0, "part-b.SLDPRT"));

        Assert.Empty(catalog.Validate());
        Assert.Equal(3, catalog.Occurrences.Select(item => item.SolidWorksComponentId).Distinct().Count());
        Assert.Equal(2, catalog.Occurrences.Count(item => item.PartFileName == "part-a.SLDPRT"));
    }

    [Fact]
    public void Catalog_RejectsDuplicateComponentAndOccurrenceIds()
    {
        var duplicateComponent = Catalog(
            Entry(27, "BRIDGE-a", "component-a", 0, "part-a.SLDPRT"),
            Entry(27, "BRIDGE-b", "component-b", 0, "part-b.SLDPRT"));
        Assert.Contains(duplicateComponent.Validate(), item => item.Contains("component ID", StringComparison.Ordinal));

        var duplicateOccurrence = Catalog(
            Entry(27, "BRIDGE-a", "component-a", 0, "part-a.SLDPRT"),
            Entry(28, "BRIDGE-a", "component-b", 0, "part-b.SLDPRT"));
        Assert.Contains(duplicateOccurrence.Validate(), item => item.Contains("occurrence ID", StringComparison.Ordinal));
    }

    [Fact]
    public void Catalog_RejectsUnknownSchemaAndMissingIdentity()
    {
        var unknown = Catalog(Entry(27, "BRIDGE-a", "component-a", 0, "part-a.SLDPRT")) with
        {
            SchemaVersion = "9.9.9",
        };
        Assert.Contains(unknown.Validate(), item => item.Contains("version", StringComparison.OrdinalIgnoreCase));

        var missing = Catalog(new BridgeOccurrenceIdentity(27, "", "", 0, "", "part-a.SLDPRT"));
        var errors = missing.Validate();
        Assert.Contains(errors, item => item.Contains("occurrence ID", StringComparison.Ordinal));
        Assert.Contains(errors, item => item.Contains("component ID is missing", StringComparison.Ordinal));
        Assert.Contains(errors, item => item.Contains("sync ID", StringComparison.Ordinal));
    }

    [Fact]
    public void ReplacePart_PreservesOccurrenceIdentityAndChangesOnlyPart()
    {
        var original = Entry(27, "BRIDGE-a", "component-a", 0, "part-a.SLDPRT");
        var catalog = Catalog(original);

        var updated = catalog.ReplacePart(27, "part-b.SLDPRT");

        var entry = Assert.Single(updated.Occurrences);
        Assert.Empty(updated.Validate());
        Assert.Equal(original.SolidWorksComponentId, entry.SolidWorksComponentId);
        Assert.Equal(original.BridgeOccurrenceId, entry.BridgeOccurrenceId);
        Assert.Equal(original.BridgeComponentId, entry.BridgeComponentId);
        Assert.Equal(original.BodyOrdinal, entry.BodyOrdinal);
        Assert.Equal(original.BridgeSyncId, entry.BridgeSyncId);
        Assert.Equal("part-b.SLDPRT", entry.PartFileName);
    }

    [Fact]
    public void Reconcile_DetectsMissingUnknownAndDuplicateComponentIds()
    {
        var catalog = Catalog(
            Entry(27, "BRIDGE-a", "component-a", 0, "part-a.SLDPRT"),
            Entry(28, "BRIDGE-b", "component-a", 1, "part-a.SLDPRT"));

        var result = catalog.Reconcile(new[] { 27, 27, 30 });

        Assert.Equal(new[] { 28 }, result.MissingComponentIds);
        Assert.Equal(new[] { 30 }, result.UnknownComponentIds);
        Assert.Equal(new[] { 27 }, result.DuplicateComponentIds);
    }

    [Fact]
    public void StateStore_RoundTripsIdentityMapAndRejectsUnknownVersion()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var assemblyPath = Path.Combine(temp.Path, "identity.SLDASM");
        File.WriteAllText(assemblyPath, "SLDASM");
        var statePath = BridgeAssemblyState.SidePathFor(assemblyPath);
        var state = new BridgeAssemblyState(
            BridgeAssemblyState.SchemaName,
            BridgeAssemblyState.SchemaVersionValue,
            Path.GetFileName(assemblyPath),
            Array.Empty<BridgeAssemblyEntity>(),
            null)
        {
            Identities = new[] { Entry(27, "BRIDGE-a", "component-a", 0, "part-a.SLDPRT") },
        };

        BridgeAssemblyStateStore.Write(statePath, state);
        var loaded = BridgeAssemblyStateStore.TryLoad(statePath, out var error);

        Assert.NotNull(loaded);
        Assert.Equal(string.Empty, error);
        Assert.Equal(BridgeOccurrenceIdentityCatalog.CurrentSchemaVersion, loaded!.IdentitySchemaVersion);
        var identity = Assert.Single(loaded.Identities);
        Assert.Equal(27, identity.SolidWorksComponentId);
        Assert.Equal("BRIDGE-a", identity.BridgeOccurrenceId);

        var json = File.ReadAllText(statePath);
        File.WriteAllText(statePath, json.Replace(
            "\"identitySchemaVersion\": \"" + BridgeOccurrenceIdentityCatalog.CurrentSchemaVersion + "\"",
            "\"identitySchemaVersion\": \"9.9.9\"",
            StringComparison.Ordinal));
        Assert.Null(BridgeAssemblyStateStore.TryLoad(statePath, out error));
        Assert.Contains("identity", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DeleteAndReinsert_DoesNotReuseOldIdentity()
    {
        var catalog = Catalog(
            Entry(27, "BRIDGE-a", "component-a", 0, "part-a.SLDPRT"),
            Entry(28, "BRIDGE-b", "component-a", 1, "part-a.SLDPRT"));

        var afterDelete = catalog.Reconcile(new[] { 27 });
        Assert.Equal(new[] { 28 }, afterDelete.MissingComponentIds);

        var afterReinsert = catalog.Reconcile(new[] { 27, 30 });
        Assert.Equal(new[] { 30 }, afterReinsert.UnknownComponentIds);
        Assert.Contains(28, afterReinsert.MissingComponentIds);
    }

    private static BridgeOccurrenceIdentityCatalog Catalog(params BridgeOccurrenceIdentity[] entries) =>
        new(
            BridgeOccurrenceIdentityCatalog.SchemaName,
            BridgeOccurrenceIdentityCatalog.CurrentSchemaVersion,
            entries);

    private static BridgeOccurrenceIdentity Entry(
        int componentId,
        string occurrenceId,
        string bridgeComponentId,
        int bodyOrdinal,
        string partFileName) =>
        new(componentId, occurrenceId, bridgeComponentId, bodyOrdinal, "sync-1", partFileName);
}
