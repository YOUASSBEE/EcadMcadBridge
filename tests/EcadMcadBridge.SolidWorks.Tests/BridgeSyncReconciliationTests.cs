using System.Text.Json;
using EcadMcadBridge.Core.Model;
using EcadMcadBridge.Core.Packaging;
using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Placement;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class BridgeSyncReconciliationTests
{
    private static readonly Guid PackageId = Guid.Parse("88888888-8888-8888-8888-888888888888");

    [Fact]
    public void FullyAppliedPreview_IsVerifiedApplied()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));

        var reconciliation = Reconcile(
            fixture,
            preview,
            Snapshot(entity, Path.GetFileName(request.NativePartPath)));

        Assert.True(
            reconciliation.Status == BridgeSyncReconciliationStatus.VerifiedApplied,
            reconciliation.Reason + " | " + string.Join("; ", reconciliation.Blockers));
        Assert.Equal(preview.PreviewId, reconciliation.PreviewId);
        Assert.Equal(fixture.Read.Manifest!.PackageId.ToString("D"), reconciliation.PackageId);
    }

    [Fact]
    public void ApplyNotPerformed_IsNotApplied()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));

        var reconciliation = Reconcile(fixture, preview, Snapshot(entity));

        Assert.Equal(BridgeSyncReconciliationStatus.NotApplied, reconciliation.Status);
    }

    [Fact]
    public void PartialExecution_IsPartiallyApplied()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 2);
        var requests = fixture.Placement.Requests.ToArray();
        var entities = requests.Select(request => Entity(request, "old-part.SLDPRT")).ToArray();
        WriteState(fixture.AssemblyPath, entities);
        var preview = Preview(fixture, entities.Select(entity => Snapshot(entity)).SelectMany(item => item).ToArray());

        var actual = new[]
        {
            Snapshot(entities[0], Path.GetFileName(requests[0].NativePartPath))[0],
            Snapshot(entities[1])[0],
        };

        var reconciliation = Reconcile(fixture, preview, actual);

        Assert.Equal(BridgeSyncReconciliationStatus.PartiallyApplied, reconciliation.Status);
    }

    [Fact]
    public void UnexpectedOccurrence_IsConflict()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var actual = Snapshot(entity)
            .Append(new SolidWorksAssemblyComponentSnapshot(
                SolidWorksAssemblySyncPlanner.BuildOccurrenceName("component-extra", 0),
                "extra.SLDPRT",
                Matrix4x4D.Identity,
                false))
            .ToArray();

        var reconciliation = Reconcile(fixture, preview, actual);

        Assert.Equal(BridgeSyncReconciliationStatus.Conflict, reconciliation.Status);
    }

    [Fact]
    public void UnavailableLiveInventory_IsUnverifiable()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));

        var reconciliation = new BridgeSyncReconciliationService().Reconcile(
            LoadState(fixture.AssemblyPath),
            preview,
            actualComponents: null,
            baselineError: "SOLIDWORKS is unavailable.",
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            board: null,
            Array.Empty<string>());

        Assert.Equal(BridgeSyncReconciliationStatus.Unverifiable, reconciliation.Status);
        Assert.Null(reconciliation.ActualInventory);
    }

    [Fact]
    public void UnprovenIdentity_IsConflict()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var actual = Snapshot(entity)
            .Append(new SolidWorksAssemblyComponentSnapshot(
                "USER-PART-1",
                "user.SLDPRT",
                Matrix4x4D.Identity,
                false))
            .ToArray();

        var reconciliation = Reconcile(fixture, preview, actual);

        Assert.Equal(BridgeSyncReconciliationStatus.Conflict, reconciliation.Status);
    }

    [Fact]
    public void ChangedPackage_IsConflict()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var changedPreview = preview with { PackageFingerprint = new string('a', 64) };

        var reconciliation = new BridgeSyncReconciliationService().Reconcile(
            LoadState(fixture.AssemblyPath),
            changedPreview,
            Snapshot(entity),
            baselineError: null,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            board: null,
            Array.Empty<string>());

        Assert.Equal(BridgeSyncReconciliationStatus.Conflict, reconciliation.Status);
    }

    [Fact]
    public void UnknownSidecarSchema_IsRefused()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var assembly = Path.Combine(temp.Path, "bridge.SLDASM");
        File.WriteAllText(assembly, "SLDASM");
        var statePath = BridgeAssemblyState.SidePathFor(assembly);
        File.WriteAllText(
            statePath,
            "{\"schema\":\"unknown/schema\",\"schemaVersion\":\"9.9.9\",\"assemblyFileName\":\"bridge.SLDASM\",\"entities\":[]}");

        var state = BridgeAssemblyStateStore.TryLoad(statePath, out var error);

        Assert.Null(state);
        Assert.Contains("unsupported", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ConfirmApplied_RequiresVerifiedApplied()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var reconciliation = Reconcile(fixture, preview, Snapshot(entity));

        var result = new BridgeSyncReconciliationService().ConfirmApplied(
            LoadState(fixture.AssemblyPath),
            BridgeAssemblyState.SidePathFor(fixture.AssemblyPath),
            preview,
            reconciliation,
            fixture.Read,
            DateTimeOffset.UtcNow);

        Assert.False(result.Success);
        Assert.Equal("NotVerifiedApplied", result.RejectionCode);
    }

    [Fact]
    public void ConfirmNotApplied_RequiresNotApplied()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var reconciliation = Reconcile(
            fixture,
            preview,
            Snapshot(entity, Path.GetFileName(request.NativePartPath)));

        var result = new BridgeSyncReconciliationService().ConfirmNotApplied(
            LoadState(fixture.AssemblyPath),
            BridgeAssemblyState.SidePathFor(fixture.AssemblyPath),
            preview,
            reconciliation,
            fixture.Read,
            DateTimeOffset.UtcNow);

        Assert.False(result.Success);
        Assert.Equal("NotNotApplied", result.RejectionCode);
    }

    [Fact]
    public void RepeatConfirmation_IsAlreadyResolved()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var reconciliation = Reconcile(
            fixture,
            preview,
            Snapshot(entity, Path.GetFileName(request.NativePartPath)));
        var statePath = BridgeAssemblyState.SidePathFor(fixture.AssemblyPath);
        var service = new BridgeSyncReconciliationService();

        var first = service.ConfirmApplied(
            LoadState(fixture.AssemblyPath), statePath, preview, reconciliation, fixture.Read, DateTimeOffset.UtcNow);
        var second = service.ConfirmApplied(
            LoadState(fixture.AssemblyPath), statePath, preview, reconciliation, fixture.Read, DateTimeOffset.UtcNow);

        Assert.True(first.Success);
        Assert.False(second.Success);
        Assert.Equal("AlreadyResolved", second.RejectionCode);
        Assert.Equal(
            preview.PreviewId,
            LoadState(fixture.AssemblyPath).ResolvedPreviewId);
    }

    [Fact]
    public void AtomicWriteFailure_IsNotReportedAsSuccess()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var reconciliation = Reconcile(
            fixture,
            preview,
            Snapshot(entity, Path.GetFileName(request.NativePartPath)));
        var statePath = BridgeAssemblyState.SidePathFor(fixture.AssemblyPath);
        var stateBytes = File.ReadAllBytes(statePath);

        var result = new BridgeSyncReconciliationService().ConfirmApplied(
            LoadState(fixture.AssemblyPath),
            statePath,
            preview,
            reconciliation,
            fixture.Read,
            DateTimeOffset.UtcNow,
            (_, _) => throw new IOException("injected write failure"));

        Assert.False(result.Success);
        Assert.Equal("StateWriteFailed", result.RejectionCode);
        Assert.Equal(stateBytes, File.ReadAllBytes(statePath));
    }

    [Fact]
    public void ReadOnlyReconcile_DoesNotMutateState()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var statePath = BridgeAssemblyState.SidePathFor(fixture.AssemblyPath);
        var stateBytes = File.ReadAllBytes(statePath);
        var assemblyBytes = File.ReadAllBytes(fixture.AssemblyPath);

        _ = Reconcile(fixture, preview, Snapshot(entity, Path.GetFileName(request.NativePartPath)));

        Assert.Equal(stateBytes, File.ReadAllBytes(statePath));
        Assert.Equal(assemblyBytes, File.ReadAllBytes(fixture.AssemblyPath));
    }

    private static BridgeSyncReconciliationResult Reconcile(
        Fixture fixture,
        BridgeSyncPreviewReport preview,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot>? actual) =>
        new BridgeSyncReconciliationService().Reconcile(
            LoadState(fixture.AssemblyPath),
            preview,
            actual,
            baselineError: null,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            board: null,
            Array.Empty<string>());

    private static BridgeAssemblyState LoadState(string assemblyPath) =>
        BridgeAssemblyStateStore.TryLoad(BridgeAssemblyState.SidePathFor(assemblyPath), out var error)
        ?? throw new InvalidOperationException(error);

    private static BridgeSyncPreviewReport Preview(
        Fixture fixture,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot> actual) =>
        new BridgeSyncPreviewService().Preview(
            fixture.AssemblyPath,
            fixture.PackageDirectory,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            actual);

    private static Fixture Setup(string directory, int componentCount)
    {
        var package = SolidWorksAssemblySyncServiceTests.WritePackage(directory, componentCount);
        var importPlan = SolidWorksImportPlanBuilder.Build(
            package.Read,
            package.Directory,
            Path.Combine(directory, "native"));
        var placement = SolidWorksPlacementRequestBuilder.Build(
            package.Read,
            importPlan,
            designators: null,
            maxComponents: int.MaxValue);
        Assert.True(importPlan.IsValid);
        Assert.True(placement.IsValid);
        Assert.True(SolidWorksAssemblySyncService.IsFullInventory(placement));
        var assemblyPath = Path.Combine(directory, "bridge.SLDASM");
        File.WriteAllText(assemblyPath, "SLDASM");
        return new Fixture(assemblyPath, package.Directory, package.Read, importPlan, placement);
    }

    private static BridgeAssemblyEntity Entity(
        SolidWorksPlacementRequest request,
        string? partFileName = null) =>
        new(
            request.ComponentId,
            request.BodyOrdinal,
            request.Designator,
            SolidWorksAssemblySyncPlanner.BuildOccurrenceName(request.ComponentId, request.BodyOrdinal),
            partFileName ?? Path.GetFileName(request.NativePartPath),
            request.Transform,
            BridgeAssemblyEntityStatus.Active);

    private static SolidWorksAssemblyComponentSnapshot[] Snapshot(
        BridgeAssemblyEntity entity,
        string? partFileName = null) =>
        new[]
        {
            new SolidWorksAssemblyComponentSnapshot(
                entity.OccurrenceName,
                partFileName ?? entity.NativePartFileName,
                entity.AppliedTransform,
                false),
        };

    private static void WriteState(string assemblyPath, IReadOnlyList<BridgeAssemblyEntity> entities)
    {
        var inventory = new BridgeSyncInventory(entities, null);
        var entry = BridgeSyncHistory.Create(
            PackageId,
            null,
            new BridgeSyncInventory(Array.Empty<BridgeAssemblyEntity>(), null),
            Array.Empty<BridgeSyncChange>(),
            DateTimeOffset.UtcNow) with
        {
            SyncId = "sync-1",
            Status = BridgeSyncStatus.Verified,
            ResultStatus = "ok",
            Verified = true,
            After = inventory,
        };
        BridgeAssemblyStateStore.Write(
            BridgeAssemblyState.SidePathFor(assemblyPath),
            new BridgeAssemblyState(
                BridgeAssemblyState.SchemaName,
                BridgeAssemblyState.SchemaVersionValue,
                Path.GetFileName(assemblyPath),
                entities,
                null)
            {
                History = new[] { entry },
                ConfirmedSyncId = "sync-1",
                ConfirmedPackageId = PackageId,
            });
    }

    private sealed record Fixture(
        string AssemblyPath,
        string PackageDirectory,
        PackageReadResult Read,
        SolidWorksImportPlan ImportPlan,
        SolidWorksPlacementPlan Placement);
}
