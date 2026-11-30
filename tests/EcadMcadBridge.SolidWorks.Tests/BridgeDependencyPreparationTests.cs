using System.Threading;
using EcadMcadBridge.Core.Model;
using EcadMcadBridge.Core.Packaging;
using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Interop;
using EcadMcadBridge.SolidWorks.Placement;
using Xunit;

namespace EcadMcadBridge.SolidWorks.Tests;

public sealed class BridgeDependencyPreparationTests
{
    private static readonly Guid PackageId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

    [Fact]
    public void Graph_BuildsRequiredNodesAndEdges()
    {
        var decision = Decision("component-1\u001f0", new string('a', 64));
        var graph = BridgeSyncDependencyGraphBuilder.Build(Plan(decision), "preview", "package");

        Assert.Contains(graph.Nodes, item => item.Type == BridgeDependencyNodeType.Occurrence);
        Assert.Contains(graph.Nodes, item => item.Type == BridgeDependencyNodeType.GeometryArtifact);
        Assert.Contains(graph.Nodes, item => item.Type == BridgeDependencyNodeType.PreparationTask);
        Assert.Contains(graph.Nodes, item => item.Type == BridgeDependencyNodeType.CadMutation);
        Assert.Contains(graph.Nodes, item => item.Type == BridgeDependencyNodeType.VerificationTask);
        Assert.Contains(graph.Edges, item => item.Type == BridgeDependencyEdgeType.RequiresGeometry);
        Assert.Contains(graph.Edges, item => item.Type == BridgeDependencyEdgeType.RequiresPreparation);
        Assert.Contains(graph.Edges, item => item.Type == BridgeDependencyEdgeType.RequiresVerification);
        Assert.True(graph.CanExecute, string.Join("; ", graph.Blockers));
    }

    [Fact]
    public void Graph_IsDeterministic()
    {
        var first = BridgeSyncDependencyGraphBuilder.Build(
            Plan(Decision("component-1\u001f0", new string('a', 64))), "preview", "package");
        var second = BridgeSyncDependencyGraphBuilder.Build(
            Plan(Decision("component-1\u001f0", new string('a', 64))), "preview", "package");

        Assert.Equal(first.GraphFingerprint, second.GraphFingerprint);
        Assert.Equal(
            first.Nodes.Select(item => item.NodeId),
            second.Nodes.Select(item => item.NodeId));
    }

    [Fact]
    public void Graph_TopologicalOrderRespectsEdges()
    {
        var graph = BridgeSyncDependencyGraphBuilder.Build(
            Plan(
                Decision("component-1\u001f0", new string('a', 64)),
                Decision("component-2\u001f0", new string('b', 64))),
            "preview",
            "package");

        Assert.True(BridgeSyncDependencyGraphBuilder.TryTopologicalSort(graph.Nodes, graph.Edges, out var order));
        var index = order
            .Select((id, position) => (id, position))
            .ToDictionary(item => item.id, item => item.position, StringComparer.Ordinal);
        foreach (var edge in graph.Edges.Where(item => item.Type != BridgeDependencyEdgeType.SharesArtifact))
        {
            Assert.True(index[edge.FromNodeId] < index[edge.ToNodeId],
                "Edge " + edge.FromNodeId + " -> " + edge.ToNodeId + " is out of order.");
        }
    }

    [Fact]
    public void Graph_DetectsCycle()
    {
        var nodes = new[]
        {
            Node("a"),
            Node("b"),
        };
        var edges = new[]
        {
            new BridgeDependencyEdge("a", "b", BridgeDependencyEdgeType.DependsOn),
            new BridgeDependencyEdge("b", "a", BridgeDependencyEdgeType.DependsOn),
        };

        Assert.False(BridgeSyncDependencyGraphBuilder.TryTopologicalSort(nodes, edges, out _));
    }

