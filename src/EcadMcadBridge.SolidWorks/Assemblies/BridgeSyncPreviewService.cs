using EcadMcadBridge.Core.Packaging;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Placement;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>
/// One occurrence shown to the operator before a repeat import. Identity is ComponentId + BodyOrdinal;
/// file names, checksums and CAD identifiers are never used as identity.
/// </summary>
public sealed record BridgeSyncPreviewComponent(
    string? ComponentId,
    int? BodyOrdinal,
    string Designator,
    string OccurrenceName,
    string CurrentState,
    string PackageState,
    string Ownership,
    string Action,
    string Placement,
    string Geometry,
    bool WillChangeAssembly,
    IReadOnlyList<string> Reasons);

/// <summary>Action counts of a preview. The actions are exactly those of the repeat-import planner.</summary>
public sealed record BridgeSyncPreviewSummary(
    int Preserve,
    int Reactivate,
    int ReplaceGeometry,
    int Add,
    int MarkStale,
    int Conflict,
    int UnresolvedIdentity);

/// <summary>
/// Read-only operator preview of a repeat import. It loads the package and the side-car, inspects the
/// live assembly inventory supplied by the caller and runs the existing deterministic sync planner.
/// It never opens a package for mutation, never saves a CAD document and never writes the side-car.
/// </summary>
public sealed record BridgeSyncPreviewReport(
    DateTimeOffset TimestampUtc,
    string AssemblyPath,
    string PackagePath,
    string? PackageId,
    string? ConfirmedSyncId,
    string? ConfirmedPackageId,
    bool InventoryVerified,
    string InventoryStatus,
    IReadOnlyList<BridgeSyncPreviewComponent> Components,
    BridgeSyncPreviewSummary Summary,
    IReadOnlyList<BridgeSyncDiagnosticMessage> BlockingReasons,
    IReadOnlyList<BridgeSyncDiagnosticMessage> Warnings,
    bool CanApply,
    string Reason,
    string Schema,
    string SchemaVersion,
    string PlannerVersion,
    string PreviewId,
    string PackageFingerprint,
    string InventoryFingerprint,
    string OwnershipFingerprint,
    string PlanFingerprint,
    IReadOnlyList<BridgeSyncPreviewInventoryEntry> Inventory,
    IReadOnlyList<BridgeSyncPreviewOwnershipEntry> Ownership,
    int TotalOccurrences = 0,
    int UnchangedCount = 0,
    int AddedCount = 0,
    int RemovedCount = 0,
    int GeometryChangedCount = 0,
    int PlacementChangedCount = 0,
    int IdentityUnresolvedCount = 0,
    int ConflictCount = 0,
    int EstimatedMutationCount = 0,
    int NoOpCount = 0,
    string IncrementalPlanFingerprint = "",
    string GeometryPlanFingerprint = "",
    string PlacementPlanFingerprint = "",
    IReadOnlyList<BridgeIncrementalDecision>? IncrementalDecisions = null,
    BridgeInventoryDiagnostics? InventoryDiagnostics = null);

/// <summary>
/// Builds an operator-facing preview of a repeat import without changing the assembly, the side-car
/// or the confirmed synchronization history. Safety is strict: when the live inventory, the confirmed
/// baseline or the full package inventory cannot be proven, <see cref="BridgeSyncPreviewReport.CanApply"/>
/// stays false and the concrete reason is reported.
/// </summary>
public sealed class BridgeSyncPreviewService
{
    public const string PreviewSchemaName = "ecad-mcad-bridge/solidworks-sync-preview";

    public const string PreviewSchemaVersionValue = "1.0.0";

