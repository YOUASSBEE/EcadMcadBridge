using EcadMcadBridge.Core.Packaging;
using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Placement;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class BridgeSyncPreviewTests
{
    private static readonly Guid PackageId = Guid.Parse("66666666-6666-6666-6666-666666666666");

    [Fact]
    public void UnchangedAssembly_IsPreservedAndApplicable()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var actual = Snapshot(entity);

        var report = RunPreview(fixture, actual);

        Assert.True(report.CanApply);
        Assert.True(report.InventoryVerified);
        Assert.Equal("verified", report.InventoryStatus);
        Assert.Equal(PackageId.ToString("D"), report.PackageId);
        Assert.Equal("sync-1", report.ConfirmedSyncId);
        Assert.Equal(PackageId.ToString("D"), report.ConfirmedPackageId);
        Assert.Empty(report.BlockingReasons);
        Assert.Equal(1, report.Summary.Preserve);
        var component = Assert.Single(report.Components);
        Assert.Equal(request.ComponentId, component.ComponentId);
        Assert.Equal(request.BodyOrdinal, component.BodyOrdinal);
        Assert.Equal("active", component.CurrentState);
        Assert.Equal("present", component.PackageState);
        Assert.Equal("bridge-owned", component.Ownership);
        Assert.Equal(nameof(SolidWorksSyncAction.Preserve), component.Action);
        Assert.Equal("preserved", component.Placement);
        Assert.Equal("unchanged", component.Geometry);
        Assert.False(component.WillChangeAssembly);
    }

    [Fact]
    public void NestedSubassemblyIds_DoNotBlockTopLevelPreview()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 2);
        var entities = fixture.Placement.Requests.Select(request => Entity(request)).ToArray();
        WriteState(fixture.AssemblyPath, entities);

        var assembly = new FakeAssemblyDocument(
            fixture.AssemblyPath,
            entities.Select((entity, index) => new FakeComponent(
                entity.OccurrenceName,
                Path.Combine(temp.Path, entity.NativePartFileName),
                entity.AppliedTransform,
                componentId: 40 + index)).ToArray());
        foreach (var entity in entities)
        {
            assembly.NestedComponents.Add(new FakeComponent(
                "sub-" + entity.OccurrenceName,
                Path.Combine(temp.Path, entity.NativePartFileName),
                entity.AppliedTransform,
                componentId: 40));
        }

        var readDiagnostics = new List<SolidWorksDiagnostic>();
        BridgeInventoryDiagnostics? inventory = null;
        var actual = SolidWorksAssemblySyncService.ReadComponents(
            assembly.Proxy,
            readDiagnostics,
            reportInventory: value => inventory = value);

        Assert.NotNull(actual);
        Assert.Empty(readDiagnostics);
        Assert.NotNull(inventory);
        Assert.Equal(2, inventory!.TopLevelOccurrences);
        Assert.Equal(2, inventory.NestedOccurrences);
        Assert.Empty(inventory.DuplicateComponentIds);

        var report = new BridgeSyncPreviewService().Preview(
            fixture.AssemblyPath,
            fixture.PackageDirectory,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            actual,
            baselineError: null,
            inventoryDiagnostics: inventory);

        Assert.DoesNotContain(report.BlockingReasons, item => item.Code == "EMB-PREVIEW-006");
        Assert.True(report.CanApply);
        Assert.Equal(2, report.InventoryDiagnostics!.TopLevelOccurrences);
        Assert.Equal(2, report.InventoryDiagnostics.NestedOccurrences);
        Assert.Equal(2, report.Components.Count(item => item.Ownership == "bridge-owned"));
    }

    [Fact]
    public void DuplicateTopLevelIds_BlockPreviewWithInventoryDiagnostics()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var entity = Entity(Assert.Single(fixture.Placement.Requests));
        WriteState(fixture.AssemblyPath, new[] { entity });

        var assembly = new FakeAssemblyDocument(
            fixture.AssemblyPath,
            new[]
            {
                new FakeComponent(
                    "first",
                    Path.Combine(temp.Path, entity.NativePartFileName),
                    entity.AppliedTransform,
                    componentId: 40),
                new FakeComponent(
                    "second",
                    Path.Combine(temp.Path, entity.NativePartFileName),
                    entity.AppliedTransform,
                    componentId: 40),
            });

        var readDiagnostics = new List<SolidWorksDiagnostic>();
        BridgeInventoryDiagnostics? inventory = null;
        var actual = SolidWorksAssemblySyncService.ReadComponents(
            assembly.Proxy,
            readDiagnostics,
            reportInventory: value => inventory = value);
        var baselineError = Assert.Single(
            readDiagnostics,
            item => item.Severity == SolidWorksDiagnosticSeverity.Error).Message;

        Assert.Null(actual);
        Assert.NotNull(inventory);
        Assert.Equal(2, inventory!.TopLevelOccurrences);
        Assert.Equal(new[] { 40 }, inventory.DuplicateComponentIds);

        var report = new BridgeSyncPreviewService().Preview(
            fixture.AssemblyPath,
            fixture.PackageDirectory,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            actualComponents: null,
            baselineError: baselineError,
            inventoryDiagnostics: inventory);

        Assert.Contains(report.BlockingReasons, item => item.Code == "EMB-PREVIEW-006");
        Assert.Equal(new[] { 40 }, report.InventoryDiagnostics!.DuplicateComponentIds);
    }

    [Fact]
    public void GeometryChange_PlansReplacementAndKeepsPlacement()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, partFileName: "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });
        var actual = Snapshot(entity);

        var report = RunPreview(fixture, actual);

        Assert.True(report.CanApply);
        Assert.Equal(1, report.Summary.ReplaceGeometry);
        var component = Assert.Single(report.Components);
        Assert.Equal(nameof(SolidWorksSyncAction.ReplaceGeometry), component.Action);
        Assert.Equal("preserved", component.Placement);
        Assert.Equal("changed", component.Geometry);
        Assert.True(component.WillChangeAssembly);
        Assert.Contains(report.Warnings, item =>
            item.Message.Contains("per-package ComponentId continuity", StringComparison.Ordinal));
    }

    [Fact]
    public void PlacementChange_IsAnExplicitConflict()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var stored = Matrix4x4D.CreateTranslation(
            request.Transform[0, 3] + 25,
            request.Transform[1, 3],
            request.Transform[2, 3]);
        var entity = Entity(request, transform: stored);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var actual = Snapshot(entity);

        var report = RunPreview(fixture, actual);

        Assert.False(report.CanApply);
        Assert.Equal(1, report.Summary.Conflict);
        Assert.Contains(report.BlockingReasons, item =>
            item.Message.Contains("package placement differs", StringComparison.OrdinalIgnoreCase));
        var component = Assert.Single(report.Components);
        Assert.Equal(nameof(SolidWorksSyncAction.Conflict), component.Action);
        Assert.Equal("changed", component.Placement);
        Assert.Equal("unchanged", component.Geometry);
        Assert.False(component.WillChangeAssembly);
        Assert.NotEmpty(component.Reasons);
    }

    [Fact]
    public void AddedComponent_IsPlannedWithoutTouchingTheAssembly()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        WriteState(fixture.AssemblyPath, Array.Empty<BridgeAssemblyEntity>());

        var report = RunPreview(fixture, Array.Empty<SolidWorksAssemblyComponentSnapshot>());

        Assert.True(report.CanApply);
        Assert.Equal(1, report.Summary.Add);
        var component = Assert.Single(report.Components);
        Assert.Equal("absent", component.CurrentState);
        Assert.Equal("present", component.PackageState);
        Assert.Equal("none", component.Ownership);
        Assert.Equal(nameof(SolidWorksSyncAction.Add), component.Action);
        Assert.Equal("added", component.Placement);
        Assert.Equal("added", component.Geometry);
        Assert.True(component.WillChangeAssembly);
    }

    [Fact]
    public void RemovedComponent_IsMarkedStaleAndRetained()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var retained = Entity(request);
        var removed = new BridgeAssemblyEntity(
            "component-removed",
            0,
            "R99",
            SolidWorksAssemblySyncPlanner.BuildOccurrenceName("component-removed", 0),
            "removed.SLDPRT",
            Matrix4x4D.CreateTranslation(50, 50, 1),
            BridgeAssemblyEntityStatus.Active);
        WriteState(fixture.AssemblyPath, new[] { retained, removed });
        var actual = new[] { Snapshot(retained)[0], Snapshot(removed)[0] };

        var report = RunPreview(fixture, actual);

        Assert.True(report.CanApply);
        Assert.Equal(1, report.Summary.Preserve);
        Assert.Equal(1, report.Summary.MarkStale);
        var stale = Assert.Single(report.Components, item => item.ComponentId == "component-removed");
        Assert.Equal("active", stale.CurrentState);
        Assert.Equal("absent", stale.PackageState);
        Assert.Equal("bridge-owned", stale.Ownership);
        Assert.Equal(nameof(SolidWorksSyncAction.MarkStale), stale.Action);
        Assert.Equal("retained", stale.Placement);
        Assert.Equal("retained", stale.Geometry);
        Assert.False(stale.WillChangeAssembly);
    }

    [Fact]
    public void IdentityConflict_BlocksWithExplicitReason()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var first = Entity(request);
        var duplicate = Entity(request, partFileName: "duplicate.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { first, duplicate });

        var report = RunPreview(fixture, Snapshot(first));

        Assert.False(report.CanApply);
        Assert.True(report.Summary.UnresolvedIdentity >= 1);
        Assert.Contains(report.BlockingReasons, item =>
            item.Message.Contains("Duplicate component/body ordinal", StringComparison.OrdinalIgnoreCase));
        Assert.All(report.Components, item =>
        {
            Assert.Equal(nameof(SolidWorksSyncAction.Conflict), item.Action);
            Assert.NotEmpty(item.Reasons);
        });
    }

    [Fact]
    public void IncompleteInventory_BlocksWithoutPlanning()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 2);
        var truncated = SolidWorksPlacementRequestBuilder.Build(
            fixture.Read,
            fixture.ImportPlan,
            designators: null,
            maxComponents: 1);
        Assert.True(truncated.IsValid);
        Assert.False(SolidWorksAssemblySyncService.IsFullInventory(truncated));
        WriteState(fixture.AssemblyPath, Array.Empty<BridgeAssemblyEntity>());

        var report = new BridgeSyncPreviewService().Preview(
            fixture.AssemblyPath,
            fixture.PackageDirectory,
            fixture.Read,
            fixture.ImportPlan,
            truncated,
            Array.Empty<SolidWorksAssemblyComponentSnapshot>());

        Assert.False(report.CanApply);
        Assert.True(report.InventoryVerified);
        Assert.Contains(report.BlockingReasons, item => item.Code == "EMB-PREVIEW-005");
        Assert.Equal(0, report.Summary.Add);
    }

    [Fact]
    public void MissingBaseline_IsNotApplicable()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        WriteState(fixture.AssemblyPath, new[] { Entity(request) });

        var report = new BridgeSyncPreviewService().Preview(
            fixture.AssemblyPath,
            fixture.PackageDirectory,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            actualComponents: null,
            baselineError: "The open-document baseline is Unavailable.");

        Assert.False(report.CanApply);
        Assert.False(report.InventoryVerified);
        Assert.Equal("unavailable", report.InventoryStatus);
        Assert.Contains(report.BlockingReasons, item =>
            item.Code == "EMB-PREVIEW-006"
            && item.Message.Contains("baseline is Unavailable", StringComparison.Ordinal));
        var component = Assert.Single(report.Components);
        Assert.Equal("unverified", component.CurrentState);
        Assert.Equal(nameof(SolidWorksSyncAction.Conflict), component.Action);
        Assert.NotEmpty(component.Reasons);
    }

    [Fact]
    public void MissingConfirmedBaseline_IsNotApplicable()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        BridgeAssemblyStateStore.Write(
            BridgeAssemblyState.SidePathFor(fixture.AssemblyPath),
            new BridgeAssemblyState(
                BridgeAssemblyState.SchemaName,
                BridgeAssemblyState.SchemaVersionValue,
                Path.GetFileName(fixture.AssemblyPath),
                new[] { entity },
                null));

        var report = RunPreview(fixture, Snapshot(entity));

        Assert.False(report.CanApply);
        Assert.Null(report.ConfirmedSyncId);
        Assert.Contains(report.BlockingReasons, item =>
            item.Message.Contains("No confirmed synchronization", StringComparison.Ordinal));
    }

    [Fact]
    public void SameInputs_ProduceEquivalentPlanAndNoMutation()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 2);
        var entities = fixture.Placement.Requests.Select(request => Entity(request)).ToArray();
        WriteState(fixture.AssemblyPath, entities);
        var actual = entities.SelectMany(Snapshot).ToArray();
        var statePath = BridgeAssemblyState.SidePathFor(fixture.AssemblyPath);
        var assemblyBytes = File.ReadAllBytes(fixture.AssemblyPath);
        var stateBytes = File.ReadAllBytes(statePath);
        var assemblyWrite = File.GetLastWriteTimeUtc(fixture.AssemblyPath);
        var stateWrite = File.GetLastWriteTimeUtc(statePath);

        var first = RunPreview(fixture, actual);
        var second = RunPreview(fixture, actual);

        Assert.True(first.CanApply);
        Assert.True(second.CanApply);
        Assert.Equal(first.Summary, second.Summary);
        Assert.Equal(first.Reason, second.Reason);
        Assert.Equal(
            first.Components.Select(Project),
            second.Components.Select(Project));
        Assert.Equal(
            first.BlockingReasons.Select(item => item.Message),
            second.BlockingReasons.Select(item => item.Message));
        Assert.Equal(
            first.Warnings.Select(item => item.Message),
            second.Warnings.Select(item => item.Message));
        Assert.Equal(assemblyBytes, File.ReadAllBytes(fixture.AssemblyPath));
        Assert.Equal(stateBytes, File.ReadAllBytes(statePath));
        Assert.Equal(assemblyWrite, File.GetLastWriteTimeUtc(fixture.AssemblyPath));
        Assert.Equal(stateWrite, File.GetLastWriteTimeUtc(statePath));
    }

    [Fact]
    public void ReopenedAssembly_ResolvesOccurrenceNameByPersistedComponentId()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 2);
        var requests = fixture.Placement.Requests;
        var entities = requests.Select(request => Entity(request)).ToArray();
        var identities = entities.Select((entity, index) =>
            new BridgeOccurrenceIdentity(
                500 + index,
                entity.OccurrenceName,
                entity.ComponentId,
                entity.BodyOrdinal,
                "sync-1",
                entity.NativePartFileName)).ToArray();
        WriteState(fixture.AssemblyPath, entities, identities);

        // SOLIDWORKS reverts occurrence names to the part name after Save/Close/Reopen.
        var actual = entities
            .Select((entity, index) => new SolidWorksAssemblyComponentSnapshot(
                entity.NativePartFileName,
                entity.NativePartFileName,
                entity.AppliedTransform,
                false,
                false,
                500 + index))
            .ToArray();

        var report = RunPreview(fixture, actual);

        Assert.True(report.CanApply, string.Join("; ", report.BlockingReasons.Select(item => item.Code + " " + item.Message)));
        Assert.Equal(2, report.Summary.Preserve);
        Assert.Equal(0, report.Summary.Conflict);
        Assert.Equal(
            entities.Select(item => item.OccurrenceName).OrderBy(item => item, StringComparer.Ordinal),
            report.Components.Select(item => item.OccurrenceName).OrderBy(item => item, StringComparer.Ordinal));
    }

    [Fact]
    public void UnknownPersistedComponentId_BlocksPreview()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity }, new[]
        {
            new BridgeOccurrenceIdentity(
                27,
                entity.OccurrenceName,
                entity.ComponentId,
                entity.BodyOrdinal,
                "sync-1",
                entity.NativePartFileName),
        });

        var report = RunPreview(fixture, new[]
        {
            new SolidWorksAssemblyComponentSnapshot(
                entity.NativePartFileName,
                entity.NativePartFileName,
                entity.AppliedTransform,
                false,
                false,
                99),
        });

        Assert.False(report.CanApply);
        Assert.Contains(report.BlockingReasons, item =>
            item.Code == "EMB-DIAG-013" && item.Message.Contains("missing", StringComparison.Ordinal));
        Assert.Contains(report.BlockingReasons, item =>
            item.Code == "EMB-DIAG-013" && item.Message.Contains("not recorded", StringComparison.Ordinal));
    }

    private static BridgeSyncPreviewReport RunPreview(
        Fixture fixture,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot> actual) =>
        new BridgeSyncPreviewService().Preview(
            fixture.AssemblyPath,
            fixture.PackageDirectory,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            actual);

    private static string Project(BridgeSyncPreviewComponent component) =>
        string.Join(
            "|",
            component.ComponentId ?? "null",
            component.BodyOrdinal?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "null",
            component.Designator,
            component.OccurrenceName,
            component.CurrentState,
            component.PackageState,
            component.Ownership,
            component.Action,
            component.Placement,
            component.Geometry,
            component.WillChangeAssembly,
            string.Join(";", component.Reasons));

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
        string? partFileName = null,
        Matrix4x4D? transform = null) =>
        new(
            request.ComponentId,
            request.BodyOrdinal,
            request.Designator,
            SolidWorksAssemblySyncPlanner.BuildOccurrenceName(request.ComponentId, request.BodyOrdinal),
            partFileName ?? Path.GetFileName(request.NativePartPath),
            transform ?? request.Transform,
            BridgeAssemblyEntityStatus.Active);

    private static SolidWorksAssemblyComponentSnapshot[] Snapshot(BridgeAssemblyEntity entity) =>
        new[]
        {
            new SolidWorksAssemblyComponentSnapshot(
                entity.OccurrenceName,
                entity.NativePartFileName,
                entity.AppliedTransform,
                false),
        };

    private static void WriteState(
        string assemblyPath,
        IReadOnlyList<BridgeAssemblyEntity> entities,
        IReadOnlyList<BridgeOccurrenceIdentity>? identities = null)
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
                Identities = identities ?? Array.Empty<BridgeOccurrenceIdentity>(),
            });
    }

    private sealed record Fixture(
        string AssemblyPath,
        string PackageDirectory,
        PackageReadResult Read,
        SolidWorksImportPlan ImportPlan,
        SolidWorksPlacementPlan Placement);
}