    [Fact]
    public void Graph_IndependentGroups()
    {
        var graph = BridgeSyncDependencyGraphBuilder.Build(
            Plan(
                Decision("component-1\u001f0", new string('a', 64)),
                Decision("component-2\u001f0", new string('b', 64))),
            "preview",
            "package");

        var group = Assert.Single(graph.IndependentGroups);
        Assert.Equal(2, group.Count);
    }

    [Fact]
    public void Graph_CriticalPath()
    {
        var graph = BridgeSyncDependencyGraphBuilder.Build(
            Plan(Decision("component-1\u001f0", new string('a', 64))),
            "preview",
            "package");

        Assert.True(graph.CriticalPath.Count >= 4);
        Assert.Contains(graph.CriticalPath, item => item.StartsWith("occ:", StringComparison.Ordinal));
    }

    [Fact]
    public void Graph_SharedArtifactIsPreparedOnce()
    {
        var shared = new string('c', 64);
        var graph = BridgeSyncDependencyGraphBuilder.Build(
            Plan(
                Decision("component-1\u001f0", shared),
                Decision("component-2\u001f0", shared)),
            "preview",
            "package");

        Assert.Equal(1, graph.UniqueArtifactCount);
        Assert.Single(graph.PreparationTasks);
        Assert.Contains(graph.Edges, item => item.Type == BridgeDependencyEdgeType.SharesArtifact);
    }

    [Fact]
    public void Graph_NoOpIsExcludedFromPreparationAndMutation()
    {
        var graph = BridgeSyncDependencyGraphBuilder.Build(
            Plan(Decision("component-1\u001f0", new string('a', 64), mutate: false)),
            "preview",
            "package");

        Assert.Empty(graph.PreparationTasks);
        Assert.DoesNotContain(graph.Nodes, item => item.Type == BridgeDependencyNodeType.CadMutation);
        Assert.True(graph.CanExecute);
    }

    [Fact]
    public void Scheduler_DeduplicatesSharedArtifacts()
    {
        var artifact = new string('d', 64);
        var tasks = new[]
        {
            TaskFor(artifact, "task-a"),
            TaskFor(artifact, "task-b"),
        };
        var scheduler = new BridgeGeometryPreparationScheduler(2);
        var run = scheduler.Run(tasks);

        Assert.Equal(1, run.UniqueTaskCount);
        Assert.Equal(1, run.DeduplicatedCount);
        Assert.All(run.Results, item => Assert.Equal(BridgePreparationStatus.Prepared, item.Status));
    }

    [Fact]
    public void Scheduler_RunsIndependentTasksInParallelWithinLimit()
    {
        var active = 0;
        var started = 0;
        var maxObserved = 0;
        var gate = new ManualResetEventSlim(false);
        var tasks = Enumerable.Range(0, 4)
            .Select(index => TaskFor(((char)('a' + index)).ToString().PadRight(64, 'x'), "task-" + index))
            .ToArray();
        var scheduler = new BridgeGeometryPreparationScheduler(
            maxDegreeOfParallelism: 2,
            executor: (task, _) =>
            {
                var current = Interlocked.Increment(ref active);
                var total = Interlocked.Increment(ref started);
                UpdateMax(ref maxObserved, current);
                if (total >= 2)
                    gate.Set();
                gate.Wait(TimeSpan.FromSeconds(5));
                Thread.Sleep(10);
                Interlocked.Decrement(ref active);
                return Prepared(task);
            });

        var run = scheduler.Run(tasks);

        Assert.All(run.Results, item => Assert.Equal(BridgePreparationStatus.Prepared, item.Status));
        Assert.True(maxObserved >= 2, "Expected at least two concurrent preparation tasks.");
        Assert.True(maxObserved <= 2, "MaxDegreeOfParallelism was exceeded.");
        Assert.Equal(2, run.MaxDegreeOfParallelism);
    }

    [Fact]
    public void Scheduler_Cancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var scheduler = new BridgeGeometryPreparationScheduler(
            2,
            (task, _) =>
            {
                Thread.Sleep(5);
                return Prepared(task);
            });

        var run = scheduler.Run(new[] { TaskFor(new string('e', 64), "task-e") }, cancellation.Token);

