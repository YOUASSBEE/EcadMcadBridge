using System.Text.Json;
using EcadMcadBridge.Core.Model;
using EcadMcadBridge.Core.Packaging;
using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Interop;
using EcadMcadBridge.SolidWorks.Placement;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class BridgeSyncApplyTests
{
    private static readonly Guid PackageId = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private static readonly Guid OtherPackageId = Guid.Parse("77777777-7777-7777-7777-777777777777");

    private static readonly JsonSerializerOptions PreviewJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    [Fact]
    public void ConfirmedPreview_IsAppliedAndVerified()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, partFileName: "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });
        var actual = Snapshot(entity);
        var preview = SavePreview(fixture, actual);
        var executorCalls = 0;

        var result = Apply(
            fixture,
            preview,
            actual,
            (target, read, importPlan, placementPlan, board, previewId) =>
            {
                executorCalls++;
                Assert.Equal(preview.PreviewId, previewId);
                MarkApplied(target, previewId!);
                return Success(target);
            });

        Assert.Equal(BridgeSyncApplyStatus.Verified, result.Status);
        Assert.True(result.Verified);
        Assert.Equal(1, executorCalls);
        Assert.Equal(preview.PreviewId, result.PreviewId);
        Assert.Equal(PackageId.ToString("D"), result.PackageId);
        Assert.Contains(result.AppliedActions, item =>
            item.Contains(nameof(SolidWorksSyncAction.ReplaceGeometry), StringComparison.Ordinal));
        Assert.Empty(result.BlockingReasons);
        Assert.NotNull(BridgeAssemblyStateStore.TryLoad(
            BridgeAssemblyState.SidePathFor(fixture.AssemblyPath), out _));
    }

    [Fact]
    public void StalePackage_IsRejectedWithoutCadMutation()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = SavePreview(fixture, Snapshot(entity));
        var other = WritePackage(temp.Path, "other-package", componentCount: 1, OtherPackageId);
        var stateBytes = File.ReadAllBytes(BridgeAssemblyState.SidePathFor(fixture.AssemblyPath));
        var executorCalls = 0;

        var result = Apply(
            fixture with { PackageDirectory = other.Directory, Read = other.Read },
            preview,
            Snapshot(entity),
            (_, _, _, _, _, _) =>
            {
                executorCalls++;
                return Success(fixture.AssemblyPath);
            });

        Assert.Equal(BridgeSyncApplyStatus.Rejected, result.Status);
        Assert.Equal("StalePreview", result.RejectionCode);
        Assert.Contains(result.BlockingReasons, item => item.Contains("package changed", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0, executorCalls);
        Assert.Equal(stateBytes, File.ReadAllBytes(BridgeAssemblyState.SidePathFor(fixture.AssemblyPath)));
    }

    [Fact]
    public void ChangedAssembly_IsRejectedWithoutCadMutation()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = SavePreview(fixture, Snapshot(entity));
        var changed = new[]
        {
            new SolidWorksAssemblyComponentSnapshot(
                entity.OccurrenceName,
                "different-part.SLDPRT",
                entity.AppliedTransform,
                false),
        };
        var executorCalls = 0;

        var result = Apply(
            fixture,
            preview,
            changed,
            (_, _, _, _, _, _) =>
            {
                executorCalls++;
                return Success(fixture.AssemblyPath);
            });

        Assert.Equal(BridgeSyncApplyStatus.Rejected, result.Status);
        Assert.Equal("StalePreview", result.RejectionCode);
        Assert.Contains(result.BlockingReasons, item =>
            item.Contains("assembly inventory changed", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0, executorCalls);
    }

    [Fact]
    public void ChangedOwnership_IsRejectedWithoutCadMutation()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = SavePreview(fixture, Snapshot(entity));
        var state = BridgeAssemblyStateStore.TryLoad(
            BridgeAssemblyState.SidePathFor(fixture.AssemblyPath), out _)!;
        BridgeAssemblyStateStore.Write(
            BridgeAssemblyState.SidePathFor(fixture.AssemblyPath),
            state with
            {
                ConfirmedSyncId = "sync-2",
                Entities = state.Entities
                    .Select(item => item with { Status = BridgeAssemblyEntityStatus.Stale })
                    .ToArray(),
            });
        var executorCalls = 0;

        var result = Apply(
            fixture,
            preview,
            Snapshot(entity),
            (_, _, _, _, _, _) =>
            {
                executorCalls++;
                return Success(fixture.AssemblyPath);
            });

        Assert.Equal(BridgeSyncApplyStatus.Rejected, result.Status);
        Assert.Equal("StalePreview", result.RejectionCode);
        Assert.Contains(result.BlockingReasons, item =>
            item.Contains("ownership state changed", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0, executorCalls);
    }

    [Fact]
    public void AlreadyAppliedPreview_IsRejectedWithoutCadMutation()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = SavePreview(fixture, Snapshot(entity));
        var state = BridgeAssemblyStateStore.TryLoad(
            BridgeAssemblyState.SidePathFor(fixture.AssemblyPath), out _)!;
        BridgeAssemblyStateStore.Write(
            BridgeAssemblyState.SidePathFor(fixture.AssemblyPath),
            state with { AppliedPreviewId = preview.PreviewId });
        var executorCalls = 0;

        var result = Apply(
            fixture,
            preview,
            Snapshot(entity),
            (_, _, _, _, _, _) =>
            {
                executorCalls++;
                return Success(fixture.AssemblyPath);
            });

        Assert.Equal(BridgeSyncApplyStatus.Rejected, result.Status);
        Assert.Equal("AlreadyApplied", result.RejectionCode);
        Assert.Contains(result.BlockingReasons, item => item.Contains("already been applied", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0, executorCalls);
    }

    [Fact]
    public void UnrecordedBridgeOwnedOccurrence_IsRejectedWithoutCadMutation()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var conflicting = Snapshot(entity)
            .Append(new SolidWorksAssemblyComponentSnapshot(
                SolidWorksAssemblySyncPlanner.BuildOccurrenceName("component-unknown", 0),
                "unknown.SLDPRT",
                Matrix4x4D.Identity,
                false))
            .ToArray();
        var preview = SavePreview(fixture, conflicting);
        var executorCalls = 0;

        var result = Apply(
            fixture,
            preview,
            conflicting,
            (_, _, _, _, _, _) =>
            {
                executorCalls++;
                return Success(fixture.AssemblyPath);
            });

        Assert.Equal(BridgeSyncApplyStatus.Rejected, result.Status);
        Assert.False(result.Verified);
        Assert.Contains(result.BlockingReasons, item =>
            item.Contains("not applicable", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0, executorCalls);
    }

    [Fact]
    public void MutationException_ReturnsUncertainWithoutStateWrite()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = SavePreview(fixture, Snapshot(entity));
        var stateBytes = File.ReadAllBytes(BridgeAssemblyState.SidePathFor(fixture.AssemblyPath));

        var result = Apply(
            fixture,
            preview,
            Snapshot(entity),
            (_, _, _, _, _, _) => throw new InvalidOperationException("injected failure"));

        Assert.Equal(BridgeSyncApplyStatus.Uncertain, result.Status);
        Assert.Equal("CadMutationFailed", result.RejectionCode);
        Assert.False(result.Verified);
        Assert.Equal(stateBytes, File.ReadAllBytes(BridgeAssemblyState.SidePathFor(fixture.AssemblyPath)));
    }

    [Fact]
    public void VerificationFailure_ReturnsUncertainWithoutConfirmedState()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = SavePreview(fixture, Snapshot(entity));
        var stateBytes = File.ReadAllBytes(BridgeAssemblyState.SidePathFor(fixture.AssemblyPath));

        var result = Apply(
            fixture,
            preview,
            Snapshot(entity),
            (_, _, _, _, _, _) => new SolidWorksAssemblySyncResult(
                fixture.AssemblyPath,
                "verification_failed",
                false,
                0,
                0,
                0,
                0,
                1,
                Array.Empty<string>(),
                new[]
                {
                    new SolidWorksDiagnostic(
                        "SW-SYNC-190",
                        SolidWorksDiagnosticSeverity.Error,
                        fixture.AssemblyPath,
                        "The reopened occurrence did not match the expected state."),
                },
                Lifecycle(),
                null));

        Assert.Equal(BridgeSyncApplyStatus.Uncertain, result.Status);
        Assert.False(result.Verified);
        Assert.Equal(1, result.Conflicts);
        Assert.Contains(result.BlockingReasons, item => item.Contains("reopened occurrence", StringComparison.Ordinal));
        Assert.Equal(stateBytes, File.ReadAllBytes(BridgeAssemblyState.SidePathFor(fixture.AssemblyPath)));
    }

    [Fact]
    public void SavedPreviewJson_RoundTripsThroughLoader()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var report = new BridgeSyncPreviewService().Preview(
            fixture.AssemblyPath,
            fixture.PackageDirectory,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            Snapshot(entity));
        var path = Path.Combine(temp.Path, "preview.json");
        File.WriteAllText(path, JsonSerializer.Serialize(report, PreviewJson));

        var loaded = new BridgeSyncApplyService().TryLoad(path, out var preview, out var error);

        Assert.True(loaded, error);
        Assert.NotNull(preview);
        Assert.Equal(report.PreviewId, preview!.PreviewId);
        Assert.Equal(report.PackageFingerprint, preview.PackageFingerprint);
        Assert.Equal(report.PlanFingerprint, preview.PlanFingerprint);
        Assert.Equal(report.CanApply, preview.CanApply);
        Assert.Equal(report.Components.Count, preview.Components.Count);
    }

    [Fact]
    public void UnsupportedPreviewSchema_IsRejectedByLoader()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var report = new BridgeSyncPreviewService().Preview(
            fixture.AssemblyPath,
            fixture.PackageDirectory,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            Snapshot(entity));
        var path = Path.Combine(temp.Path, "preview.json");
        File.WriteAllText(
            path,
            JsonSerializer.Serialize(report with { SchemaVersion = "9.9.9" }, PreviewJson));

        var loaded = new BridgeSyncApplyService().TryLoad(path, out _, out var error);

        Assert.False(loaded);
        Assert.Contains("unsupported", error, StringComparison.OrdinalIgnoreCase);
    }

    private static BridgeSyncApplyResult Apply(
        Fixture fixture,
        BridgeSyncPreviewReport preview,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot> actual,
        Func<string, PackageReadResult, SolidWorksImportPlan, SolidWorksPlacementPlan,
            SolidWorksPlacedBoardOccurrence?, string?, SolidWorksAssemblySyncResult> executor) =>
        new BridgeSyncApplyService().Apply(
            preview,
            fixture.AssemblyPath,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            actual,
            null,
            Array.Empty<string>(),
            null,
            null,
            executor);

    private static BridgeSyncPreviewReport SavePreview(
        Fixture fixture,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot> actual)
    {
        var report = new BridgeSyncPreviewService().Preview(
            fixture.AssemblyPath,
            fixture.PackageDirectory,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            actual);
        var path = Path.Combine(Path.GetDirectoryName(fixture.AssemblyPath)!, "preview.json");
        File.WriteAllText(path, JsonSerializer.Serialize(report, PreviewJson));
        Assert.True(new BridgeSyncApplyService().TryLoad(path, out _, out var error), error);
        return report;
    }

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

    private static (PackageReadResult Read, string Directory) WritePackage(
        string parent,
        string name,
        int componentCount,
        Guid packageId)
    {
        var directory = Path.Combine(parent, name);
        var ids = Enumerable.Range(1, componentCount)
            .Select(index => "component-" + index.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .ToArray();
        var snapshot = PlanTestFixture.Snapshot(ids);
        var assets = ids
            .Select((id, index) =>
            {
                var assetKey = "a" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var step = Path.Combine(parent, name + "-" + assetKey + ".step");
                File.WriteAllText(step, "ISO-10303-21;\nHEADER;\nENDSEC;\nEND-ISO-10303-21;\n");
                return (assetKey, step);
            })
            .ToArray();
        var written = ExchangePackageWriter.Write(
            directory,
            snapshot,
            new PackageWriteOptions
            {
                PackageId = packageId,
                CreatedAtUtc = new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero),
                Producer = new PackageProducer { Component = "EcadMcadBridge.Tests", Version = "0.4.0" },
                Source = new PackageSource
                {
                    Cad = "altium",
                    DocumentSha256 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
                },
                Capabilities = new[] { "component-placement" },
            },
            new ComponentModelsWriteRequest
            {
                Assets = assets
                    .Select(item => new ComponentModelAssetSource
                    {
                        AssetKey = item.assetKey,
                        SourcePath = item.step,
                        Format = ComponentModelAssetFormat.StepAp214,
                    })
                    .ToArray(),
                Components = ids
                    .Select((id, index) => new ComponentModelWriteEntry
                    {
                        ComponentId = id,
                        Designator = "U" + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                        Bodies = new[]
                        {
                            new ComponentBodyWriteEntry
                            {
                                BodyOrdinal = 0,
                                Representation = ComponentModelRepresentation.Generic,
                                SourceOrigin = ComponentModelSourceOrigin.Embedded,
                                AssetAcquisition = ComponentModelAssetAcquisition.SdkExport,
                                AssetKey = assets[index].assetKey,
                                Origin = new ModelOrigin { XIu = 0, XMm = 0, YIu = 0, YMm = 0 },
                                State = new ModelState
                                {
                                    RotationXDegRaw = 0,
                                    RotationYDegRaw = 0,
                                    RotationZDegRaw = 0,
                                    DzIu = 0,
                                    DzMm = 0,
                                },
                                ModelRotationDegRaw = 0,
                                BodyProjection = ComponentBodyProjection.Top,
                                ModelStateSource = ComponentModelStateSource.PlacedBodyEffective,
                                StandoffHeight = LengthValue.FromIu(0),
                                OverallHeight = LengthValue.FromIu(3_000_000),
                            },
                        },
                    })
                    .ToArray(),
            });
        Assert.True(written.IsSuccess, string.Join("; ", written.Errors.Select(item => item.Message)));
        var read = ExchangePackageReader.Read(written.PackageDirectory!);
        Assert.True(read.IsSuccess, string.Join("; ", read.Errors.Select(item => item.Message)));
        return (read, written.PackageDirectory!);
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

    private static SolidWorksAssemblyComponentSnapshot[] Snapshot(BridgeAssemblyEntity entity) =>
        new[]
        {
            new SolidWorksAssemblyComponentSnapshot(
                entity.OccurrenceName,
                entity.NativePartFileName,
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

    private static void MarkApplied(string assemblyPath, string previewId)
    {
        var path = BridgeAssemblyState.SidePathFor(assemblyPath);
        var state = BridgeAssemblyStateStore.TryLoad(path, out var error);
        Assert.NotNull(state);
        BridgeAssemblyStateStore.Write(path, state! with { AppliedPreviewId = previewId });
    }

    private static SolidWorksAssemblySyncResult Success(string assemblyPath) =>
        new(
            assemblyPath,
            "verified",
            true,
            0,
            1,
            0,
            0,
            0,
            Array.Empty<string>(),
            Array.Empty<SolidWorksDiagnostic>(),
            Lifecycle(),
            new BridgeSyncSummary(0, 0, 1, 0, 0, 0));

    private static SolidWorksDocumentLifecycle Lifecycle() =>
        new(1, 1, 1, 0, Array.Empty<string>(), SolidWorksCleanupStatus.Verified,
            SolidWorksDocumentSnapshotStatus.Available, SolidWorksDocumentSnapshotStatus.Available);

    private sealed record Fixture(
        string AssemblyPath,
        string PackageDirectory,
        PackageReadResult Read,
        SolidWorksImportPlan ImportPlan,
        SolidWorksPlacementPlan Placement);
}