    public BridgeSyncPreviewReport Preview(
        string assemblyPath,
        string packagePath,
        PackageReadResult? package,
        SolidWorksImportPlan? importPlan,
        SolidWorksPlacementPlan? placementPlan,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot>? actualComponents = null,
        string? baselineError = null,
        IReadOnlyList<string>? inspectionWarnings = null,
        IReadOnlyList<string>? excludedDesignators = null,
        BridgeInventoryDiagnostics? inventoryDiagnostics = null)
    {
        var blockers = new List<BridgeSyncDiagnosticMessage>();
        var warnings = new List<BridgeSyncDiagnosticMessage>();
        var components = new List<BridgeSyncPreviewComponent>();
        var packageId = package?.Manifest?.PackageId.ToString("D");
        var path = ResolveAssemblyPath(assemblyPath, out var pathError);
        if (path is null)
        {
            blockers.Add(Block("EMB-PREVIEW-001", pathError, "assembly"));
            return Build(
                path ?? assemblyPath,
                ResolvePackagePath(packagePath),
                packageId,
                null,
                null,
                false,
                "unavailable",
                components,
                null,
                blockers,
                warnings,
                "The assembly path is not usable.");
        }

        var statePath = BridgeAssemblyState.SidePathFor(path);
        var state = BridgeAssemblyStateStore.TryLoad(statePath, out var stateError);
        if (state is null)
        {
            blockers.Add(Block("EMB-PREVIEW-007", stateError, statePath));
            return Build(
                path,
                ResolvePackagePath(packagePath),
                packageId,
                null,
                null,
                false,
                "unavailable",
                components,
                null,
                blockers,
                warnings,
                stateError);
        }

        actualComponents = ApplyPersistentIdentities(actualComponents, state);
        var diagnostics = new BridgeSyncDiagnosticsService().Diagnose(
            assemblyPath,
            actualComponents,
            baselineError,
            inspectionWarnings);
        blockers.AddRange(diagnostics.BlockingReasons);
        warnings.AddRange(diagnostics.Warnings);
        var excluded = BridgeSyncExclusionPlan.Normalize(excludedDesignators);

        if (package is null || !package.IsSuccess)
        {
            blockers.Add(Block(
                "EMB-PREVIEW-002",
                "The exchange package was not read successfully.",
                ResolvePackagePath(packagePath)));
            foreach (var diagnostic in package?.Diagnostics ?? Array.Empty<PackageDiagnostic>())
            {
                if (diagnostic.Severity == PackageDiagnosticSeverity.Error)
                    blockers.Add(Block("EMB-PREVIEW-002", diagnostic.Message, diagnostic.Path));
                else
                    warnings.Add(new BridgeSyncDiagnosticMessage(
                        "EMB-PREVIEW-010",
                        "Warning",
                        diagnostic.Message,
                        diagnostic.Path));
            }
        }

        if (importPlan is null || !importPlan.IsValid)
        {
            blockers.Add(Block(
                "EMB-PREVIEW-003",
                "The SOLIDWORKS import plan is not valid.",
                ResolvePackagePath(packagePath)));
            foreach (var diagnostic in importPlan?.Errors ?? Array.Empty<SolidWorksDiagnostic>())
                blockers.Add(Block("EMB-PREVIEW-003", diagnostic.Message, diagnostic.Path));
        }

        var fullInventory = placementPlan is not null
                            && placementPlan.IsValid
                            && SolidWorksAssemblySyncService.IsFullInventory(placementPlan);
        if (placementPlan is null || !placementPlan.IsValid)
        {
            blockers.Add(Block(
                "EMB-PREVIEW-004",
                "The SOLIDWORKS placement plan is not valid.",
                ResolvePackagePath(packagePath)));
            foreach (var diagnostic in placementPlan?.Errors ?? Array.Empty<SolidWorksDiagnostic>())
                blockers.Add(Block("EMB-PREVIEW-004", diagnostic.Message, diagnostic.Path));
        }
        else if (!fullInventory)
        {
            blockers.Add(Block(
                "EMB-PREVIEW-005",
                "Repeat-import preview requires the full placement inventory; a filtered or truncated plan was supplied.",
                ResolvePackagePath(packagePath)));
        }

        var inventoryVerified = actualComponents is not null && string.IsNullOrWhiteSpace(baselineError);
        if (!inventoryVerified)
        {
            blockers.Add(Block(
                "EMB-PREVIEW-006",
                string.IsNullOrWhiteSpace(baselineError)
                    ? "The live assembly inventory was not supplied; ownership and placement cannot be confirmed."
                    : baselineError,
                path));
        }

        var unfinished = BridgeSyncHistory.FindIncomplete(state);
        if (unfinished is not null)
        {
            blockers.Add(Block(
                "EMB-PREVIEW-008",
                "Unfinished synchronization " + unfinished.SyncId + " must be retried or rejected first.",
                statePath));
        }

        if (excluded.Count > 0 && state is not null && placementPlan is { IsValid: true })
        {
            var unknown = BridgeSyncExclusionPlan.UnknownExclusions(placementPlan.Requests, state, excluded);
            if (unknown.Count > 0)
            {
                blockers.Add(Block(
                    "EMB-PREVIEW-011",
                    BridgeSyncExclusionPlan.DescribeUnknownExclusions(unknown),
                    "exclude"));
            }

            if (actualComponents is not null)
            {
                var blocked = BridgeSyncExclusionPlan.BlockedExclusions(
                    placementPlan.Requests, state, actualComponents, excluded, path);
                if (blocked.Count > 0)
                {
                    blockers.Add(Block(
                        "EMB-PREVIEW-012",
                        BridgeSyncExclusionPlan.DescribeBlockedExclusions(blocked),
                        "exclude"));
                }
            }
        }

        var effectiveRequests = placementPlan is { IsValid: true }
            ? state is null
                ? placementPlan.Requests
                : BridgeSyncExclusionPlan.EffectiveRequests(placementPlan.Requests, state, excluded)
            : Array.Empty<SolidWorksPlacementRequest>();
        var occurrences = effectiveRequests
            .Select(request => new SolidWorksPlacedOccurrence(
                request.ComponentId,
                request.Designator,
                request.BodyOrdinal,
                request.NativePartPath,
                request.Transform))
            .ToArray();

        SolidWorksSyncPlan? plan = null;
        if (state is not null
            && actualComponents is not null
            && placementPlan is { IsValid: true }
            && fullInventory
            && importPlan is { IsValid: true }
            && package is { IsSuccess: true })
        {
            plan = SolidWorksAssemblySyncPlanner.Build(occurrences, state, actualComponents, path);
            foreach (var diagnostic in plan.Diagnostics)
            {
                if (diagnostic.Severity == SolidWorksDiagnosticSeverity.Error)
                    blockers.Add(Block("EMB-PREVIEW-009", diagnostic.Message, diagnostic.Path));
                else if (diagnostic.Severity == SolidWorksDiagnosticSeverity.Warning)
                    warnings.Add(new BridgeSyncDiagnosticMessage(
                        "EMB-PREVIEW-010",
                        "Warning",
                        diagnostic.Message,
                        diagnostic.Path));
            }
        }

        if (state is not null)
        {
            var built = BuildComponents(state, occurrences, actualComponents, plan);
            components.AddRange(placementPlan is { IsValid: true }
                ? BridgeSyncExclusionPlan.ApplyToComponents(
                    built, placementPlan.Requests, state, excluded)
                : built);
        }

        var canApply = blockers.Count == 0
                       && diagnostics.RepeatSyncAllowed
                       && inventoryVerified
                       && plan is { CanApply: true }
                       && fullInventory;
        var reason = blockers.Count > 0
            ? blockers[0].Message
            : warnings.Count > 0
                ? warnings[0].Message
                : "The package preview is complete and no blocking issue was found.";

        var report = Build(
            path,
            ResolvePackagePath(packagePath),
            packageId,
            state?.ConfirmedSyncId,
            state?.ConfirmedPackageId?.ToString("D"),
            inventoryVerified,
            inventoryVerified ? "verified" : "unavailable",
            components,
            plan,
            blockers,
            warnings,
            reason,
            canApply,
            package,
            actualComponents,
            state,
            inventoryDiagnostics);

        if (state is null || actualComponents is null || placementPlan is not { IsValid: true })
            return report;

        var incremental = BridgeIncrementalSyncPlanner.Build(
            state,
            effectiveRequests,
            actualComponents,
            package?.Models,
            ArtifactHashes(package, packagePath));
        if (excluded.Count > 0)
        {
            var decisions = BridgeSyncExclusionPlan.ApplyToDecisions(
                incremental.Decisions, effectiveRequests, state, excluded);
            incremental = BridgeSyncExclusionPlan.Rebuild(incremental, decisions);
        }

        return report with
        {
            TotalOccurrences = incremental.TotalOccurrences,
            UnchangedCount = incremental.Unchanged,
            AddedCount = incremental.Added,
            RemovedCount = incremental.Removed,
            GeometryChangedCount = incremental.GeometryChanged,
            PlacementChangedCount = incremental.PlacementChanged,
            IdentityUnresolvedCount = incremental.IdentityUnresolved,
            ConflictCount = incremental.Conflicts,
            EstimatedMutationCount = incremental.EstimatedMutationCount,
            NoOpCount = incremental.NoOpCount,
            IncrementalPlanFingerprint = incremental.PlanFingerprint,
            GeometryPlanFingerprint = incremental.GeometryFingerprint,
            PlacementPlanFingerprint = incremental.PlacementFingerprint,
            IncrementalDecisions = incremental.Decisions,
        };
    }