        Assert.Contains(run.Results, item => item.Status == BridgePreparationStatus.Cancelled);
    }

    [Fact]
    public void Scheduler_Timeout()
    {
        var scheduler = new BridgeGeometryPreparationScheduler(
            1,
            (task, _) =>
            {
                Thread.Sleep(300);
                return Prepared(task);
            },
            taskTimeout: TimeSpan.FromMilliseconds(30));

        var run = scheduler.Run(new[] { TaskFor(new string('f', 64), "task-f") });

        var result = Assert.Single(run.Results);
        Assert.Equal(BridgePreparationStatus.Uncertain, result.Status);
        Assert.Equal("timeout", result.Diagnostic);
    }

    [Fact]
    public void Scheduler_RetriesIdempotentTask()
    {
        var attempts = 0;
        var scheduler = new BridgeGeometryPreparationScheduler(
            1,
            (task, _) =>
            {
                if (Interlocked.Increment(ref attempts) < 2)
                    throw new InvalidOperationException("transient");
                return Prepared(task);
            },
            retryCount: 1);

        var run = scheduler.Run(new[] { TaskFor(new string('g', 64), "task-g") });

        Assert.Equal(2, attempts);
        Assert.Equal(1, run.RetriedTasks);
        Assert.All(run.Results, item => Assert.Equal(BridgePreparationStatus.Prepared, item.Status));
    }

    [Fact]
    public void Scheduler_DoesNotRetryNonIdempotentTask()
    {
        var attempts = 0;
        var scheduler = new BridgeGeometryPreparationScheduler(
            1,
            (task, _) =>
            {
                Interlocked.Increment(ref attempts);
                throw new InvalidOperationException("permanent");
            },
            retryCount: 3);

        var run = scheduler.Run(new[] { TaskFor(new string('h', 64), "task-h", idempotent: false) });

        Assert.Equal(1, attempts);
        var result = Assert.Single(run.Results);
        Assert.Equal(BridgePreparationStatus.Failed, result.Status);
    }

    [Fact]
    public void Scheduler_PartialFailureKeepsIndependentResults()
    {
        var scheduler = new BridgeGeometryPreparationScheduler(
            2,
            (task, _) =>
            {
                if (task.ArtifactFingerprint.StartsWith("bad", StringComparison.Ordinal))
                    throw new InvalidOperationException("failed");
                return Prepared(task);
            });

        var run = scheduler.Run(new[]
        {
            TaskFor("bad" + new string('1', 61), "task-bad", idempotent: false),
            TaskFor(new string('2', 64), "task-good"),
        });

        Assert.Contains(run.Results, item => item.Status == BridgePreparationStatus.Failed);
        Assert.Contains(run.Results, item => item.Status == BridgePreparationStatus.Prepared);
        Assert.False(run.AllPrepared);
    }

    [Fact]
    public void PreparedArtifact_CorruptIsRejected()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var directory = Path.Combine(temp.Path, "prepared");
        Directory.CreateDirectory(directory);
        var id = BridgePreparedGeometryArtifactStore.IdFor(new string('a', 64));
        File.WriteAllText(Path.Combine(directory, id + ".json"), "{ not json");
        var store = new BridgePreparedGeometryArtifactStore(directory);

        Assert.False(store.TryGet(id, out _, out var error));
        Assert.Contains("corrupt", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PreparedArtifact_SourceFingerprintChangeIsNotReusable()
    {
        var task = TaskFor(new string('a', 64), "task-a");
        var artifact = Prepared(task) with { SourceArtifactFingerprint = new string('b', 64) };

        Assert.False(BridgePreparedGeometryArtifactStore.IsReusable(artifact, task));
        Assert.True(BridgePreparedGeometryArtifactStore.IsReusable(Prepared(task), task));
    }

    [Fact]
    public void PreparedArtifact_PreparationVersionChangeIsNotReusable()
    {
        var task = TaskFor(new string('a', 64), "task-a");
        var artifact = Prepared(task) with { PreparationVersion = "2.0.0" };

        Assert.False(BridgePreparedGeometryArtifactStore.IsReusable(artifact, task));
    }

    [Fact]
    public void Registry_ReferenceCountingAndCleanup()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var registry = new BridgeGeometryArtifactRegistry(Path.Combine(temp.Path, "registry"));
        var sha = new string('a', 64);
        var entry = new BridgeGeometryRegistryEntry(
            sha, PackageId.ToString("D"), "geometry", "StepAp214", 10, "SdkExport",
            BridgeGeometryArtifactRegistry.SchemaVersionValue, 0, Array.Empty<string>(), string.Empty);
        Assert.True(registry.TryRegister(entry, out var registerError), registerError);
        Assert.True(registry.TryAddConsumer(sha, "component-1", out var one, out var error1), error1);
        Assert.True(registry.TryAddConsumer(sha, "component-2", out var two, out var error2), error2);
        Assert.Equal(2, two!.ConsumerCount);
        Assert.True(registry.TryReleaseConsumer(sha, "component-1", out var three, out var error3), error3);
        Assert.Equal(1, three!.ConsumerCount);
        Assert.True(registry.TryReleaseConsumer(sha, "component-2", out var zero, out var error4), error4);
        Assert.Equal(0, zero!.ConsumerCount);
        Assert.True(registry.CleanupUnused(out var removed, out var cleanupError), cleanupError);
        Assert.Equal(1, removed);
    }

    [Fact]
    public void Apply_IsBlockedWhenPreparationIncomplete()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));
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
            solidWorks: null,
            board: null,
            executor: (_, _, _, _, _, _) =>
            {
                executorCalls++;
                return Success(fixture.AssemblyPath);
            },
            journalDirectory: Path.Combine(temp.Path, "journal"),
            preparationScheduler: new BridgeGeometryPreparationScheduler(
                1,
                (_, _) => throw new InvalidOperationException("preparation failed")));

        Assert.Equal(BridgeSyncApplyStatus.Rejected, result.Status);
        Assert.Equal("PreparationIncomplete", result.RejectionCode);
        Assert.Equal(0, executorCalls);
    }

    [Fact]
    public void Apply_SucceedsWhenPreparationCompletes()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });
        var preview = Preview(fixture, Snapshot(entity));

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
            executor: (target, _, _, _, _, previewId) =>
            {
                MarkApplied(target, previewId!);
                return Success(target);
            },
            journalDirectory: Path.Combine(temp.Path, "journal"));

        Assert.Equal(BridgeSyncApplyStatus.Verified, result.Status);
    }

    [Fact]
    public void IncrementalPlan_PopulatesArtifactFingerprint()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });

        var plan = PlanFor(fixture, Snapshot(entity));

        var decision = Assert.Single(plan.Decisions);
        Assert.False(string.IsNullOrWhiteSpace(decision.ArtifactFingerprint));
        Assert.Equal(64, decision.ArtifactFingerprint.Length);
    }

    [Fact]
    public void GraphBuild_DoesNotMutateState()
    {
        using var temp = new PlanTestFixture.TempDirectory();
        var fixture = Setup(temp.Path, componentCount: 1);
        var request = Assert.Single(fixture.Placement.Requests);
        var entity = Entity(request, "old-part.SLDPRT");
        WriteState(fixture.AssemblyPath, new[] { entity });
        var statePath = BridgeAssemblyState.SidePathFor(fixture.AssemblyPath);
        var before = File.ReadAllBytes(statePath);
        var plan = PlanFor(fixture, Snapshot(entity));

        _ = BridgeSyncDependencyGraphBuilder.Build(plan, "preview", "package");

        Assert.Equal(before, File.ReadAllBytes(statePath));
    }

    private static void UpdateMax(ref int target, int value)
    {
        while (true)
        {
            var current = Volatile.Read(ref target);
            if (value <= current)
                return;
            if (Interlocked.CompareExchange(ref target, value, current) == current)
                return;
        }
    }

    private static BridgeIncrementalPlan Plan(params BridgeIncrementalDecision[] decisions) =>
        Plan("plan-fingerprint", decisions);

    private static BridgeIncrementalPlan Plan(string planFingerprint, params BridgeIncrementalDecision[] decisions) =>
        new(
            decisions,
            decisions.Length,
            decisions.Count(item => item.Classification == BridgeIncrementalClassification.Unchanged),
            decisions.Count(item => item.Classification == BridgeIncrementalClassification.Added),
            decisions.Count(item => item.Classification == BridgeIncrementalClassification.Removed),
            decisions.Count(item => item.Classification == BridgeIncrementalClassification.GeometryChanged),
            decisions.Count(item => item.Classification == BridgeIncrementalClassification.PlacementChanged),
            decisions.Count(item => item.Classification == BridgeIncrementalClassification.IdentityUnresolved),
            decisions.Count(item => item.Classification == BridgeIncrementalClassification.Conflict),
            decisions.Count(item => item.MutatesAssembly),
            decisions.Count(item => item.Action == BridgeIncrementalAction.NoOp),
            planFingerprint,
            "geometry",
            "placement",
            true);

    private static BridgeIncrementalDecision Decision(string key, string artifact, bool mutate = true) =>
        new(
            key,
            "component-1",
            0,
            "BRIDGE-" + key[..Math.Min(6, key.Length)],
            mutate ? BridgeIncrementalClassification.GeometryChanged : BridgeIncrementalClassification.Unchanged,
            mutate ? BridgeIncrementalAction.Replace : BridgeIncrementalAction.NoOp,
            "geometry:" + key,
            "placement:" + key,
            "identity:" + key,
            mutate ? "changed" : "noop_unchanged",
            "evidence",
            mutate,
            artifact);

    private static BridgeDependencyNode Node(string id) =>
        new(id, BridgeDependencyNodeType.Occurrence, "preview", "component-1", 0, null,
            Array.Empty<string>(), BridgeDependencyNodeStatus.Pending, null);

    private static BridgePreparationTask TaskFor(string artifact, string taskId, bool idempotent = true) =>
        new(taskId, artifact, "geometry:" + artifact, "package", idempotent, artifact);

    private static BridgePreparedGeometryArtifact Prepared(BridgePreparationTask task) =>
        new(
            BridgePreparedGeometryArtifactStore.IdFor(task.ArtifactFingerprint),
            task.ArtifactFingerprint,
            task.PackageId,
            task.GeometryFingerprint,
            BridgePreparedGeometryArtifactStore.PreparationVersionValue,
            "StepAp214",
            0,
            "output:" + task.ArtifactFingerprint,
            BridgePreparationStatus.Prepared,
            DateTimeOffset.UtcNow.ToString("O"),
            "package-artifact-sha256",
            null);

    private static BridgeIncrementalPlan PlanFor(
        Fixture fixture,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot> actual)
    {
        var state = BridgeAssemblyStateStore.TryLoad(
            BridgeAssemblyState.SidePathFor(fixture.AssemblyPath), out var error);
        Assert.NotNull(state);
        var hashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in fixture.Read.Manifest!.Files)
            hashes[Path.GetFullPath(Path.Combine(fixture.PackageDirectory, file.Path))] = file.Sha256;
        return BridgeIncrementalSyncPlanner.Build(
            state!,
            fixture.Placement.Requests,
            actual,
            fixture.Read.Models,
            hashes);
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
            new SolidWorksDocumentLifecycle(
                1, 1, 1, 0, Array.Empty<string>(), SolidWorksCleanupStatus.Verified,
                SolidWorksDocumentSnapshotStatus.Available, SolidWorksDocumentSnapshotStatus.Available),
            new BridgeSyncSummary(0, 0, 1, 0, 0, 0));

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

    private sealed record Fixture(
        string AssemblyPath,
        string PackageDirectory,
        PackageReadResult Read,
        SolidWorksImportPlan ImportPlan,
        SolidWorksPlacementPlan Placement);
}
