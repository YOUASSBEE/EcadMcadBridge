using System.Globalization;
using EcadMcadBridge.Core.Packaging;
using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Placement;
using SolidWorks.Interop.sldworks;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>Final status of one end-to-end component synchronization attempt.</summary>
public enum BridgeComponentSyncStatus
{
    NoOp,
    Verified,
    AppliedUnverified,
    Rejected,
    Blocked,
    Uncertain,
}

/// <summary>Inputs of one end-to-end component synchronization.</summary>
public sealed record BridgeComponentSyncRequest(
    string ComponentId,
    int BodyOrdinal,
    string AssemblyPath,
    string PackagePath,
    PackageReadResult Package,
    SolidWorksImportPlan ImportPlan,
    SolidWorksPlacementPlan PlacementPlan,
    IReadOnlyList<SolidWorksAssemblyComponentSnapshot>? ActualComponents,
    string? BaselineError = null,
    IReadOnlyList<string>? InspectionWarnings = null,
    ISldWorks? SolidWorks = null,
    SolidWorksPlacedBoardOccurrence? Board = null,
    Func<string, PackageReadResult, SolidWorksImportPlan, SolidWorksPlacementPlan,
        SolidWorksPlacedBoardOccurrence?, string?, SolidWorksAssemblySyncResult>? Executor = null,
    string? JournalDirectory = null,
    BridgeGeometryPreparationScheduler? PreparationScheduler = null,
    BridgeSyncPreviewReport? SavedPreview = null);

/// <summary>
/// Operator-facing result of one end-to-end component sync: before, expected, applied and deviations.
/// A preview or preparation alone is never reported as a successful synchronization.
/// </summary>
public sealed record BridgeComponentSyncResult(
    BridgeComponentSyncStatus Status,
    string ComponentId,
    int BodyOrdinal,
    string? PreviewId,
    string? ExecutionId,
    string Classification,
    string Action,
    string? BeforeState,
    string? ExpectedState,
    string? AppliedState,
    bool Verified,
    IReadOnlyList<string> Deviations,
    IReadOnlyList<string> Diagnostics,
    BridgeIncrementalPlan Plan,
    BridgeSyncPreviewReport? Preview,
    BridgeSyncApplyResult? ApplyResult);

/// <summary>
/// Vertical slice: one component from the confirmed Altium package state through preview, dependency
/// validation, preparation, sequential CAD apply, journal/checkpoint and verification. It orchestrates
/// the existing services and never creates a second mutation engine.
/// </summary>
public sealed class BridgeComponentSyncScenario
{
    public BridgeComponentSyncResult Sync(BridgeComponentSyncRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Package);
        ArgumentNullException.ThrowIfNull(request.ImportPlan);
        ArgumentNullException.ThrowIfNull(request.PlacementPlan);

        var diagnostics = new List<string>();
        var deviations = new List<string>();
        var statePath = BridgeAssemblyState.SidePathFor(request.AssemblyPath);
        var state = BridgeAssemblyStateStore.TryLoad(statePath, out var stateError);
        if (state is null)
        {
            return Result(
                BridgeComponentSyncStatus.Rejected, request, null, null, "unavailable", "none",
                null, null, null, false, deviations,
                diagnostics.Append(stateError).ToArray(), null, null, null);
        }

        var actual = request.ActualComponents ?? Array.Empty<SolidWorksAssemblyComponentSnapshot>();
        var plan = BridgeIncrementalSyncPlanner.Build(
            state,
            request.PlacementPlan.Requests,
            actual,
            request.Package.Models,
            ArtifactHashes(request.Package, request.PackagePath));
        var decision = plan.Decisions.FirstOrDefault(item =>
            string.Equals(item.ComponentId, request.ComponentId, StringComparison.Ordinal)
            && item.BodyOrdinal == request.BodyOrdinal);
        if (decision is null)
        {
            return Result(
                BridgeComponentSyncStatus.Blocked, request, null, null, "absent", "none",
                DescribeEntity(state, request), null, null, false, deviations,
                diagnostics.Append("The component is not part of the package inventory.").ToArray(),
                plan, null, null);
        }

