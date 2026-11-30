using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Importing;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class SolidWorksAssemblySyncPlannerTests
{
    private const string AssemblyFileName = "bridge.SLDASM";
    private static readonly Matrix4x4D StoredTransform = Matrix4x4D.CreateTranslation(12.5, 34.25, 1.0);

    [Fact]
    public void RepeatImport_PreservesMatchedOccurrences_WithoutDuplicates()
    {
        var entity = Entity("component-1", 0, "R1", "asset-a.SLDPRT");
        var state = State(entity);
        var actual = Snapshot(entity);
        var request = Request("component-1", 0, "R1", "asset-a.SLDPRT", StoredTransform);

        var plan = SolidWorksAssemblySyncPlanner.Build(new[] { request }, state, actual, AssemblyFileName);

        Assert.True(plan.CanApply);
        Assert.Equal(0, plan.Added);
        Assert.Equal(0, plan.Updated);
        Assert.Equal(1, plan.Skipped);
        var decision = Assert.Single(plan.Decisions);
        Assert.Equal(SolidWorksSyncAction.Preserve, decision.Action);
        Assert.Equal(entity.OccurrenceName, decision.OccurrenceName);
    }

    [Fact]
    public void ChangedGeometry_ReplacesReference_AndKeepsBridgeOwnedPlacement()
    {
        var entity = Entity("component-1", 0, "R1", "asset-a.SLDPRT");
        var state = State(entity);
        var actual = Snapshot(entity);
        var request = Request("component-1", 0, "R1", "asset-b.SLDPRT", StoredTransform);

        var plan = SolidWorksAssemblySyncPlanner.Build(new[] { request }, state, actual, AssemblyFileName);

        Assert.True(plan.CanApply);
        Assert.Equal(1, plan.Updated);
        Assert.Equal(0, plan.Added);
        var decision = Assert.Single(plan.Decisions);
        Assert.Equal(SolidWorksSyncAction.ReplaceGeometry, decision.Action);
        Assert.Equal(entity.OccurrenceName, decision.OccurrenceName);
        Assert.Equal("asset-a.SLDPRT", decision.CurrentPartFileName);
        Assert.Equal("asset-b.SLDPRT", decision.RequestedPartFileName);
        Assert.Contains(plan.Diagnostics, item => item.Code == "SW-SYNC-147");
    }

    [Fact]
    public void AddedComponent_IsPlannedFromPackageTransform()
    {
        var request = Request("component-2", 0, "C2", "asset-new.SLDPRT", StoredTransform);
        var plan = SolidWorksAssemblySyncPlanner.Build(
            new[] { request },
            State(),
            Array.Empty<SolidWorksAssemblyComponentSnapshot>(),
            AssemblyFileName);

        Assert.True(plan.CanApply);
        Assert.Equal(1, plan.Added);
        var decision = Assert.Single(plan.Decisions);
        Assert.Equal(SolidWorksSyncAction.Add, decision.Action);
        Assert.Equal(
            SolidWorksAssemblySyncPlanner.BuildOccurrenceName("component-2", 0),
            decision.OccurrenceName);
    }

    [Fact]
    public void RemovedComponent_IsMarkedStale_AndNeverDeleted()
    {
        var entity = Entity("component-1", 0, "R1", "asset-a.SLDPRT");
        var plan = SolidWorksAssemblySyncPlanner.Build(
            Array.Empty<SolidWorksPlacedOccurrence>(),
            State(entity),
            Snapshot(entity),
            AssemblyFileName);

        Assert.True(plan.CanApply);
        Assert.Equal("completed_with_stale", plan.Status);
        Assert.Equal(1, plan.MarkedStale);
        Assert.Equal(0, plan.Added);
        var decision = Assert.Single(plan.Decisions);
        Assert.Equal(SolidWorksSyncAction.MarkStale, decision.Action);
        Assert.Contains(plan.Diagnostics, item =>
            item.Code == "SW-SYNC-010" && item.Severity == SolidWorksDiagnosticSeverity.Warning);
    }

    [Fact]
    public void AmbiguousPackageMatching_FailsClosed()
    {
        var entity = Entity("component-1", 0, "R1", "asset-a.SLDPRT");
        var first = Request("component-1", 0, "R1", "asset-a.SLDPRT", StoredTransform);
        var duplicate = Request("component-1", 0, "R1", "asset-b.SLDPRT", StoredTransform);

        var plan = SolidWorksAssemblySyncPlanner.Build(
            new[] { first, duplicate },
            State(entity),
            Snapshot(entity),
            AssemblyFileName);

        Assert.False(plan.CanApply);
        Assert.Contains(plan.Diagnostics, item =>
            item.Code == "SW-SYNC-003" && item.Severity == SolidWorksDiagnosticSeverity.Error);
        Assert.DoesNotContain(plan.Decisions, item => item.Action == SolidWorksSyncAction.Add);
        Assert.DoesNotContain(plan.Decisions, item => item.Action == SolidWorksSyncAction.ReplaceGeometry);
    }

    [Fact]
    public void UserModifiedPlacement_FailsClosed()
    {
        var entity = Entity("component-1", 0, "R1", "asset-a.SLDPRT");
        var actual = new SolidWorksAssemblyComponentSnapshot(
            entity.OccurrenceName,
            entity.NativePartFileName,
            Matrix4x4D.CreateTranslation(99, 99, 1),
            false);
        var request = Request("component-1", 0, "R1", "asset-a.SLDPRT", StoredTransform);

        var plan = SolidWorksAssemblySyncPlanner.Build(
            new[] { request },
            State(entity),
            new[] { actual },
            AssemblyFileName);

        Assert.False(plan.CanApply);
        Assert.Contains(plan.Diagnostics, item => item.Code == "SW-SYNC-009");
    }

    [Fact]
    public void ChangedPackagePlacement_FailsClosed_InsteadOfBeingIgnored()
    {
        var entity = Entity("component-1", 0, "R1", "asset-a.SLDPRT");
        var request = Request(
            "component-1",
            0,
            "R1",
            "asset-a.SLDPRT",
            Matrix4x4D.CreateTranslation(99, 99, 1));

        var plan = SolidWorksAssemblySyncPlanner.Build(
            new[] { request },
            State(entity),
            Snapshot(entity),
            AssemblyFileName);

        Assert.False(plan.CanApply);
        Assert.Contains(plan.Diagnostics, item => item.Code == "SW-SYNC-143");
        Assert.DoesNotContain(plan.Decisions, item =>
            item.Action is SolidWorksSyncAction.Preserve or SolidWorksSyncAction.ReplaceGeometry);
    }

    [Fact]
    public void StaleBridgeOwnedOccurrence_IsReactivated_WhenTheKeyReturns()
    {
        var stale = Entity(
            "component-1",
            0,
            "R1",
            "asset-a.SLDPRT",
            BridgeAssemblyEntityStatus.Stale);
        var request = Request("component-1", 0, "R1", "asset-a.SLDPRT", StoredTransform);

        var plan = SolidWorksAssemblySyncPlanner.Build(
            new[] { request },
            State(stale),
            Snapshot(stale),
            AssemblyFileName);

        Assert.True(plan.CanApply);
        Assert.Equal(1, plan.Skipped);
        var decision = Assert.Single(plan.Decisions);
        Assert.Equal(SolidWorksSyncAction.Reactivate, decision.Action);
        Assert.Contains(plan.Diagnostics, item => item.Code == "SW-SYNC-146");
    }

    [Fact]
    public void ForgedStateOccurrenceName_FailsClosed()
    {
        var entity = Entity("component-1", 0, "R1", "asset-a.SLDPRT") with
        {
            OccurrenceName = "USER-1",
        };
        var request = Request("component-1", 0, "R1", "asset-b.SLDPRT", StoredTransform);

        var plan = SolidWorksAssemblySyncPlanner.Build(
            new[] { request },
            State(entity),
            Snapshot(entity),
            AssemblyFileName);

        Assert.False(plan.CanApply);
        Assert.Contains(plan.Diagnostics, item => item.Code == "SW-SYNC-017");
        Assert.DoesNotContain(plan.Decisions, item =>
            item.Action is SolidWorksSyncAction.Preserve or SolidWorksSyncAction.ReplaceGeometry);
    }

    [Fact]
    public void MixedNewAndRemovedKeys_FailClosed()
    {
        var removed = Entity("component-1", 0, "R1", "asset-a.SLDPRT");
        var added = Request("component-2", 0, "C2", "asset-b.SLDPRT", StoredTransform);

        var plan = SolidWorksAssemblySyncPlanner.Build(
            new[] { added },
            State(removed),
            Snapshot(removed),
            AssemblyFileName);

        Assert.False(plan.CanApply);
        Assert.Contains(plan.Diagnostics, item => item.Code == "SW-SYNC-013");
        Assert.DoesNotContain(plan.Decisions, item => item.Action == SolidWorksSyncAction.Add);
        Assert.DoesNotContain(plan.Decisions, item => item.Action == SolidWorksSyncAction.MarkStale);
    }

    [Fact]
    public void UnownedOccurrenceMatchingNewBody_FailsClosed()
    {
        var unowned = new SolidWorksAssemblyComponentSnapshot(
            "USER-1",
            "asset-new.SLDPRT",
            StoredTransform,
            false);
        var request = Request("component-2", 0, "C2", "asset-new.SLDPRT", StoredTransform);

        var plan = SolidWorksAssemblySyncPlanner.Build(
            new[] { request },
            State(),
            new[] { unowned },
            AssemblyFileName);

        Assert.False(plan.CanApply);
        Assert.Contains(plan.Diagnostics, item => item.Code == "SW-SYNC-149");
        Assert.DoesNotContain(plan.Decisions, item => item.Action == SolidWorksSyncAction.Add);
    }

    [Fact]
    public void UnrelatedUserOccurrence_FailsClosed()
    {
        var entity = Entity("component-1", 0, "R1", "asset-a.SLDPRT");
        var user = new SolidWorksAssemblyComponentSnapshot(
            "USER-1",
            "unrelated.SLDPRT",
            Matrix4x4D.CreateTranslation(50, 50, 1),
            false);
        var request = Request("component-1", 0, "R1", "asset-a.SLDPRT", StoredTransform);

        var plan = SolidWorksAssemblySyncPlanner.Build(
            new[] { request },
            State(entity),
            new[] { Snapshot(entity)[0], user },
            AssemblyFileName);

        Assert.False(plan.CanApply);
        Assert.Contains(plan.Diagnostics, item => item.Code == "SW-SYNC-149");
        Assert.DoesNotContain(plan.Decisions, item =>
            item.Action is SolidWorksSyncAction.Preserve or SolidWorksSyncAction.ReplaceGeometry);
    }

    [Fact]
    public void StateStore_RoundTripsBridgeOwnership()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var entity = Entity("component-1", 0, "R1", "asset-a.SLDPRT");
        var state = State(entity);
        var path = System.IO.Path.Combine(temp.Path, "bridge.bridge-sync.json");

        BridgeAssemblyStateStore.Write(path, state);
        var loaded = BridgeAssemblyStateStore.TryLoad(path, out var error);

        Assert.NotNull(loaded);
        Assert.Equal(string.Empty, error);
        Assert.Equal(AssemblyFileName, loaded!.AssemblyFileName);
        var loadedEntity = Assert.Single(loaded.Entities);
        Assert.Equal(entity.ComponentId, loadedEntity.ComponentId);
        Assert.Equal(entity.OccurrenceName, loadedEntity.OccurrenceName);
        Assert.Equal(entity.AppliedTransform, loadedEntity.AppliedTransform);
        Assert.Equal(BridgeAssemblyEntityStatus.Active, loadedEntity.Status);
    }

    private static BridgeAssemblyEntity Entity(
        string componentId,
        int ordinal,
        string designator,
        string partFileName,
        BridgeAssemblyEntityStatus status = BridgeAssemblyEntityStatus.Active) =>
        new(
            componentId,
            ordinal,
            designator,
            SolidWorksAssemblySyncPlanner.BuildOccurrenceName(componentId, ordinal),
            partFileName,
            StoredTransform,
            status);

    private static BridgeAssemblyState State(params BridgeAssemblyEntity[] entities) =>
        new(
            BridgeAssemblyState.SchemaName,
            BridgeAssemblyState.SchemaVersionValue,
            AssemblyFileName,
            entities,
            null);

    private static SolidWorksAssemblyComponentSnapshot[] Snapshot(params BridgeAssemblyEntity[] entities) =>
        entities
            .Select(entity => new SolidWorksAssemblyComponentSnapshot(
                entity.OccurrenceName,
                entity.NativePartFileName,
                entity.AppliedTransform,
                false))
            .ToArray();

    private static SolidWorksPlacedOccurrence Request(
        string componentId,
        int ordinal,
        string designator,
        string partFileName,
        Matrix4x4D transform) =>
        new(
            componentId,
            designator,
            ordinal,
            System.IO.Path.Combine("native", partFileName),
            transform);
}
