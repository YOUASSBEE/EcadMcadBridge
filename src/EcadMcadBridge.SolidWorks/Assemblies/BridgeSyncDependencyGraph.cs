using System.Globalization;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>Kind of node in the sync dependency graph.</summary>
public enum BridgeDependencyNodeType
{
    Occurrence,
    GeometryArtifact,
    PreparationTask,
    CadMutation,
    VerificationTask,
}

/// <summary>Kind of dependency edge.</summary>
public enum BridgeDependencyEdgeType
{
    RequiresGeometry,
    RequiresPreparation,
    RequiresMutation,
    RequiresVerification,
    DependsOn,
    SharesArtifact,
}

/// <summary>Execution state of a dependency node.</summary>
public enum BridgeDependencyNodeStatus
{
    Pending,
    Ready,
    Blocked,
    Completed,
    Failed,
}

/// <summary>One dependency graph node with a stable ID and proven identity where applicable.</summary>
public sealed record BridgeDependencyNode(
    string NodeId,
    BridgeDependencyNodeType Type,
    string SourcePlanId,
    string? ComponentId,
    int? BodyOrdinal,
    string? ArtifactFingerprint,
    IReadOnlyList<string> Dependencies,
    BridgeDependencyNodeStatus Status,
    string? Blocker);

/// <summary>One directed dependency edge.</summary>
public sealed record BridgeDependencyEdge(
    string FromNodeId,
    string ToNodeId,
    BridgeDependencyEdgeType Type);

/// <summary>One preparation task for a unique geometry artifact.</summary>
public sealed record BridgePreparationTask(
    string TaskId,
    string ArtifactFingerprint,
    string GeometryFingerprint,
    string PackageId,
    bool Idempotent,
    string SourceArtifactFingerprint,
    string? SourcePath = null);

/// <summary>
/// Deterministic dependency graph over an incremental plan. Preparation tasks are independent of the
/// CAD phase; CAD mutations stay strictly ordered. A cycle, missing dependency or unproven identity
/// blocks the affected operations.
/// </summary>
public sealed record BridgeDependencyGraphResult(
    string GraphId,
    IReadOnlyList<BridgeDependencyNode> Nodes,
    IReadOnlyList<BridgeDependencyEdge> Edges,
    IReadOnlyList<IReadOnlyList<string>> IndependentGroups,
    IReadOnlyList<string> CriticalPath,
    int UniqueArtifactCount,
    IReadOnlyList<BridgePreparationTask> PreparationTasks,
    string GraphFingerprint,
    bool HasCycle,
    IReadOnlyList<string> Blockers,
    bool CanExecute);

