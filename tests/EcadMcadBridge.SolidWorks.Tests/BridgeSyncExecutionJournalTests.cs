using EcadMcadBridge.Core.Model;
using EcadMcadBridge.Core.Packaging;
using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Interop;
using EcadMcadBridge.SolidWorks.Placement;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class BridgeSyncExecutionJournalTests
{
    private static readonly Guid PackageId = Guid.Parse("99999999-9999-9999-9999-999999999999");

    [Fact]
    public void SuccessfulApply_WritesFullJournal()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var journalDirectory = Path.Combine(temp.Path, "journal");

        var result = new BridgeSyncApplyService().Apply(
            preview,
            fixture.AssemblyPath,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            Snapshot(entity),
            baselineError: null,
            inspectionWarnings: null,
            solidWorks: null,
            board: null,
            executor: (target, read, plan, placement, board, previewId) =>
            {
                MarkApplied(target, previewId!);
                return Success(target);
            },
            journalDirectory: journalDirectory);

        Assert.True(
            result.Status == BridgeSyncApplyStatus.Verified,
            result.Status + ": " + result.RejectionCode + " | " + string.Join("; ", result.BlockingReasons));
        Assert.NotNull(result.ExecutionId);
        var journal = new BridgeSyncExecutionJournalService(journalDirectory);
        var entry = journal.TryRead(result.ExecutionId!, out var error);
        Assert.NotNull(entry);
        Assert.Equal(BridgeSyncExecutionStatus.Verified, entry!.Status);
        Assert.Equal(preview.PreviewId, entry.PreviewId);
        Assert.Contains(entry.Steps, step => step.Action == BridgeSyncStepAction.Replace
            && step.Result == BridgeSyncStepStatus.Completed);
        Assert.Contains(entry.Steps, step => step.Action == BridgeSyncStepAction.Save
            && step.Result == BridgeSyncStepStatus.Completed);
        Assert.Contains(entry.Steps, step => step.Action == BridgeSyncStepAction.Reopen
            && step.Result == BridgeSyncStepStatus.Completed);
        Assert.Contains(entry.Steps, step => step.Action == BridgeSyncStepAction.Verify
            && step.Result == BridgeSyncStepStatus.Completed);
    }

    [Fact]
    public void PreflightRejection_WritesNoJournal()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity)) with
        {
            PackageFingerprint = new string('a', 64),
        };
        var journalDirectory = Path.Combine(temp.Path, "journal");

        var result = new BridgeSyncApplyService().Apply(
            preview,
            fixture.AssemblyPath,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            Snapshot(entity),
            baselineError: null,
            inspectionWarnings: null,
            executor: (_, _, _, _, _, _) => throw new InvalidOperationException("must not run"),
            journalDirectory: journalDirectory);

        Assert.Equal(BridgeSyncApplyStatus.Rejected, result.Status);
        Assert.Null(result.ExecutionId);
        Assert.False(Directory.Exists(journalDirectory) && Directory.EnumerateFiles(journalDirectory).Any());
    }

    [Fact]
    public void InterruptedApply_LeavesStartedStepUncertain()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var journalDirectory = Path.Combine(temp.Path, "journal");
        var journal = new BridgeSyncExecutionJournalService(journalDirectory);

        Assert.True(journal.TryBegin(
            fixture.AssemblyPath, preview, PackageId.ToString("D"), DateTimeOffset.UtcNow,
            out var executionId, out var beginError), beginError);
        Assert.True(journal.TryStartStep(
            executionId, BridgeSyncStepAction.Replace, entity.ComponentId, entity.BodyOrdinal,
            entity.OccurrenceName, "before", "after", DateTimeOffset.UtcNow, out var stepId, out var stepError),
            stepError);

        var loaded = journal.TryRead(executionId, out var error);
        Assert.NotNull(loaded);
        Assert.Equal(BridgeSyncExecutionStatus.Started, loaded!.Status);
        var step = Assert.Single(loaded.Steps);
        Assert.Equal(BridgeSyncStepStatus.Started, step.Result);
        Assert.Null(step.CompletedAtUtc);
    }

    [Fact]
    public void FailureDuringMutation_RecordsUncertainSteps()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 2);
        var entities = fixture.Placement.Requests
            .Select(request => Entity(request, "old-part.SLDPRT"))
            .ToArray();
        WriteState(fixture.AssemblyPath, entities);
        var preview = Preview(fixture, entities.Select(item => Snapshot(item)).SelectMany(item => item).ToArray());
        var journalDirectory = Path.Combine(temp.Path, "journal");

        var result = new BridgeSyncApplyService().Apply(
            preview,
            fixture.AssemblyPath,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            entities.Select(item => Snapshot(item)).SelectMany(item => item).ToArray(),
            baselineError: null,
            inspectionWarnings: null,
            executor: (_, _, _, _, _, _) => throw new InvalidOperationException("injected"),
            journalDirectory: journalDirectory);

        Assert.True(
            result.Status == BridgeSyncApplyStatus.Uncertain,
            result.Status + ": " + result.RejectionCode + " | " + string.Join("; ", result.BlockingReasons));
        Assert.NotNull(result.ExecutionId);
        var entry = new BridgeSyncExecutionJournalService(journalDirectory)
            .TryRead(result.ExecutionId!, out _);
        Assert.NotNull(entry);
        Assert.Equal(BridgeSyncExecutionStatus.Uncertain, entry!.Status);
        Assert.All(entry.Steps, step => Assert.Equal(BridgeSyncStepStatus.Uncertain, step.Result));
    }

    [Fact]
    public void SaveFailure_IsRecordedWithoutVerifySuccess()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var journalDirectory = Path.Combine(temp.Path, "journal");

        var result = new BridgeSyncApplyService().Apply(
            preview,
            fixture.AssemblyPath,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            Snapshot(entity),
            baselineError: null,
            inspectionWarnings: null,
            executor: (target, _, _, _, _, _) => Failure(target, "save_failed"),
            journalDirectory: journalDirectory);

        Assert.Equal(BridgeSyncApplyStatus.Uncertain, result.Status);
        var entry = new BridgeSyncExecutionJournalService(journalDirectory)
            .TryRead(result.ExecutionId!, out _);
        Assert.NotNull(entry);
        Assert.Equal(
            BridgeSyncStepStatus.Failed,
            entry!.Steps.Single(step => step.Action == BridgeSyncStepAction.Verify).Result);
        Assert.NotEqual(
            BridgeSyncStepStatus.Completed,
            entry.Steps.Single(step => step.Action == BridgeSyncStepAction.Save).Result);
    }

    [Fact]
    public void ReopenFailure_IsRecordedAsFailed()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var journalDirectory = Path.Combine(temp.Path, "journal");

        var result = new BridgeSyncApplyService().Apply(
            preview,
            fixture.AssemblyPath,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            Snapshot(entity),
            baselineError: null,
            inspectionWarnings: null,
            executor: (target, _, _, _, _, _) => Failure(target, "verification_failed"),
            journalDirectory: journalDirectory);

        Assert.Equal(BridgeSyncApplyStatus.Uncertain, result.Status);
        var entry = new BridgeSyncExecutionJournalService(journalDirectory)
            .TryRead(result.ExecutionId!, out _);
        var reopen = entry!.Steps.Single(step => step.Action == BridgeSyncStepAction.Reopen);
        Assert.Equal(BridgeSyncStepStatus.Failed, reopen.Result);
        var verify = entry.Steps.Single(step => step.Action == BridgeSyncStepAction.Verify);
        Assert.Equal(BridgeSyncStepStatus.Failed, verify.Result);
    }

    [Fact]
    public void JournalWriteFailureBeforeMutation_BlocksApply()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var invalidDirectory = Path.Combine(temp.Path, "not-a-directory");
        File.WriteAllText(invalidDirectory, "blocked");
        var executorCalls = 0;

        var result = new BridgeSyncApplyService().Apply(
            preview,
            fixture.AssemblyPath,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            Snapshot(entity),
            baselineError: null,
            inspectionWarnings: null,
            executor: (_, _, _, _, _, _) =>
            {
                executorCalls++;
                return Success(fixture.AssemblyPath);
            },
            journalDirectory: invalidDirectory);

        Assert.Equal(BridgeSyncApplyStatus.Rejected, result.Status);
        Assert.Equal("JournalWriteFailed", result.RejectionCode);
        Assert.Equal(0, executorCalls);
    }

    [Fact]
    public void CorruptJournal_IsRejected()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var directory = Path.Combine(temp.Path, "journal");
        Directory.CreateDirectory(directory);
        var executionId = Guid.NewGuid().ToString("D");
        File.WriteAllText(Path.Combine(directory, executionId + ".json"), "{ not json");

        var entry = BridgeSyncExecutionJournalStore.TryRead(executionId, directory, out var error);

        Assert.Null(entry);
        Assert.Contains("corrupt", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UnknownSchemaVersion_IsRejected()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var directory = Path.Combine(temp.Path, "journal");
        Directory.CreateDirectory(directory);
        var executionId = Guid.NewGuid().ToString("D");
        File.WriteAllText(
            Path.Combine(directory, executionId + ".json"),
            "{\"schema\":\"ecad-mcad-bridge/solidworks-execution-journal\",\"schemaVersion\":\"9.9.9\",\"execution\":{}}");

        var entry = BridgeSyncExecutionJournalStore.TryRead(executionId, directory, out var error);

        Assert.Null(entry);
        Assert.Contains("unsupported", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DuplicateStepId_IsRejected()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var directory = Path.Combine(temp.Path, "journal");
        var assemblyDirectory = Path.Combine(temp.Path, "assembly");
        Directory.CreateDirectory(assemblyDirectory);
        var fixture = Setup(assemblyDirectory, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var journal = new BridgeSyncExecutionJournalService(directory);
        Assert.True(journal.TryBegin(
            fixture.AssemblyPath, preview, null, DateTimeOffset.UtcNow,
            out var executionId, out var beginError), beginError);
        Assert.True(journal.TryStartStep(
            executionId, BridgeSyncStepAction.Save, null, null, null, null, null,
            DateTimeOffset.UtcNow, out _, out var stepError), stepError);
        var file = ReadFile(directory, executionId);
        var duplicated = file! with
        {
            Execution = file.Execution with
            {
                Steps = file.Execution.Steps
                    .Concat(new[] { file.Execution.Steps[0] with { Ordinal = 99 } })
                    .ToArray(),
            },
        };
        WriteFile(directory, executionId, duplicated);

        var entry = BridgeSyncExecutionJournalStore.TryRead(executionId, directory, out var error);

        Assert.Null(entry);
        Assert.Contains("duplicate", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ExecutionIdMismatch_IsRejected()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var directory = Path.Combine(temp.Path, "journal");
        var assemblyDirectory = Path.Combine(temp.Path, "assembly");
        Directory.CreateDirectory(assemblyDirectory);
        var fixture = Setup(assemblyDirectory, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var journal = new BridgeSyncExecutionJournalService(directory);
        Assert.True(journal.TryBegin(
            fixture.AssemblyPath, preview, null, DateTimeOffset.UtcNow,
            out var executionId, out var beginError), beginError);
        var file = ReadFile(directory, executionId);
        var mismatched = file! with
        {
            Execution = file.Execution with { ExecutionId = Guid.NewGuid().ToString("D") },
        };
        WriteFile(directory, executionId, mismatched);

        var entry = BridgeSyncExecutionJournalStore.TryRead(executionId, directory, out var error);

        Assert.Null(entry);
        Assert.Contains("invalid", error, StringComparison.OrdinalIgnoreCase);
    }

    private static readonly System.Text.Json.JsonSerializerOptions JournalJson = new()
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
    };

    private static BridgeSyncExecutionJournalFile? ReadFile(string directory, string executionId) =>
        System.Text.Json.JsonSerializer.Deserialize<BridgeSyncExecutionJournalFile>(
            File.ReadAllText(Path.Combine(directory, executionId + ".json")),
            JournalJson);

    private static void WriteFile(string directory, string executionId, BridgeSyncExecutionJournalFile file) =>
        File.WriteAllText(
            Path.Combine(directory, executionId + ".json"),
            System.Text.Json.JsonSerializer.Serialize(file, JournalJson));

    [Fact]
    public void RepeatCompletedPreview_DoesNotStartNewJournal()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var journalDirectory = Path.Combine(temp.Path, "journal");
        var journal = new BridgeSyncExecutionJournalService(journalDirectory);

        Assert.True(journal.TryBegin(
            fixture.AssemblyPath, preview, PackageId.ToString("D"), DateTimeOffset.UtcNow,
            out var executionId, out var error), error);
        Assert.True(journal.TryFinish(
            executionId, BridgeSyncExecutionStatus.Verified, "verified", null, DateTimeOffset.UtcNow, out error),
            error);

        Assert.False(journal.TryBegin(
            fixture.AssemblyPath, preview, PackageId.ToString("D"), DateTimeOffset.UtcNow,
            out _, out var secondError));
        Assert.Contains("completed", secondError, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Reconciliation_WithVerifiedJournalButLiveMismatch_IsConflict()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var journalDirectory = Path.Combine(temp.Path, "journal");
        var journal = new BridgeSyncExecutionJournalService(journalDirectory);
        Assert.True(journal.TryBegin(
            fixture.AssemblyPath, preview, PackageId.ToString("D"), DateTimeOffset.UtcNow,
            out var executionId, out var beginError), beginError);
        Assert.True(journal.TryFinish(
            executionId, BridgeSyncExecutionStatus.Verified, "verified", null, DateTimeOffset.UtcNow,
            out var finishError), finishError);
        var entry = journal.TryRead(executionId, out _);

        var reconciliation = new BridgeSyncReconciliationService().Reconcile(
            BridgeAssemblyStateStore.TryLoad(
                BridgeAssemblyState.SidePathFor(fixture.AssemblyPath), out _)!,
            preview,
            Snapshot(entity),
            baselineError: null,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            board: null,
            Array.Empty<string>(),
            entry);

        Assert.Equal(BridgeSyncReconciliationStatus.Conflict, reconciliation.Status);
        Assert.False(reconciliation.ExecutionJournalConsistent);
    }

    [Fact]
    public void ReadJournal_DoesNotMutateAssemblyOrState()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var journalDirectory = Path.Combine(temp.Path, "journal");
        var journal = new BridgeSyncExecutionJournalService(journalDirectory);
        Assert.True(journal.TryBegin(
            fixture.AssemblyPath, preview, PackageId.ToString("D"), DateTimeOffset.UtcNow,
            out var executionId, out _), "begin");
        var statePath = BridgeAssemblyState.SidePathFor(fixture.AssemblyPath);
        var stateBytes = File.ReadAllBytes(statePath);
        var assemblyBytes = File.ReadAllBytes(fixture.AssemblyPath);

        _ = journal.TryRead(executionId, out _);
        _ = journal.ListForAssembly(fixture.AssemblyPath, out _);

        Assert.Equal(stateBytes, File.ReadAllBytes(statePath));
        Assert.Equal(assemblyBytes, File.ReadAllBytes(fixture.AssemblyPath));
    }

    [Fact]
    public void MissingJournalDirectory_IsEmptyList()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var entries = BridgeSyncExecutionJournalStore.ListForAssembly(
            Path.Combine(temp.Path, "bridge.SLDASM"),
            Path.Combine(temp.Path, "missing"),
            out var error);

        Assert.Empty(entries);
        Assert.True(string.IsNullOrEmpty(error));
    }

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

    private static void MarkApplied(string assemblyPath, string previewId)
    {
        var path = BridgeAssemblyState.SidePathFor(assemblyPath);
        var state = BridgeAssemblyStateStore.TryLoad(path, out _);
        BridgeAssemblyStateStore.Write(path, state! with
        {
            AppliedPreviewId = previewId,
            ConfirmedSyncId = "sync-recovered",
        });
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

    private static SolidWorksAssemblySyncResult Failure(string assemblyPath, string status) =>
        new(
            assemblyPath,
            status,
            false,
            0,
            0,
            0,
            0,
            0,
            Array.Empty<string>(),
            new[]
            {
                new SolidWorksDiagnostic("SW-SYNC-199", SolidWorksDiagnosticSeverity.Error, assemblyPath, status),
            },
            Lifecycle(),
            null);

    private static SolidWorksDocumentLifecycle Lifecycle() =>
        new(1, 1, 1, 0, Array.Empty<string>(), SolidWorksCleanupStatus.Verified,
            SolidWorksDocumentSnapshotStatus.Available, SolidWorksDocumentSnapshotStatus.Available);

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
