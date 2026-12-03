using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Placement;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class BridgeSyncDiagnosticsTests
{
    private static readonly Matrix4x4D TransformA = Matrix4x4D.CreateTranslation(10, 20, 1);
    private static readonly Matrix4x4D TransformB = Matrix4x4D.CreateTranslation(30, 40, 1);

    [Fact]
    public void Diagnose_HealthyState_ReturnsHealthyWithRecoveryAndComponentDetails()
    {
        using var temp = new TempDirectory();
        var path = WriteAssembly(temp.Path, "healthy.SLDASM");
        var entity = Entity("C1", 0, "part-a.SLDPRT", TransformA);
        var confirmed = VerifiedEntry("sync-1", null, Inventory(entity), DateTimeOffset.UtcNow);
        var state = State(path, new[] { entity }, null, new[] { confirmed }, confirmed: "sync-1");
        WriteState(path, state);
        var actual = new[]
        {
            Component(entity.OccurrenceName, entity.NativePartFileName, entity.AppliedTransform),
        };

        var report = new BridgeSyncDiagnosticsService().Diagnose(path, actual);

        Assert.Equal(BridgeSyncHealthStatus.Healthy, report.OverallStatus);
        Assert.True(report.ActualAssemblyVerified);
        Assert.True(report.RepeatSyncAllowed);
        Assert.Equal("sync-1", report.ConfirmedSyncId);
        Assert.Empty(report.BlockingReasons);
        Assert.Empty(report.Uncertainties);
        var component = Assert.Single(report.Components);
        Assert.Equal("C1", component.ComponentId);
        Assert.Equal(0, component.BodyOrdinal);
        Assert.Equal("confirmed", component.PackageState);
        Assert.Equal("verified", component.AssemblyState);
        Assert.Equal("bridge-owned", component.Ownership);
        Assert.False(component.HasChanges);
        Assert.True(component.CanUpdateSafely);
        Assert.False(report.Recovery.HasUnfinished);
        Assert.False(report.Recovery.RetryAvailable);
        Assert.False(report.Recovery.RejectAvailable);
        Assert.Contains("No earlier confirmed synchronization", report.Recovery.RollbackReason);
    }

    [Fact]
    public void Diagnose_MissingState_IsBlockedWithConcreteReason()
    {
        using var temp = new TempDirectory();
        var path = WriteAssembly(temp.Path, "missing.SLDASM");

        var report = new BridgeSyncDiagnosticsService().Diagnose(path);

        Assert.Equal(BridgeSyncHealthStatus.Blocked, report.OverallStatus);
        var blocker = Assert.Single(report.BlockingReasons);
        Assert.Equal("EMB-DIAG-001", blocker.Code);
        Assert.Contains("Bridge assembly state file is missing", blocker.Message);
        Assert.False(report.RepeatSyncAllowed);
    }

    [Fact]
    public void Diagnose_CorruptedState_IsBlockedAndNotRepaired()
    {
        using var temp = new TempDirectory();
        var path = WriteAssembly(temp.Path, "corrupt.SLDASM");
        var statePath = BridgeAssemblyState.SidePathFor(path);
        File.WriteAllText(statePath, "{ not json");
        var before = File.ReadAllText(statePath);
        var beforeWrite = File.GetLastWriteTimeUtc(statePath);

        var report = new BridgeSyncDiagnosticsService().Diagnose(path);

        Assert.Equal(BridgeSyncHealthStatus.Blocked, report.OverallStatus);
        Assert.Contains(report.BlockingReasons, item => item.Code == "EMB-DIAG-002");
        Assert.Equal(before, File.ReadAllText(statePath));
        Assert.Equal(beforeWrite, File.GetLastWriteTimeUtc(statePath));
    }

    [Fact]
    public void Diagnose_UnknownSchema_IsBlocked()
    {
        using var temp = new TempDirectory();
        var path = WriteAssembly(temp.Path, "schema.SLDASM");
        File.WriteAllText(BridgeAssemblyState.SidePathFor(path), """
            {
              "schema": "ecad-mcad-bridge-assembly-state",
              "schemaVersion": "9.9.9",
              "assemblyFileName": "schema.SLDASM",
              "entities": []
            }
            """);

        var report = new BridgeSyncDiagnosticsService().Diagnose(path);

        Assert.Equal(BridgeSyncHealthStatus.Blocked, report.OverallStatus);
        Assert.Contains(report.BlockingReasons, item =>
            item.Code == "EMB-DIAG-003" &&
            item.Message.Contains("schema or version is unsupported", StringComparison.Ordinal));
    }

    [Fact]
    public void Diagnose_UnfinishedOperation_ReportsRecoveryAvailability()
    {
        using var temp = new TempDirectory();
        var path = WriteAssembly(temp.Path, "unfinished.SLDASM");
        var entity = Entity("C1", 0, "part-a.SLDPRT", TransformA);
        var confirmed = VerifiedEntry("sync-1", null, Inventory(entity), DateTimeOffset.UtcNow.AddMinutes(-2));
        var unfinished = BridgeSyncHistory.Create(null, "sync-1", Inventory(entity), Array.Empty<BridgeSyncChange>(), DateTimeOffset.UtcNow) with
        {
            SyncId = "sync-2",
            Status = BridgeSyncStatus.Planned,
            ResultStatus = "planned",
        };
        var state = State(path, new[] { entity }, null, new[] { confirmed, unfinished }, active: "sync-2", confirmed: "sync-1");
        WriteState(path, state);

        var report = new BridgeSyncDiagnosticsService().Diagnose(path);

        Assert.Equal(BridgeSyncHealthStatus.Blocked, report.OverallStatus);
        Assert.True(report.History.HasUnfinished);
        Assert.True(report.Recovery.HasUnfinished);
        Assert.True(report.Recovery.RetryAvailable);
        Assert.True(report.Recovery.RejectAvailable);
        Assert.False(report.Recovery.RollbackAvailable);
        Assert.Contains("retried or rejected first", report.Recovery.RollbackReason);
        Assert.Contains(report.BlockingReasons, item => item.Code == "EMB-DIAG-006");
    }

    [Fact]
    public void Diagnose_IdentityConflict_IsBlocked()
    {
        using var temp = new TempDirectory();
        var path = WriteAssembly(temp.Path, "conflict.SLDASM");
        var entity = Entity("C1", 0, "part-a.SLDPRT", TransformA);
        var conflict = Entity("C1", 0, "part-b.SLDPRT", TransformB, occurrenceName: entity.OccurrenceName);
        var confirmed = VerifiedEntry("sync-1", null, Inventory(entity), DateTimeOffset.UtcNow);
        var state = State(path, new[] { entity, conflict }, null, new[] { confirmed }, confirmed: "sync-1");
        WriteState(path, state);

        var report = new BridgeSyncDiagnosticsService().Diagnose(path);

        Assert.Equal(BridgeSyncHealthStatus.Blocked, report.OverallStatus);
        Assert.Contains(report.BlockingReasons, item =>
            item.Code == "EMB-DIAG-008" &&
            item.Message.Contains("duplicate component/body key", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Diagnose_StaleOccurrence_IsWarningWhenActualMatches()
    {
        using var temp = new TempDirectory();
        var path = WriteAssembly(temp.Path, "stale.SLDASM");
        var stale = Entity("C1", 0, "part-a.SLDPRT", TransformA, BridgeAssemblyEntityStatus.Stale);
        var confirmed = VerifiedEntry("sync-1", null, new BridgeSyncInventory(Array.Empty<BridgeAssemblyEntity>(), null), DateTimeOffset.UtcNow);
        var state = State(path, new[] { stale }, null, new[] { confirmed }, confirmed: "sync-1");
        WriteState(path, state);
        var actual = new[] { Component(stale.OccurrenceName, stale.NativePartFileName, stale.AppliedTransform) };

        var report = new BridgeSyncDiagnosticsService().Diagnose(path, actual);

        Assert.Equal(BridgeSyncHealthStatus.Warning, report.OverallStatus);
        Assert.Contains(report.Warnings, item =>
            item.Code == "EMB-DIAG-010" &&
            item.Message.Contains("stale bridge-owned occurrence is still present", StringComparison.Ordinal));
        Assert.True(report.ActualAssemblyVerified);
    }

    [Fact]
    public void Diagnose_InconsistentInventory_IsBlocked()
    {
        using var temp = new TempDirectory();
        var path = WriteAssembly(temp.Path, "inconsistent.SLDASM");
        var confirmedEntity = Entity("C1", 0, "part-a.SLDPRT", TransformA);
        var currentEntity = Entity("C1", 0, "part-b.SLDPRT", TransformB);
        var confirmed = VerifiedEntry("sync-1", null, Inventory(confirmedEntity), DateTimeOffset.UtcNow);
        var state = State(path, new[] { currentEntity }, null, new[] { confirmed }, confirmed: "sync-1");
        WriteState(path, state);

        var report = new BridgeSyncDiagnosticsService().Diagnose(path);

        Assert.Equal(BridgeSyncHealthStatus.Blocked, report.OverallStatus);
        Assert.Contains(report.BlockingReasons, item =>
            item.Code == "EMB-DIAG-007" &&
            item.Message.Contains("differs from the confirmed inventory", StringComparison.Ordinal));
    }

    [Fact]
    public void Diagnose_UnavailableBaseline_IsUncertain()
    {
        using var temp = new TempDirectory();
        var path = WriteAssembly(temp.Path, "baseline.SLDASM");
        var entity = Entity("C1", 0, "part-a.SLDPRT", TransformA);
        var confirmed = VerifiedEntry("sync-1", null, Inventory(entity), DateTimeOffset.UtcNow);
        WriteState(path, State(path, new[] { entity }, null, new[] { confirmed }, confirmed: "sync-1"));

        var report = new BridgeSyncDiagnosticsService().Diagnose(
            path,
            actualComponents: null,
            baselineError: "The open-document baseline is Unavailable; actual assembly ownership could not be confirmed.");

        Assert.Equal(BridgeSyncHealthStatus.Uncertain, report.OverallStatus);
        Assert.False(report.ActualAssemblyVerified);
        Assert.False(report.RepeatSyncAllowed);
        Assert.Contains(report.Uncertainties, item =>
            item.Code == "EMB-DIAG-012" &&
            item.Message.Contains("Uncertain", StringComparison.OrdinalIgnoreCase) == false);
        Assert.Contains(report.Uncertainties, item => item.Message.Contains("baseline is Unavailable", StringComparison.Ordinal));
    }

    [Fact]
    public void Diagnose_DoesNotMutateStateFile()
    {
        using var temp = new TempDirectory();
        var path = WriteAssembly(temp.Path, "readonly.SLDASM");
        var entity = Entity("C1", 0, "part-a.SLDPRT", TransformA);
        var confirmed = VerifiedEntry("sync-1", null, Inventory(entity), DateTimeOffset.UtcNow);
        var state = State(path, new[] { entity }, null, new[] { confirmed }, confirmed: "sync-1");
        WriteState(path, state);
        var statePath = BridgeAssemblyState.SidePathFor(path);
        var beforeBytes = File.ReadAllBytes(statePath);
        var beforeWrite = File.GetLastWriteTimeUtc(statePath);

        _ = new BridgeSyncDiagnosticsService().Diagnose(path);

        Assert.Equal(beforeBytes, File.ReadAllBytes(statePath));
        Assert.Equal(beforeWrite, File.GetLastWriteTimeUtc(statePath));
    }

    [Fact]
    public void Diagnose_NameChangedAfterReopen_GetIdPreserved_IsRepeatAllowed()
    {
        using var temp = new TempDirectory();
        var path = WriteAssembly(temp.Path, "getid.SLDASM");
        var entity = Entity("C1", 0, "part-a.SLDPRT", TransformA, occurrenceName: "legacy-name-1");
        var confirmed = VerifiedEntry("sync-1", null, Inventory(entity), DateTimeOffset.UtcNow);
        var identity = Identity(101, "C1", 0, "part-a.SLDPRT", "legacy-name-1");
        WriteState(path, StateWithIdentities(path, new[] { entity }, null, new[] { confirmed },
            new[] { identity }, confirmed: "sync-1"));
        var actual = new[] { Component("renamed-after-reopen", "part-a.SLDPRT", TransformA, 101) };

        var report = new BridgeSyncDiagnosticsService().Diagnose(path, actual);

        Assert.Equal(BridgeSyncHealthStatus.Warning, report.OverallStatus);
        Assert.True(report.ActualAssemblyVerified);
        Assert.True(report.RepeatSyncAllowed);
        Assert.Empty(report.BlockingReasons);
        var component = Assert.Single(report.Components);
        Assert.Equal("bridge-owned", component.Ownership);
        Assert.Equal("verified", component.AssemblyState);
        Assert.Contains(report.Warnings, item =>
            item.Code == "EMB-DIAG-010" &&
            item.Message.Contains("GetID-based", StringComparison.Ordinal));
    }

    [Fact]
    public void Diagnose_MissingGetId_IsBlocked()
    {
        using var temp = new TempDirectory();
        var path = WriteAssembly(temp.Path, "missing-id.SLDASM");
        var entity = Entity("C1", 0, "part-a.SLDPRT", TransformA, occurrenceName: "legacy-name-1");
        var confirmed = VerifiedEntry("sync-1", null, Inventory(entity), DateTimeOffset.UtcNow);
        var identity = Identity(101, "C1", 0, "part-a.SLDPRT", "legacy-name-1");
        WriteState(path, StateWithIdentities(path, new[] { entity }, null, new[] { confirmed },
            new[] { identity }, confirmed: "sync-1"));
        var actual = new[] { Component(entity.OccurrenceName, entity.NativePartFileName, TransformA, 0) };

        var report = new BridgeSyncDiagnosticsService().Diagnose(path, actual);

        Assert.Equal(BridgeSyncHealthStatus.Blocked, report.OverallStatus);
        Assert.Contains(report.BlockingReasons, item =>
            item.Code == "EMB-DIAG-013" &&
            item.Message.Contains("no SOLIDWORKS component ID", StringComparison.Ordinal));
    }

    [Fact]
    public void Diagnose_DuplicateGetId_IsBlocked()
    {
        using var temp = new TempDirectory();
        var path = WriteAssembly(temp.Path, "duplicate-id.SLDASM");
        var first = Entity("C1", 0, "part-a.SLDPRT", TransformA, occurrenceName: "name-a");
        var second = Entity("C2", 0, "part-b.SLDPRT", TransformB, occurrenceName: "name-b");
        var confirmed = VerifiedEntry("sync-1", null, new BridgeSyncInventory(new[] { first, second }, null), DateTimeOffset.UtcNow);
        WriteState(path, StateWithIdentities(path, new[] { first, second }, null, new[] { confirmed },
            new[]
            {
                Identity(101, "C1", 0, "part-a.SLDPRT", "name-a"),
                Identity(101, "C2", 0, "part-b.SLDPRT", "name-b"),
            }, confirmed: "sync-1"));
        var actual = new[]
        {
            Component("name-a", "part-a.SLDPRT", TransformA, 101),
            Component("name-b", "part-b.SLDPRT", TransformB, 101),
        };

        var report = new BridgeSyncDiagnosticsService().Diagnose(path, actual);

        Assert.Equal(BridgeSyncHealthStatus.Blocked, report.OverallStatus);
        Assert.Contains(report.BlockingReasons, item =>
            item.Code == "EMB-DIAG-002" &&
            item.Message.Contains("component ID is duplicated", StringComparison.Ordinal));
    }

    [Fact]
    public void Diagnose_MissingBridgeOccurrenceId_IsBlocked()
    {
        using var temp = new TempDirectory();
        var path = WriteAssembly(temp.Path, "missing-occurrence.SLDASM");
        var entity = Entity("C1", 0, "part-a.SLDPRT", TransformA, occurrenceName: "name-a");
        var confirmed = VerifiedEntry("sync-1", null, Inventory(entity), DateTimeOffset.UtcNow);
        WriteState(path, StateWithIdentities(path, new[] { entity }, null, new[] { confirmed },
            new[] { Identity(101, "C1", 0, "part-a.SLDPRT", string.Empty) }, confirmed: "sync-1"));
        var actual = new[] { Component("name-a", "part-a.SLDPRT", TransformA, 101) };

        var report = new BridgeSyncDiagnosticsService().Diagnose(path, actual);

        Assert.Equal(BridgeSyncHealthStatus.Blocked, report.OverallStatus);
        Assert.Contains(report.BlockingReasons, item =>
            item.Code == "EMB-DIAG-002" &&
            item.Message.Contains("invalid occurrence identity", StringComparison.Ordinal));
    }

    [Fact]
    public void Diagnose_DuplicateBridgeOccurrenceId_IsBlocked()
    {
        using var temp = new TempDirectory();
        var path = WriteAssembly(temp.Path, "duplicate-occurrence.SLDASM");
        var first = Entity("C1", 0, "part-a.SLDPRT", TransformA, occurrenceName: "same-name");
        var second = Entity("C2", 0, "part-b.SLDPRT", TransformB, occurrenceName: "same-name");
        var confirmed = VerifiedEntry("sync-1", null, new BridgeSyncInventory(new[] { first, second }, null), DateTimeOffset.UtcNow);
        WriteState(path, StateWithIdentities(path, new[] { first, second }, null, new[] { confirmed },
            new[]
            {
                Identity(101, "C1", 0, "part-a.SLDPRT", "same-name"),
                Identity(102, "C2", 0, "part-b.SLDPRT", "same-name"),
            }, confirmed: "sync-1"));
        var actual = new[]
        {
            Component("same-name", "part-a.SLDPRT", TransformA, 101),
            Component("same-name", "part-b.SLDPRT", TransformB, 102),
        };

        var report = new BridgeSyncDiagnosticsService().Diagnose(path, actual);

        Assert.Equal(BridgeSyncHealthStatus.Blocked, report.OverallStatus);
        Assert.Contains(report.BlockingReasons, item =>
            item.Code == "EMB-DIAG-002" &&
            item.Message.Contains("Bridge occurrence ID is duplicated", StringComparison.Ordinal));
    }

    [Fact]
    public void Diagnose_UnknownGetId_IsBlocked()
    {
        using var temp = new TempDirectory();
        var path = WriteAssembly(temp.Path, "unknown-id.SLDASM");
        var entity = Entity("C1", 0, "part-a.SLDPRT", TransformA, occurrenceName: "name-a");
        var confirmed = VerifiedEntry("sync-1", null, Inventory(entity), DateTimeOffset.UtcNow);
        WriteState(path, StateWithIdentities(path, new[] { entity }, null, new[] { confirmed },
            new[] { Identity(101, "C1", 0, "part-a.SLDPRT", "name-a") }, confirmed: "sync-1"));
        var actual = new[] { Component("name-a", "part-a.SLDPRT", TransformA, 999) };

        var report = new BridgeSyncDiagnosticsService().Diagnose(path, actual);

        Assert.Equal(BridgeSyncHealthStatus.Blocked, report.OverallStatus);
        Assert.Contains(report.BlockingReasons, item =>
            item.Code == "EMB-DIAG-013" &&
            item.Message.Contains("not recorded", StringComparison.Ordinal));
    }

    [Fact]
    public void Diagnose_GeometryMismatch_IsBlocked()
    {
        using var temp = new TempDirectory();
        var path = WriteAssembly(temp.Path, "geometry.SLDASM");
        var entity = Entity("C1", 0, "part-a.SLDPRT", TransformA, occurrenceName: "name-a");
        var confirmed = VerifiedEntry("sync-1", null, Inventory(entity), DateTimeOffset.UtcNow);
        WriteState(path, StateWithIdentities(path, new[] { entity }, null, new[] { confirmed },
            new[] { Identity(101, "C1", 0, "part-a.SLDPRT", "name-a") }, confirmed: "sync-1"));
        var actual = new[] { Component("name-a", "part-b.SLDPRT", TransformA, 101) };

        var report = new BridgeSyncDiagnosticsService().Diagnose(path, actual);

        Assert.Equal(BridgeSyncHealthStatus.Blocked, report.OverallStatus);
        Assert.Contains(report.BlockingReasons, item =>
            item.Code == "EMB-DIAG-009" &&
            item.Message.Contains("references a different part", StringComparison.Ordinal));
    }

    [Fact]
    public void Diagnose_CompositionMismatch_IsBlocked()
    {
        using var temp = new TempDirectory();
        var path = WriteAssembly(temp.Path, "composition.SLDASM");
        var first = Entity("C1", 0, "part-a.SLDPRT", TransformA, occurrenceName: "name-a");
        var second = Entity("C2", 0, "part-b.SLDPRT", TransformB, occurrenceName: "name-b");
        var confirmed = VerifiedEntry("sync-1", null, new BridgeSyncInventory(new[] { first, second }, null), DateTimeOffset.UtcNow);
        WriteState(path, StateWithIdentities(path, new[] { first, second }, null, new[] { confirmed },
            new[]
            {
                Identity(101, "C1", 0, "part-a.SLDPRT", "name-a"),
                Identity(102, "C2", 0, "part-b.SLDPRT", "name-b"),
            }, confirmed: "sync-1"));
        var actual = new[] { Component("name-a", "part-a.SLDPRT", TransformA, 101) };

        var report = new BridgeSyncDiagnosticsService().Diagnose(path, actual);

        Assert.Equal(BridgeSyncHealthStatus.Blocked, report.OverallStatus);
        Assert.Contains(report.BlockingReasons, item =>
            item.Code is "EMB-DIAG-009" or "EMB-DIAG-013");
    }

    private static SolidWorksAssemblyComponentSnapshot Component(
        string name, string part, Matrix4x4D transform, int id = 0, bool fixedFlag = false, bool suppressed = false) =>
        new(name, part, transform, fixedFlag, suppressed, id);

    private static BridgeOccurrenceIdentity Identity(
        int id, string componentId, int bodyOrdinal, string part, string occurrenceId, string syncId = "sync-1") =>
        new(id, occurrenceId, componentId, bodyOrdinal, syncId, part);

    private static BridgeAssemblyState StateWithIdentities(
        string assemblyPath,
        IReadOnlyList<BridgeAssemblyEntity> entities,
        BridgeAssemblyBoardEntity? board,
        IReadOnlyList<BridgeSyncHistoryEntry> history,
        IReadOnlyList<BridgeOccurrenceIdentity> identities,
        string? active = null,
        string? confirmed = null) =>
        new(
            BridgeAssemblyState.SchemaName,
            BridgeAssemblyState.SchemaVersionValue,
            Path.GetFileName(assemblyPath),
            entities,
            board)
        {
            History = history,
            ActiveSyncId = active,
            ConfirmedSyncId = confirmed,
            Identities = identities,
        };

    private static BridgeAssemblyEntity Entity(
        string componentId,
        int bodyOrdinal,
        string part,
        Matrix4x4D transform,
        BridgeAssemblyEntityStatus status = BridgeAssemblyEntityStatus.Active,
        string? occurrenceName = null) =>
        new(
            componentId,
            bodyOrdinal,
            "R" + bodyOrdinal.ToString(System.Globalization.CultureInfo.InvariantCulture),
            occurrenceName ?? SolidWorksAssemblySyncPlanner.BuildOccurrenceName(componentId, bodyOrdinal),
            part,
            transform,
            status);

    private static BridgeSyncInventory Inventory(params BridgeAssemblyEntity[] entities) =>
        new(entities, null);

    private static BridgeSyncHistoryEntry VerifiedEntry(
        string syncId,
        string? previous,
        BridgeSyncInventory after,
        DateTimeOffset timestamp) =>
        BridgeSyncHistory.Create(null, previous, new BridgeSyncInventory(Array.Empty<BridgeAssemblyEntity>(), null),
            Array.Empty<BridgeSyncChange>(), timestamp) with
        {
            SyncId = syncId,
            Status = BridgeSyncStatus.Verified,
            ResultStatus = "ok",
            Verified = true,
            After = after,
        };

    private static BridgeAssemblyState State(
        string assemblyPath,
        IReadOnlyList<BridgeAssemblyEntity> entities,
        BridgeAssemblyBoardEntity? board,
        IReadOnlyList<BridgeSyncHistoryEntry> history,
        string? active = null,
        string? confirmed = null) =>
        new(
            BridgeAssemblyState.SchemaName,
            BridgeAssemblyState.SchemaVersionValue,
            Path.GetFileName(assemblyPath),
            entities,
            board)
        {
            History = history,
            ActiveSyncId = active,
            ConfirmedSyncId = confirmed,
        };

    private static string WriteAssembly(string directory, string name)
    {
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, "SLDASM");
        return path;
    }

    private static void WriteState(string assemblyPath, BridgeAssemblyState state) =>
        BridgeAssemblyStateStore.Write(BridgeAssemblyState.SidePathFor(assemblyPath), state);

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "EcadMcadBridge-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Path))
                    Directory.Delete(Path, recursive: true);
            }
            catch
            {
                // Best-effort cleanup for Windows file locks in test runs.
            }
        }
    }
}