/// <summary>Builds and validates the dependency graph from an incremental plan.</summary>
public static class BridgeSyncDependencyGraphBuilder
{
    public static BridgeDependencyGraphResult Build(
        BridgeIncrementalPlan plan,
        string previewId,
        string packageId)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return Build(plan.Decisions, previewId, packageId, plan.PlanFingerprint);
    }

    public static BridgeDependencyGraphResult Build(
        IReadOnlyList<BridgeIncrementalDecision> decisions,
        string previewId,
        string packageId,
        string planFingerprint)
    {
        ArgumentNullException.ThrowIfNull(decisions);
        var plan = new BridgeIncrementalPlan(
            decisions, decisions.Count, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            planFingerprint, string.Empty, string.Empty, true);
        var nodes = new List<BridgeDependencyNode>();
        var edges = new List<BridgeDependencyEdge>();
        var blockers = new List<string>();
        var preparationTasks = new List<BridgePreparationTask>();
        var prepByArtifact = new Dictionary<string, string>(StringComparer.Ordinal);
        var mutations = plan.Decisions
            .Where(item => item.MutatesAssembly && item.Action is not BridgeIncrementalAction.Block)
            .ToArray();

        foreach (var decision in mutations)
        {
            var key = decision.Key;
            var occurrenceId = "occ:" + key;
            var artifactFingerprint = !string.IsNullOrWhiteSpace(decision.ArtifactFingerprint)
                ? decision.ArtifactFingerprint
                : string.IsNullOrWhiteSpace(decision.GeometryFingerprint)
                    ? "unproven:" + key
                    : decision.GeometryFingerprint;
            var artifactId = "art:" + artifactFingerprint;
            var mutationId = "mut:" + key;
            var verificationId = "ver:" + key;
            var blocked = decision.Action == BridgeIncrementalAction.Block
                || decision.Classification is BridgeIncrementalClassification.IdentityUnresolved
                    or BridgeIncrementalClassification.Conflict;
            if (blocked)
                blockers.Add("Operation blocked for " + key + ": " + decision.ReasonCode);
            if (decision.ComponentId is null || decision.BodyOrdinal is null)
                blockers.Add("Operation blocked for " + key + ": identity is not proven.");

            nodes.Add(new BridgeDependencyNode(
                occurrenceId,
                BridgeDependencyNodeType.Occurrence,
                previewId,
                decision.ComponentId,
                decision.BodyOrdinal,
                artifactFingerprint,
                Array.Empty<string>(),
                blocked || decision.ComponentId is null ? BridgeDependencyNodeStatus.Blocked : BridgeDependencyNodeStatus.Pending,
                blocked || decision.ComponentId is null ? decision.ReasonCode : null));
            nodes.Add(new BridgeDependencyNode(
                mutationId,
                BridgeDependencyNodeType.CadMutation,
                previewId,
                decision.ComponentId,
                decision.BodyOrdinal,
                artifactFingerprint,
                new[] { occurrenceId },
                blocked ? BridgeDependencyNodeStatus.Blocked : BridgeDependencyNodeStatus.Pending,
                blocked ? decision.ReasonCode : null));
            nodes.Add(new BridgeDependencyNode(
                verificationId,
                BridgeDependencyNodeType.VerificationTask,
                previewId,
                decision.ComponentId,
                decision.BodyOrdinal,
                artifactFingerprint,
                new[] { mutationId },
                BridgeDependencyNodeStatus.Pending,
                null));
            edges.Add(new BridgeDependencyEdge(occurrenceId, mutationId, BridgeDependencyEdgeType.RequiresMutation));
            edges.Add(new BridgeDependencyEdge(mutationId, verificationId, BridgeDependencyEdgeType.RequiresVerification));

            if (!prepByArtifact.TryGetValue(artifactFingerprint, out var prepId))
            {
                prepId = "prep:" + artifactFingerprint;
                prepByArtifact[artifactFingerprint] = prepId;
                var taskId = "task:" + ShortHash(artifactFingerprint);
                var idempotent = artifactFingerprint.StartsWith("unproven", StringComparison.Ordinal) == false;
                preparationTasks.Add(new BridgePreparationTask(
                    taskId,
                    artifactFingerprint,
                    decision.GeometryFingerprint,
                    packageId,
                    idempotent,
                    artifactFingerprint,
                    decision.ArtifactSourcePath));
                nodes.Add(new BridgeDependencyNode(
                    prepId,
                    BridgeDependencyNodeType.PreparationTask,
                    previewId,
                    null,
                    null,
                    artifactFingerprint,
                    new[] { artifactId },
                    blocked ? BridgeDependencyNodeStatus.Blocked : BridgeDependencyNodeStatus.Pending,
                    blocked ? decision.ReasonCode : null));
                nodes.Add(new BridgeDependencyNode(
                    artifactId,
                    BridgeDependencyNodeType.GeometryArtifact,
                    previewId,
                    null,
                    null,
                    artifactFingerprint,
                    Array.Empty<string>(),
                    BridgeDependencyNodeStatus.Pending,
                    null));
                edges.Add(new BridgeDependencyEdge(artifactId, prepId, BridgeDependencyEdgeType.RequiresPreparation));
            }

            edges.Add(new BridgeDependencyEdge(occurrenceId, artifactId, BridgeDependencyEdgeType.RequiresGeometry));
            edges.Add(new BridgeDependencyEdge(prepId, mutationId, BridgeDependencyEdgeType.RequiresPreparation));

            // Shared artifact evidence: a second consumer of the same artifact never becomes another component.
            foreach (var other in mutations.Where(item =>
                         !string.Equals(item.Key, key, StringComparison.Ordinal)
                         && !string.IsNullOrWhiteSpace(decision.ArtifactFingerprint)
                         && string.Equals(
                             item.ArtifactFingerprint,
                             decision.ArtifactFingerprint,
                             StringComparison.Ordinal)))
            {
                edges.Add(new BridgeDependencyEdge(
                    "occ:" + other.Key, occurrenceId, BridgeDependencyEdgeType.SharesArtifact));
            }
        }

        // CAD mutations are strictly sequential in deterministic plan order.
        var orderedMutations = mutations
            .Where(item => item.Action is not BridgeIncrementalAction.Block)
            .OrderBy(item => item.Key, StringComparer.Ordinal)
            .ToArray();
        for (var index = 1; index < orderedMutations.Length; index++)
        {
            edges.Add(new BridgeDependencyEdge(
                "mut:" + orderedMutations[index - 1].Key,
                "mut:" + orderedMutations[index].Key,
                BridgeDependencyEdgeType.DependsOn));
        }

        var nodeIds = new HashSet<string>(nodes.Select(item => item.NodeId), StringComparer.Ordinal);
        foreach (var edge in edges)
        {
            if (!nodeIds.Contains(edge.FromNodeId) || !nodeIds.Contains(edge.ToNodeId))
                blockers.Add("A dependency endpoint is missing: " + edge.FromNodeId + " -> " + edge.ToNodeId);
        }

        var (topological, hasCycle) = TopologicalSort(nodes, edges);
        if (hasCycle)
            blockers.Add("The dependency graph contains a cycle.");

        var independentGroups = BuildIndependentGroups(nodes, edges);
        var criticalPath = CriticalPath(nodes, edges, topological);
        var uniqueArtifacts = nodes.Count(item => item.Type == BridgeDependencyNodeType.GeometryArtifact);
        var graphFingerprint = BridgeSyncPreviewFingerprints.Hash(
            previewId,
            packageId,
            plan.PlanFingerprint,
            string.Join("|", nodes
                .Select(item => item.NodeId + ":" + item.Type)
                .OrderBy(item => item, StringComparer.Ordinal)),
            string.Join("|", edges
                .Select(item => item.FromNodeId + ">" + item.ToNodeId + ":" + item.Type)
                .OrderBy(item => item, StringComparer.Ordinal)));

        return new BridgeDependencyGraphResult(
            "graph:" + ShortHash(graphFingerprint),
            nodes,
            edges,
            independentGroups,
            criticalPath,
            uniqueArtifacts,
            preparationTasks,
            graphFingerprint,
            hasCycle,
            blockers,
            !hasCycle && blockers.Count == 0);
    }

    /// <summary>Public topological validation used by tests and diagnostics.</summary>
    public static bool TryTopologicalSort(
        IReadOnlyList<BridgeDependencyNode> nodes,
        IReadOnlyList<BridgeDependencyEdge> edges,
        out IReadOnlyList<string> order)
    {
        var result = TopologicalSort(nodes, edges);
        order = result.Order;
        return !result.HasCycle;
    }

    private static (IReadOnlyList<string> Order, bool HasCycle) TopologicalSort(
        IReadOnlyList<BridgeDependencyNode> nodes,
        IReadOnlyList<BridgeDependencyEdge> edges)
    {
        var indegree = nodes.ToDictionary(item => item.NodeId, _ => 0, StringComparer.Ordinal);
        var adjacency = nodes.ToDictionary(
            item => item.NodeId,
            _ => new List<string>(),
            StringComparer.Ordinal);
        foreach (var edge in edges)
        {
            // SharesArtifact is shared-artifact evidence, not an execution dependency.
            if (edge.Type == BridgeDependencyEdgeType.SharesArtifact)
                continue;
            if (!adjacency.ContainsKey(edge.FromNodeId) || !indegree.ContainsKey(edge.ToNodeId))
                continue;
            adjacency[edge.FromNodeId].Add(edge.ToNodeId);
            indegree[edge.ToNodeId]++;
        }

        var ready = new SortedSet<string>(
            nodes.Where(item => indegree[item.NodeId] == 0).Select(item => item.NodeId),
            StringComparer.Ordinal);
        var order = new List<string>();
        while (ready.Count > 0)
        {
            var next = ready.Min!;
            ready.Remove(next);
            order.Add(next);
            foreach (var target in adjacency[next].OrderBy(item => item, StringComparer.Ordinal))
            {
                indegree[target]--;
                if (indegree[target] == 0)
                    ready.Add(target);
            }
        }

        return (order, order.Count != nodes.Count);
    }

    private static IReadOnlyList<IReadOnlyList<string>> BuildIndependentGroups(
        IReadOnlyList<BridgeDependencyNode> nodes,
        IReadOnlyList<BridgeDependencyEdge> edges)
    {
        var prepNodes = nodes
            .Where(item => item.Type == BridgeDependencyNodeType.PreparationTask)
            .Select(item => item.NodeId)
            .OrderBy(item => item, StringComparer.Ordinal)
            .ToArray();
        if (prepNodes.Length == 0)
            return Array.Empty<IReadOnlyList<string>>();

        var blocked = new HashSet<string>(
            edges.Where(item => item.Type == BridgeDependencyEdgeType.DependsOn)
                .Select(item => item.ToNodeId),
            StringComparer.Ordinal);
        var independent = prepNodes.Where(item => !blocked.Contains(item)).ToArray();
        var blockedPrep = prepNodes.Where(item => blocked.Contains(item)).ToArray();
        var groups = new List<IReadOnlyList<string>>();
        if (independent.Length > 0)
            groups.Add(independent);
        if (blockedPrep.Length > 0)
            groups.Add(blockedPrep);
        return groups;
    }

    private static IReadOnlyList<string> CriticalPath(
        IReadOnlyList<BridgeDependencyNode> nodes,
        IReadOnlyList<BridgeDependencyEdge> edges,
        IReadOnlyList<string> topologicalOrder)
    {
        var adjacency = nodes.ToDictionary(
            item => item.NodeId,
            _ => new List<string>(),
            StringComparer.Ordinal);
        foreach (var edge in edges)
        {
            if (edge.Type == BridgeDependencyEdgeType.SharesArtifact)
                continue;
            if (adjacency.TryGetValue(edge.FromNodeId, out var list) && adjacency.ContainsKey(edge.ToNodeId))
                list.Add(edge.ToNodeId);
        }

        var distance = new Dictionary<string, int>(StringComparer.Ordinal);
        var previous = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var nodeId in topologicalOrder)
        {
            if (!distance.ContainsKey(nodeId))
            {
                distance[nodeId] = 0;
                previous[nodeId] = null;
            }

            foreach (var target in adjacency[nodeId])
            {
                var candidate = distance[nodeId] + 1;
                if (!distance.TryGetValue(target, out var current) || candidate > current)
                {
                    distance[target] = candidate;
                    previous[target] = nodeId;
                }
            }
        }

        if (distance.Count == 0)
            return Array.Empty<string>();
        var last = distance.OrderByDescending(item => item.Value)
            .ThenBy(item => item.Key, StringComparer.Ordinal)
            .First().Key;
        var path = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = last;
        while (cursor is not null && seen.Add(cursor))
        {
            path.Add(cursor);
            cursor = previous.TryGetValue(cursor, out var value) ? value : null;
        }

        path.Reverse();
        return path;
    }

    private static string ShortHash(string value) => value.Length <= 16 ? value : value[..16];
}