        var before = DescribeEntity(state, request);
        var expected = DescribeRequest(request);
        if (decision.Classification is BridgeIncrementalClassification.IdentityUnresolved
            or BridgeIncrementalClassification.Conflict
            || decision.Action is BridgeIncrementalAction.Block or BridgeIncrementalAction.Conflict)
        {
            return Result(
                BridgeComponentSyncStatus.Blocked, request, null, null,
                decision.Classification.ToString(), decision.Action.ToString(),
                before, expected, null, false, deviations,
                diagnostics.Append("The component identity is not proven: " + decision.ReasonCode).ToArray(),
                plan, null, null);
        }

        if (plan.IdentityUnresolved > 0 || plan.Conflicts > 0)
        {
            diagnostics.Add("The incremental plan contains unresolved identity or conflicts.");
            return Result(
                BridgeComponentSyncStatus.Blocked, request, null, null,
                decision.Classification.ToString(), decision.Action.ToString(),
                before, expected, null, false, deviations, diagnostics, plan, null, null);
        }

        if (decision.Action == BridgeIncrementalAction.NoOp)
        {
            return Result(
                BridgeComponentSyncStatus.NoOp, request, null, null,
                decision.Classification.ToString(), decision.Action.ToString(),
                before, expected, before, true, deviations,
                diagnostics.Append("No change is required; no CAD operation was performed.").ToArray(),
                plan, null, null);
        }

        var preview = request.SavedPreview ?? new BridgeSyncPreviewService().Preview(
            request.AssemblyPath,
            request.PackagePath,
            request.Package,
            request.ImportPlan,
            request.PlacementPlan,
            request.ActualComponents,
            request.BaselineError,
            request.InspectionWarnings);
        if (!preview.CanApply)
        {
            diagnostics.Add("The preview is not applicable: " + preview.Reason);
            return Result(
                BridgeComponentSyncStatus.Rejected, request, preview.PreviewId, null,
                decision.Classification.ToString(), decision.Action.ToString(),
                before, expected, null, false, deviations, diagnostics, plan, preview, null);
        }

        var targetComponent = preview.Components.FirstOrDefault(item =>
            string.Equals(item.ComponentId, request.ComponentId, StringComparison.Ordinal)
            && item.BodyOrdinal == request.BodyOrdinal);
        if (targetComponent is null
            || targetComponent.Ownership.StartsWith("unproven", StringComparison.OrdinalIgnoreCase)
            || targetComponent.Ownership.StartsWith("unrecorded", StringComparison.OrdinalIgnoreCase))
        {
            diagnostics.Add("The preview does not prove Bridge ownership for the component.");
            return Result(
                BridgeComponentSyncStatus.Blocked, request, preview.PreviewId, null,
                decision.Classification.ToString(), decision.Action.ToString(),
                before, expected, null, false, deviations, diagnostics, plan, preview, null);
        }

        var applyResult = new BridgeSyncApplyService().Apply(
            preview,
            request.AssemblyPath,
            request.Package,
            request.ImportPlan,
            request.PlacementPlan,
            request.ActualComponents,
            request.BaselineError,
            request.InspectionWarnings,
            request.SolidWorks,
            request.Board,
            request.Executor,
            request.JournalDirectory,
            request.PreparationScheduler);

        var stateAfter = BridgeAssemblyStateStore.TryLoad(statePath, out var afterError);
        if (stateAfter is null)
        {
            return Result(
                BridgeComponentSyncStatus.Uncertain, request, preview.PreviewId, applyResult.ExecutionId,
                decision.Classification.ToString(), decision.Action.ToString(),
                before, expected, null, false, deviations,
                diagnostics.Append(afterError).ToArray(), plan, preview, applyResult);
        }

        var appliedEntity = stateAfter.Entities.FirstOrDefault(item =>
            string.Equals(item.ComponentId, request.ComponentId, StringComparison.Ordinal)
            && item.BodyOrdinal == request.BodyOrdinal);
        var applied = appliedEntity is null
            ? null
            : "part=" + appliedEntity.NativePartFileName + ";placement=" +
              DescribeTransform(appliedEntity.AppliedTransform);
        if (appliedEntity is not null)
        {
            var requestPart = Path.GetFileName(request.PlacementPlan.Requests
                .First(item => string.Equals(item.ComponentId, request.ComponentId, StringComparison.Ordinal)
                    && item.BodyOrdinal == request.BodyOrdinal).NativePartPath);
            if (!string.Equals(appliedEntity.NativePartFileName, requestPart, StringComparison.OrdinalIgnoreCase))
                deviations.Add("Applied geometry does not match the package part.");
            var requestTransform = request.PlacementPlan.Requests
                .First(item => string.Equals(item.ComponentId, request.ComponentId, StringComparison.Ordinal)
                    && item.BodyOrdinal == request.BodyOrdinal).Transform;
            if (!SolidWorksAssemblySyncPlanner.TransformMatches(appliedEntity.AppliedTransform, requestTransform))
                deviations.Add("Applied placement does not match the requested transform.");
        }