    private static IReadOnlyDictionary<string, string> ArtifactHashes(
        PackageReadResult? package,
        string packagePath)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (package?.Manifest?.Files is null)
            return map;
        foreach (var file in package.Manifest.Files)
        {
            try
            {
                map[Path.GetFullPath(Path.Combine(packagePath, file.Path))] = file.Sha256;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                // An unusable artifact path is treated as unproven provenance.
            }
        }

        return map;
    }

    private static IReadOnlyList<BridgeSyncPreviewComponent> BuildComponents(
        BridgeAssemblyState state,
        IReadOnlyList<SolidWorksPlacedOccurrence> occurrences,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot>? actual,
        SolidWorksSyncPlan? plan)
    {
        var rows = new List<BridgeSyncPreviewComponent>();
        var actualByName = new Dictionary<string, SolidWorksAssemblyComponentSnapshot>(StringComparer.Ordinal);
        foreach (var component in actual ?? Array.Empty<SolidWorksAssemblyComponentSnapshot>())
            actualByName.TryAdd(component.OccurrenceName, component);

        var requestByKey = new Dictionary<string, SolidWorksPlacedOccurrence>(StringComparer.Ordinal);
        foreach (var request in occurrences)
            requestByKey.TryAdd(SolidWorksAssemblySyncPlanner.BuildKey(request.ComponentId, request.BodyOrdinal), request);

        var stateKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entity in state.Entities)
        {
            var key = SolidWorksAssemblySyncPlanner.BuildKey(entity.ComponentId, entity.BodyOrdinal);
            stateKeys.Add(key);
            requestByKey.TryGetValue(key, out var request);
            var decision = FindDecision(plan, key, entity.OccurrenceName);
            var actualComponent = actualByName.GetValueOrDefault(entity.OccurrenceName);
            var reasons = BuildReasons(plan, key, entity.OccurrenceName);
            var identityProven = IsProvenIdentity(entity);
            if (!identityProven)
                reasons.Insert(0, "The recorded occurrence name is not the deterministic Bridge-owned name for its key.");
            if (plan is null)
                reasons.Add("The repeat-import plan could not be computed; the preview is blocked.");
            else if (decision is null)
                reasons.Add("The planner blocked this preview before producing a decision.");
            if (!string.IsNullOrWhiteSpace(decision?.Reason))
                reasons.Add(decision.Reason);
            if (request is null && decision is null)
                reasons.Add("The package no longer contains this identity.");
            if (actual is not null && actualComponent is null)
                reasons.Add("The bridge-owned occurrence is missing from the assembly.");
            if (actualComponent is not null)
            {
                if (!string.Equals(
                        actualComponent.NativePartFileName,
                        entity.NativePartFileName,
                        StringComparison.OrdinalIgnoreCase))
                {
                    reasons.Add("The assembly occurrence references a different part than the recorded state.");
                }

                if (!SolidWorksAssemblySyncPlanner.TransformMatches(
                        entity.AppliedTransform,
                        actualComponent.Transform))
                {
                    reasons.Add("The assembly occurrence placement differs from the recorded state.");
                }
            }

            var currentState = DescribeCurrentState(entity, actualComponent, actual is not null);
            var ownership = !identityProven
                ? "unproven"
                : entity.Status == BridgeAssemblyEntityStatus.Stale ? "stale bridge-owned" : "bridge-owned";
            var action = decision?.Action.ToString() ?? "Conflict";
            var (placement, geometry) = DescribeChange(entity, request);
            rows.Add(new BridgeSyncPreviewComponent(
                entity.ComponentId,
                entity.BodyOrdinal,
                entity.Designator,
                entity.OccurrenceName,
                currentState,
                request is null ? "absent" : "present",
                ownership,
                action,
                placement,
                geometry,
                action is nameof(SolidWorksSyncAction.Add) or nameof(SolidWorksSyncAction.ReplaceGeometry),
                Distinct(reasons)));
        }

        foreach (var request in occurrences)
        {
            var key = SolidWorksAssemblySyncPlanner.BuildKey(request.ComponentId, request.BodyOrdinal);
            if (stateKeys.Contains(key))
                continue;

            var decision = FindDecision(plan, key, null);
            var reasons = BuildReasons(plan, key, decision?.OccurrenceName);
            if (plan is null)
                reasons.Add("The repeat-import plan could not be computed; the preview is blocked.");
            else if (decision is null)
                reasons.Add("The planner blocked this preview before producing a decision.");
            if (!string.IsNullOrWhiteSpace(decision?.Reason))
                reasons.Add(decision.Reason);
            var actualComponent = actual?.FirstOrDefault(component =>
                string.Equals(
                    component.OccurrenceName,
                    decision?.OccurrenceName ?? SolidWorksAssemblySyncPlanner.BuildOccurrenceName(
                        request.ComponentId,
                        request.BodyOrdinal),
                    StringComparison.Ordinal));
            if (actualComponent is not null)
            {
                reasons.Add("An occurrence with the target name is already present; ownership must be proven.");
                if (!string.Equals(
                        actualComponent.NativePartFileName,
                        Path.GetFileName(request.NativePartPath),
                        StringComparison.OrdinalIgnoreCase))
                {
                    reasons.Add("The occurrence references a different part than the package body.");
                }
            }

            rows.Add(new BridgeSyncPreviewComponent(
                request.ComponentId,
                request.BodyOrdinal,
                request.Designator,
                decision?.OccurrenceName ?? SolidWorksAssemblySyncPlanner.BuildOccurrenceName(
                    request.ComponentId,
                    request.BodyOrdinal),
                actualComponent is null ? "absent" : "present",
                "present",
                actualComponent is null ? "none" : "unproven",
                decision?.Action.ToString() ?? "Conflict",
                actualComponent is null ? "added" : "unknown",
                actualComponent is null ? "added" : "unknown",
                decision?.Action is SolidWorksSyncAction.Add or SolidWorksSyncAction.ReplaceGeometry,
                Distinct(reasons)));
        }

        if (actual is null)
            return rows;

        var knownNames = new HashSet<string>(
            state.Entities.Select(item => item.OccurrenceName)
                .Concat(state.Board is null ? Array.Empty<string>() : new[] { state.Board.OccurrenceName }),
            StringComparer.Ordinal);
        foreach (var component in actual)
        {
            if (knownNames.Contains(component.OccurrenceName))
                continue;

            var bridgeNamed = IsBridgeOwnedName(component.OccurrenceName);
            rows.Add(new BridgeSyncPreviewComponent(
                null,
                null,
                string.Empty,
                component.OccurrenceName,
                "present",
                "absent",
                bridgeNamed ? "unrecorded bridge-owned" : "unproven",
                nameof(SolidWorksSyncAction.Conflict),
                "unknown",
                "unknown",
                false,
                new[]
                {
                    bridgeNamed
                        ? "The assembly contains an unrecorded bridge-owned occurrence."
                        : "The assembly contains an occurrence whose Bridge ownership is not proven; no mutation may be applied.",
                }));
        }

        return rows;
    }

    private static SolidWorksSyncDecision? FindDecision(
        SolidWorksSyncPlan? plan,
        string key,
        string? occurrenceName) =>
        plan?.Decisions.FirstOrDefault(item =>
            string.Equals(item.Key, key, StringComparison.Ordinal)
            && (occurrenceName is null
                || string.Equals(item.OccurrenceName, occurrenceName, StringComparison.Ordinal)));

    private static List<string> BuildReasons(
        SolidWorksSyncPlan? plan,
        string key,
        string? occurrenceName)
    {
        if (plan is null)
            return new List<string>();

        return plan.Diagnostics
            .Where(item => item.Severity == SolidWorksDiagnosticSeverity.Error
                           && (string.Equals(item.Path, key, StringComparison.Ordinal)
                               || (occurrenceName is not null
                                   && string.Equals(item.Path, occurrenceName, StringComparison.Ordinal))))
            .Select(item => item.Message)
            .ToList();
    }

    private static string DescribeCurrentState(
        BridgeAssemblyEntity entity,
        SolidWorksAssemblyComponentSnapshot? actual,
        bool inventoryAvailable)
    {
        if (!inventoryAvailable)
            return "unverified";
        if (actual is null)
            return "missing";
        if (!string.Equals(
                actual.NativePartFileName,
                entity.NativePartFileName,
                StringComparison.OrdinalIgnoreCase))
        {
            return "part-changed";
        }

        if (!SolidWorksAssemblySyncPlanner.TransformMatches(entity.AppliedTransform, actual.Transform))
            return "placement-changed";
        return entity.Status == BridgeAssemblyEntityStatus.Stale ? "stale" : "active";
    }

    private static (string Placement, string Geometry) DescribeChange(
        BridgeAssemblyEntity entity,
        SolidWorksPlacedOccurrence? request)
    {
        if (request is null)
            return ("retained", "retained");

        var requestedPart = SolidWorksAssemblySyncPlanner.PartFileName(request.NativePartPath);
        var placement = SolidWorksAssemblySyncPlanner.TransformMatches(
            entity.AppliedTransform,
            request.RequestedTransform)
            ? "preserved"
            : "changed";
        var geometry = string.Equals(
            entity.NativePartFileName,
            requestedPart,
            StringComparison.OrdinalIgnoreCase)
            ? "unchanged"
            : "changed";
        return (placement, geometry);
    }

    private static bool IsProvenIdentity(BridgeAssemblyEntity entity) =>
        !string.IsNullOrWhiteSpace(entity.ComponentId)
        && !string.IsNullOrWhiteSpace(entity.OccurrenceName)
        && string.Equals(
            entity.OccurrenceName,
            SolidWorksAssemblySyncPlanner.BuildOccurrenceName(entity.ComponentId, entity.BodyOrdinal),
            StringComparison.Ordinal);

    private static bool IsBridgeOwnedName(string occurrenceName) =>
        string.Equals(
            occurrenceName,
            SolidWorksPlacedAssemblyService.BoardOccurrenceName,
            StringComparison.Ordinal)
        || occurrenceName.StartsWith("BRIDGE-", StringComparison.Ordinal);

    private static IReadOnlyList<string> Distinct(IEnumerable<string> values)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>();
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value) && seen.Add(value))
                result.Add(value);
        }

        return result;
    }

    private static IReadOnlyList<SolidWorksAssemblyComponentSnapshot>? ApplyPersistentIdentities(
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot>? actual,
        BridgeAssemblyState state)
    {
        if (actual is null || state.Identities.Count == 0)
            return actual;

        var byComponentId = state.Identities
            .GroupBy(item => item.SolidWorksComponentId)
            .ToDictionary(group => group.Key, group => group.First());
        return actual
            .Select(component => byComponentId.TryGetValue(component.SolidWorksComponentId, out var identity)
                ? component with { OccurrenceName = identity.BridgeOccurrenceId }
                : component)
            .ToArray();
    }

    private static BridgeSyncPreviewReport Build(
        string assemblyPath,
        string packagePath,
        string? packageId,
        string? confirmedSyncId,
        string? confirmedPackageId,
        bool inventoryVerified,
        string inventoryStatus,
        IReadOnlyList<BridgeSyncPreviewComponent> components,
        SolidWorksSyncPlan? plan,
        IReadOnlyList<BridgeSyncDiagnosticMessage> blockers,
        IReadOnlyList<BridgeSyncDiagnosticMessage> warnings,
        string reason,
        bool? canApply = null,
        PackageReadResult? package = null,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot>? actual = null,
        BridgeAssemblyState? state = null,
        BridgeInventoryDiagnostics? inventoryDiagnostics = null)
    {
        var unresolved = plan?.Diagnostics.Count(item =>
            item.Code is "SW-SYNC-003" or "SW-SYNC-004" or "SW-SYNC-005"
                or "SW-SYNC-006" or "SW-SYNC-013" or "SW-SYNC-017"
                or "SW-SYNC-149") ?? 0;
        var summary = new BridgeSyncPreviewSummary(
            Count(components, nameof(SolidWorksSyncAction.Preserve)),
            Count(components, nameof(SolidWorksSyncAction.Reactivate)),
            Count(components, nameof(SolidWorksSyncAction.ReplaceGeometry)),
            Count(components, nameof(SolidWorksSyncAction.Add)),
            Count(components, nameof(SolidWorksSyncAction.MarkStale)),
            Count(components, nameof(SolidWorksSyncAction.Conflict)),
            unresolved);
        var inventoryEntries = BridgeSyncPreviewFingerprints.Entries(actual);
        var ownershipEntries = state is null
            ? Array.Empty<BridgeSyncPreviewOwnershipEntry>()
            : BridgeSyncPreviewFingerprints.OwnershipEntries(state);
        var packageFingerprint = BridgeSyncPreviewFingerprints.Package(package);
        var inventoryFingerprint = BridgeSyncPreviewFingerprints.Inventory(actual);
        var ownershipFingerprint = state is null
            ? string.Empty
            : BridgeSyncPreviewFingerprints.Ownership(state);
        var planFingerprint = BridgeSyncPreviewFingerprints.Plan(components);
        var previewId = BridgeSyncPreviewFingerprints.PreviewId(
            PreviewSchemaName,
            PreviewSchemaVersionValue,
            SolidWorksAssemblySyncPlanner.PlannerVersion,
            assemblyPath,
            packageId ?? string.Empty,
            packageFingerprint,
            confirmedSyncId ?? string.Empty,
            confirmedPackageId ?? string.Empty,
            inventoryFingerprint,
            ownershipFingerprint,
            planFingerprint);
        var applicable = canApply ?? blockers.Count == 0 && inventoryVerified && plan is { CanApply: true };
        return new BridgeSyncPreviewReport(
            DateTimeOffset.UtcNow,
            assemblyPath,
            packagePath,
            packageId,
            confirmedSyncId,
            confirmedPackageId,
            inventoryVerified,
            inventoryStatus,
            components,
            summary,
            blockers,
            warnings,
            applicable,
            reason,
            PreviewSchemaName,
            PreviewSchemaVersionValue,
            SolidWorksAssemblySyncPlanner.PlannerVersion,
            previewId,
            packageFingerprint,
            inventoryFingerprint,
            ownershipFingerprint,
            planFingerprint,
            inventoryEntries,
            ownershipEntries,
            InventoryDiagnostics: inventoryDiagnostics);
    }

    private static int Count(IReadOnlyList<BridgeSyncPreviewComponent> components, string action) =>
        components.Count(item => string.Equals(item.Action, action, StringComparison.Ordinal));

    private static BridgeSyncDiagnosticMessage Block(string code, string? message, string? subject) =>
        new(code, "Error", message ?? "The operation was blocked.", subject);

    private static string? ResolveAssemblyPath(string assemblyPath, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(assemblyPath))
        {
            error = "An assembly path is required.";
            return null;
        }

        try
        {
            var path = Path.GetFullPath(assemblyPath);
            if (!File.Exists(path))
            {
                error = "The bridge assembly is missing: " + path;
                return null;
            }

            return path;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            error = "Assembly path is invalid: " + ex.GetType().Name + ".";
            return null;
        }
    }

    private static string ResolvePackagePath(string packagePath)
    {
        try
        {
            return Path.GetFullPath(packagePath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return packagePath;
        }
    }
}
