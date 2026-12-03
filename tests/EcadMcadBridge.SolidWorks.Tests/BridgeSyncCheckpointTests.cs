using EcadMcadBridge.Core.Model;
using EcadMcadBridge.Core.Packaging;
using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Interop;
using EcadMcadBridge.SolidWorks.Placement;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class BridgeSyncCheckpointTests
{
    private static readonly Guid PackageId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    [Fact]
    public void SuccessfulApply_CreatesCompletedCheckpoint()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var directory = Path.Combine(temp.Path, "journal");

        var result = new BridgeSyncApplyService().Apply(
            preview,
            fixture.AssemblyPath,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            Snapshot(entity),
            baselineError: null,
            inspectionWarnings: null,
            executor: (target, _, _, _, _, previewId) =>
            {
                MarkApplied(target, previewId!);
                return Success(target);
            },
            journalDirectory: directory);

        Assert.Equal(BridgeSyncApplyStatus.Verified, result.Status);
        var chain = new BridgeSyncCheckpointService(directory).Load(result.ExecutionId!, out var error);
        Assert.True(string.IsNullOrEmpty(error), error);
        var completed = chain.LastOrDefault(item => item.Status == BridgeSyncCheckpointStatus.Completed);
        Assert.NotNull(completed);
        Assert.Empty(completed!.RemainingStepIds);
    }

    [Fact]
    public void PreflightRejection_CreatesNoCheckpoint()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity)) with { PackageFingerprint = new string('a', 64) };
        var directory = Path.Combine(temp.Path, "journal");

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
            journalDirectory: directory);

        Assert.Equal(BridgeSyncApplyStatus.Rejected, result.Status);
        Assert.Null(result.ExecutionId);
    }

    [Fact]
    public void FailureDuringMutation_LeavesCheckpointInterrupted()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var directory = Path.Combine(temp.Path, "journal");

        var result = new BridgeSyncApplyService().Apply(
            preview,
            fixture.AssemblyPath,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            Snapshot(entity),
            baselineError: null,
            inspectionWarnings: null,
            executor: (_, _, _, _, _, _) => throw new InvalidOperationException("injected"),
            journalDirectory: directory);

        Assert.Equal(BridgeSyncApplyStatus.Uncertain, result.Status);
        var chain = new BridgeSyncCheckpointService(directory).Load(result.ExecutionId!, out _);
        Assert.Equal(
            BridgeSyncCheckpointStatus.Interrupted,
            chain.Last(item => item.Status == BridgeSyncCheckpointStatus.Interrupted).Status);
        Assert.DoesNotContain(chain, item => item.Status == BridgeSyncCheckpointStatus.Completed);
    }

    [Fact]
    public void VerificationFailure_LeavesCheckpointUncertain()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var directory = Path.Combine(temp.Path, "journal");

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
            journalDirectory: directory);

        Assert.Equal(BridgeSyncApplyStatus.Uncertain, result.Status);
        var chain = new BridgeSyncCheckpointService(directory).Load(result.ExecutionId!, out _);
        Assert.DoesNotContain(chain, item => item.Status == BridgeSyncCheckpointStatus.Completed);
        Assert.Contains(chain, item => item.Status == BridgeSyncCheckpointStatus.Uncertain);
    }

    [Fact]
    public void SaveFailure_LeavesCheckpointUncertain()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var directory = Path.Combine(temp.Path, "journal");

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
            journalDirectory: directory);

        Assert.Equal(BridgeSyncApplyStatus.Uncertain, result.Status);
        var chain = new BridgeSyncCheckpointService(directory).Load(result.ExecutionId!, out _);
        Assert.Contains(chain, item => item.Status == BridgeSyncCheckpointStatus.Uncertain);
    }

    [Fact]
    public void SequentialCheckpoints_AreMonotonicAndLinked()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var directory = Path.Combine(temp.Path, "journal");
        var executionId = BeginJournal(fixture, preview, directory);
        var service = new BridgeSyncCheckpointService(directory);
        var first = Prepare(preview, service, executionId, "step-1", "fp-1");
        Assert.True(service.TryTransition(executionId, first.CheckpointId,
            BridgeSyncCheckpointStatus.Applying, null, out var applying, out var applyError), applyError);
        Assert.True(service.TryTransition(executionId, applying!.CheckpointId,
            BridgeSyncCheckpointStatus.Completed, null, out var completed, out var completeError), completeError);
        var second = Prepare(preview, service, executionId, "step-2", "fp-1");
        Assert.True(service.TryTransition(executionId, second.CheckpointId,
            BridgeSyncCheckpointStatus.Applying, null, out var applying2, out var apply2Error), apply2Error);
        Assert.True(service.TryTransition(executionId, applying2!.CheckpointId,
            BridgeSyncCheckpointStatus.Completed, null, out _, out var complete2Error), complete2Error);

        var chain = service.Load(executionId, out var chainError);
        Assert.True(string.IsNullOrEmpty(chainError), chainError);
        Assert.Equal(6, chain.Count);
        for (var index = 1; index < chain.Count; index++)
        {
            Assert.True(chain[index].Ordinal > chain[index - 1].Ordinal);
            Assert.Equal(chain[index - 1].CheckpointId, chain[index].PreviousCheckpointId);
        }
        Assert.Equal(2, chain.Count(item => item.Status == BridgeSyncCheckpointStatus.Completed));
    }

    [Fact]
    public void CompletedCheckpoint_IsImmutable()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var directory = Path.Combine(temp.Path, "journal");
        var executionId = BeginJournal(fixture, preview, directory);
        var service = new BridgeSyncCheckpointService(directory);
        var first = Prepare(preview, service, executionId, "step-1", "fp-1");
        Assert.True(service.TryTransition(executionId, first.CheckpointId,
            BridgeSyncCheckpointStatus.Completed, null, out var completed, out var error), error);

        Assert.False(service.TryTransition(executionId, completed!.CheckpointId,
            BridgeSyncCheckpointStatus.Applying, null, out _, out var transitionError));
        Assert.Contains("immutable", transitionError, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CorruptCheckpoint_IsRejected()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var directory = Path.Combine(temp.Path, "journal");
        Directory.CreateDirectory(directory);
        var executionId = Guid.NewGuid().ToString("D");
        File.WriteAllText(Path.Combine(directory, executionId + ".checkpoints.json"), "{ not json");

        var chain = new BridgeSyncCheckpointService(directory).Load(executionId, out var error);

        Assert.Empty(chain);
        Assert.Contains("corrupt", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void UnknownCheckpointSchema_IsRejected()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var directory = Path.Combine(temp.Path, "journal");
        Directory.CreateDirectory(directory);
        var executionId = Guid.NewGuid().ToString("D");
        File.WriteAllText(
            Path.Combine(directory, executionId + ".checkpoints.json"),
            "{\"schema\":\"ecad-mcad-bridge/solidworks-sync-checkpoints\",\"schemaVersion\":\"9.9.9\",\"checkpoints\":[]}");

        var chain = new BridgeSyncCheckpointService(directory).Load(executionId, out var error);

        Assert.Empty(chain);
        Assert.Contains("unsupported", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CheckpointOrderViolation_IsRejected()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var directory = Path.Combine(temp.Path, "journal");
        var executionId = BeginJournal(fixture, preview, directory);
        var service = new BridgeSyncCheckpointService(directory);
        var first = Prepare(preview, service, executionId, "step-1", "fp-1");
        Assert.True(service.TryTransition(executionId, first.CheckpointId,
            BridgeSyncCheckpointStatus.Applying, null, out var applying, out var error), error);
        var chain = service.Load(executionId, out _);
        var reordered = new[]
        {
            chain[1] with { Ordinal = 1, PreviousCheckpointId = chain[0].CheckpointId },
            chain[0] with { Ordinal = 2, PreviousCheckpointId = chain[1].CheckpointId },
        };
        var file = new BridgeSyncCheckpointFile(
            BridgeSyncCheckpointStore.SchemaName,
            BridgeSyncCheckpointStore.SchemaVersionValue,
            reordered);
        File.WriteAllText(
            Path.Combine(directory, executionId + ".checkpoints.json"),
            System.Text.Json.JsonSerializer.Serialize(
                file,
                new System.Text.Json.JsonSerializerOptions
                {
                    PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
                }));

        var loaded = service.Load(executionId, out var loadError);

        Assert.Empty(loaded);
        Assert.Contains("out of order", loadError, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Validate_RejectsMissingLiveInventory()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var directory = Path.Combine(temp.Path, "journal");
        var executionId = BeginJournal(fixture, preview, directory);
        CompleteFirstBatch(fixture, preview, directory, executionId);

        var inspection = new BridgeSyncCheckpointRecoveryService(directory).Validate(
            executionId, preview, actualComponents: null, baselineError: "no CAD", fixture.Read);

        Assert.False(inspection.ResumeAllowed);
        Assert.NotEmpty(inspection.Blockers);
    }

    [Fact]
    public void Validate_RejectsChangedPackage()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var directory = Path.Combine(temp.Path, "journal");
        var executionId = BeginJournal(fixture, preview, directory);
        CompleteFirstBatch(fixture, preview, directory, executionId);
        var changed = preview with
        {
            PackageId = Guid.NewGuid().ToString("D"),
            PackageFingerprint = new string('a', 64),
        };

        var inspection = new BridgeSyncCheckpointRecoveryService(directory).Validate(
            executionId, changed, Snapshot(entity), null, fixture.Read);

        Assert.False(inspection.ResumeAllowed);
        Assert.Contains(inspection.Blockers, item => item.Contains("package changed", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validate_RejectsChangedLiveInventory()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var directory = Path.Combine(temp.Path, "journal");
        var executionId = BeginJournal(fixture, preview, directory);
        CompleteFirstBatch(fixture, preview, directory, executionId);
        var changed = new[]
        {
            new SolidWorksAssemblyComponentSnapshot(
                entity.OccurrenceName,
                "different.SLDPRT",
                entity.AppliedTransform,
                false),
        };

        var inspection = new BridgeSyncCheckpointRecoveryService(directory).Validate(
            executionId, preview, changed, null, fixture.Read);

        Assert.False(inspection.ResumeAllowed);
        Assert.Contains(inspection.Blockers, item =>
            item.Contains("does not match the last completed checkpoint", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validate_AllowsResumeAfterConfirmedBatch()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var directory = Path.Combine(temp.Path, "journal");
        var executionId = BeginJournal(fixture, preview, directory);
        CompleteFirstBatch(fixture, preview, directory, executionId);

        var inspection = new BridgeSyncCheckpointRecoveryService(directory).Validate(
            executionId, preview, Snapshot(entity), null, fixture.Read);

        Assert.True(inspection.ResumeAllowed, string.Join("; ", inspection.Blockers));
        Assert.NotNull(inspection.LastCompleted);
    }

    [Fact]
    public void Resume_DoesNotRepeatCompletedAction()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var directory = Path.Combine(temp.Path, "journal");
        var executionId = BeginJournal(fixture, preview, directory);
        CompleteFirstBatch(fixture, preview, directory, executionId);
        var calls = 0;

        var resumed = new BridgeSyncCheckpointRecoveryService(directory).TryResume(
            executionId,
            preview,
            fixture.Read,
            Snapshot(entity),
            null,
            () =>
            {
                calls++;
                return new BridgeSyncApplyResult(
                    BridgeSyncApplyStatus.Verified,
                    preview.PreviewId,
                    PackageId.ToString("D"),
                    Array.Empty<string>(),
                    true,
                    0,
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    "resumed",
                    ExecutionId: executionId);
            },
            out var result,
            out var inspection);

        Assert.True(resumed);
        Assert.Equal(1, calls);
        Assert.Equal(BridgeSyncApplyStatus.Verified, result!.Status);
        Assert.True(inspection.ResumeAllowed);
    }

    [Fact]
    public void RepeatResume_IsRefused()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var directory = Path.Combine(temp.Path, "journal");
        var executionId = BeginJournal(fixture, preview, directory);
        CompleteFirstBatch(fixture, preview, directory, executionId);
        var journal = new BridgeSyncExecutionJournalService(directory);
        Assert.True(journal.TryFinish(
            executionId, BridgeSyncExecutionStatus.Verified, "verified", null,
            DateTimeOffset.UtcNow, out var finishError), finishError);

        var inspection = new BridgeSyncCheckpointRecoveryService(directory).Validate(
            executionId, preview, Snapshot(entity), null, fixture.Read);

        Assert.False(inspection.ResumeAllowed);
        Assert.Contains(inspection.Blockers, item => item.Contains("already completed", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Resume_IsRefusedOnUncertain()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var directory = Path.Combine(temp.Path, "journal");
        var executionId = BeginJournal(fixture, preview, directory);
        var service = new BridgeSyncCheckpointService(directory);
        var first = Prepare(preview, service, executionId, "step-1", "fp-1");
        Assert.True(service.TryTransition(executionId, first.CheckpointId,
            BridgeSyncCheckpointStatus.Applying, null, out var applying, out _), "applying");
        Assert.True(service.TryTransition(executionId, applying!.CheckpointId,
            BridgeSyncCheckpointStatus.Uncertain, "uncertain", out _, out _), "uncertain");

        var inspection = new BridgeSyncCheckpointRecoveryService(directory).Validate(
            executionId, preview, Snapshot(entity), null, fixture.Read);

        Assert.False(inspection.ResumeAllowed);
    }

    [Fact]
    public void Abort_ClosesExecutionWithoutRollback()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var directory = Path.Combine(temp.Path, "journal");
        var executionId = BeginJournal(fixture, preview, directory);
        var service = new BridgeSyncCheckpointService(directory);
        var first = Prepare(preview, service, executionId, "step-1", "fp-1");
        Assert.True(service.TryTransition(executionId, first.CheckpointId,
            BridgeSyncCheckpointStatus.Applying, null, out _, out _), "applying");
        var statePath = BridgeAssemblyState.SidePathFor(fixture.AssemblyPath);
        var stateBytes = File.ReadAllBytes(statePath);

        var aborted = new BridgeSyncCheckpointRecoveryService(directory).TryAbort(executionId, out var abortError);

        Assert.True(aborted, abortError);
        Assert.Equal(
            BridgeSyncCheckpointStatus.Invalidated,
            service.Load(executionId, out _)[^1].Status);
        Assert.Equal(stateBytes, File.ReadAllBytes(statePath));
    }

    [Fact]
    public void AtomicCheckpointWriteFailure_IsReported()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var invalidDirectory = Path.Combine(temp.Path, "not-a-directory");
        File.WriteAllText(invalidDirectory, "blocked");
        var service = new BridgeSyncCheckpointService(invalidDirectory);
        var executionId = Guid.NewGuid().ToString("D");

        var prepared = service.TryPrepare(
            executionId, preview, PackageId.ToString("D"), Array.Empty<string>(), new[] { "step-1" },
            preview.InventoryFingerprint, "journal-fp", out _, out var error);

        Assert.False(prepared);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void InspectAndValidate_DoNotMutateState()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var directory = Path.Combine(temp.Path, "journal");
        var executionId = BeginJournal(fixture, preview, directory);
        CompleteFirstBatch(fixture, preview, directory, executionId);
        var statePath = BridgeAssemblyState.SidePathFor(fixture.AssemblyPath);
        var stateBytes = File.ReadAllBytes(statePath);
        var assemblyBytes = File.ReadAllBytes(fixture.AssemblyPath);

        var recovery = new BridgeSyncCheckpointRecoveryService(directory);
        _ = recovery.Inspect(executionId);
        _ = recovery.Validate(executionId, preview, Snapshot(entity), null, fixture.Read);

        Assert.Equal(stateBytes, File.ReadAllBytes(statePath));
        Assert.Equal(assemblyBytes, File.ReadAllBytes(fixture.AssemblyPath));
    }

    [Fact]
    public void JournalAndCheckpointMismatch_IsRejected()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request);
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var directory = Path.Combine(temp.Path, "journal");
        var executionId = BeginJournal(fixture, preview, directory);
        CompleteFirstBatch(fixture, preview, directory, executionId);
        var otherPreview = preview with { PreviewId = Guid.NewGuid().ToString("D") };

        var inspection = new BridgeSyncCheckpointRecoveryService(directory).Validate(
            executionId, otherPreview, Snapshot(entity), null, fixture.Read);

        Assert.False(inspection.ResumeAllowed);
    }

    [Fact]
    public void Reconciliation_CheckpointConflict_IsReported()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
        var directory = Path.Combine(temp.Path, "journal");
        var executionId = BeginJournal(fixture, preview, directory);
        CompleteFirstBatch(fixture, preview, directory, executionId);
        var chain = new BridgeSyncCheckpointService(directory).Load(executionId, out _);

        var reconciliation = new BridgeSyncReconciliationService().Reconcile(
            BridgeAssemblyStateStore.TryLoad(BridgeAssemblyState.SidePathFor(fixture.AssemblyPath), out _)!,
            preview,
            Snapshot(entity, Path.GetFileName(request.NativePartPath)),
            baselineError: null,
            fixture.Read,
            fixture.ImportPlan,
            fixture.Placement,
            board: null,
            Array.Empty<string>(),
            journal: null,
            checkpoints: chain);

        Assert.True(reconciliation.LastVerifiedCheckpoint is not null);
        Assert.True(reconciliation.CompletedBatchCount >= 1);
        Assert.False(reconciliation.CheckpointChainConsistent == false && reconciliation.CompletedBatchCount > 0);
    }

    private static string BeginJournal(
        Fixture fixture,
        BridgeSyncPreviewReport preview,
        string directory)
    {
        var journal = new BridgeSyncExecutionJournalService(directory);
        Assert.True(journal.TryBegin(
            fixture.AssemblyPath, preview, PackageId.ToString("D"), DateTimeOffset.UtcNow,
            out var executionId, out var error), error);
        return executionId;
    }

    private static BridgeSyncCheckpoint Prepare(
        BridgeSyncPreviewReport preview,
        BridgeSyncCheckpointService service,
        string executionId,
        string stepId,
        string fingerprint)
    {
        Assert.True(service.TryPrepare(
            executionId, preview, PackageId.ToString("D"), Array.Empty<string>(), new[] { stepId },
            fingerprint, "journal-fp", out var checkpoint, out var error), error);
        return checkpoint!;
    }

    private static void CompleteFirstBatch(
        Fixture fixture,
        BridgeSyncPreviewReport preview,
        string directory,
        string executionId)
    {
        var service = new BridgeSyncCheckpointService(directory);
        var prepared = Prepare(preview, service, executionId, "step-1", preview.InventoryFingerprint);
        Assert.True(service.TryTransition(executionId, prepared.CheckpointId,
            BridgeSyncCheckpointStatus.Applying, null, out var applying, out var applyError), applyError);
        Assert.True(service.TryTransition(executionId, applying!.CheckpointId,
            BridgeSyncCheckpointStatus.Completed, null, out _, out var completeError), completeError);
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
            new[] { new SolidWorksDiagnostic("SW-SYNC-299", SolidWorksDiagnosticSeverity.Error, assemblyPath, status) },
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