        var identityMatches = stateAfter.AppliedPreviewId is not null
                              && string.Equals(stateAfter.AppliedPreviewId, preview.PreviewId, StringComparison.Ordinal);
        var verified = applyResult.Status == BridgeSyncApplyStatus.Verified
                       && identityMatches
                       && deviations.Count == 0;
        diagnostics.AddRange(applyResult.BlockingReasons.Select(item => "apply: " + item));
        diagnostics.AddRange(applyResult.Warnings.Select(item => "warning: " + item));

        var status = verified
            ? BridgeComponentSyncStatus.Verified
            : applyResult.Status switch
            {
                BridgeSyncApplyStatus.Rejected => BridgeComponentSyncStatus.Rejected,
                BridgeSyncApplyStatus.Uncertain => BridgeComponentSyncStatus.Uncertain,
                BridgeSyncApplyStatus.Applied => BridgeComponentSyncStatus.AppliedUnverified,
                _ => BridgeComponentSyncStatus.Uncertain,
            };

        return Result(
            status, request, preview.PreviewId, applyResult.ExecutionId,
            decision.Classification.ToString(), decision.Action.ToString(),
            before, expected, applied, verified, deviations, diagnostics, plan, preview, applyResult);
    }

    private static BridgeComponentSyncResult Result(
        BridgeComponentSyncStatus status,
        BridgeComponentSyncRequest request,
        string? previewId,
        string? executionId,
        string classification,
        string action,
        string? before,
        string? expected,
        string? applied,
        bool verified,
        IReadOnlyList<string> deviations,
        IReadOnlyList<string> diagnostics,
        BridgeIncrementalPlan? plan,
        BridgeSyncPreviewReport? preview,
        BridgeSyncApplyResult? applyResult) =>
        new(
            status,
            request.ComponentId,
            request.BodyOrdinal,
            previewId,
            executionId,
            classification,
            action,
            before,
            expected,
            applied,
            verified,
            deviations,
            diagnostics,
            plan ?? EmptyPlan,
            preview,
            applyResult);

    private static readonly BridgeIncrementalPlan EmptyPlan = new(
        Array.Empty<BridgeIncrementalDecision>(), 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        string.Empty, string.Empty, string.Empty, false);

    private static string? DescribeEntity(BridgeAssemblyState state, BridgeComponentSyncRequest request)
    {
        var entity = state.Entities.FirstOrDefault(item =>
            string.Equals(item.ComponentId, request.ComponentId, StringComparison.Ordinal)
            && item.BodyOrdinal == request.BodyOrdinal);
        return entity is null
            ? null
            : "part=" + entity.NativePartFileName + ";placement=" + DescribeTransform(entity.AppliedTransform);
    }

    private static string? DescribeRequest(BridgeComponentSyncRequest request)
    {
        var placement = request.PlacementPlan.Requests.FirstOrDefault(item =>
            string.Equals(item.ComponentId, request.ComponentId, StringComparison.Ordinal)
            && item.BodyOrdinal == request.BodyOrdinal);
        return placement is null
            ? null
            : "part=" + Path.GetFileName(placement.NativePartPath) + ";placement=" +
              DescribeTransform(placement.Transform);
    }

    private static string DescribeTransform(Matrix4x4D transform) =>
        string.Join(
            ",",
            new[]
            {
                transform[0, 3], transform[1, 3], transform[2, 3],
                transform[0, 0], transform[0, 1], transform[0, 2],
            }.Select(value => value.ToString("R", CultureInfo.InvariantCulture)));

    private static IReadOnlyDictionary<string, string> ArtifactHashes(
        PackageReadResult package,
        string packagePath)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (package.Manifest?.Files is null)
            return map;
        foreach (var file in package.Manifest.Files)
            map[Path.GetFullPath(Path.Combine(packagePath, file.Path))] = file.Sha256;
        return map;
    }
}
