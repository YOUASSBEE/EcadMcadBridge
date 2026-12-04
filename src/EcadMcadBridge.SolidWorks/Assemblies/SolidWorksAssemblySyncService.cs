using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using EcadMcadBridge.Core.Packaging;
using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Interop;
using EcadMcadBridge.SolidWorks.Placement;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>Operator-facing result of a repeat import into an existing bridge assembly.</summary>
public sealed record SolidWorksAssemblySyncResult(
    string AssemblyPath,
    string Status,
    bool Success,
    int Updated,
    int Added,
    int MarkedStale,
    int Skipped,
    int Conflicts,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<SolidWorksDiagnostic> Diagnostics,
    SolidWorksDocumentLifecycle Lifecycle,
    BridgeSyncSummary? ChangeSummary = null,
    SolidWorksSyncMetrics? Metrics = null);

/// <summary>
/// Phase timings and work counters for one assembly synchronization. The counters prove that the
/// bounded Part groups are executed with one final assembly save: parts are opened once per group,
/// released after their occurrences are inserted, and the assembly is saved and reopened once for
/// verification.
/// </summary>
public sealed record SolidWorksSyncMetrics(
    int Occurrences,
    int UniqueParts,
    int PartGroups,
    int PartOpens,
    int PartCloses,
    int ReusedPartOccurrences,
    int AssemblySaves,
    int AssemblyReopens,
    int Rebuilds,
    long OpenAssemblyMs,
    long PartLoadMs,
    long InsertionMs,
    long SaveMs,
    long VerifyMs,
    long TotalMs,
    SolidWorksInsertionMetrics? Insertion = null,
    SolidWorksPartLoadMetrics? PartLoading = null,
    SolidWorksVerificationMetrics? Verification = null);

/// <summary>Final Save/reopen verification decomposition for one synchronization.</summary>
public sealed record SolidWorksVerificationMetrics(
    long CloseBeforeReopenMs,
    long OpenMs,
    long TrackMs,
    long ReadComponentsMs,
    long IdLookupMs,
    long StateVerifyMs,
    long CloseAfterMs,
    long TotalMs,
    int Occurrences,
    int GetComponentByIdCalls,
    int GetIdCalls,
    int GetComponentsCalls,
    int GetDocumentsCalls,
    int PathReads,
    int TransformReads);

/// <summary>How live occurrence names are handled after insertion.</summary>
public enum SolidWorksOccurrenceNaming
{
    /// <summary>Copy the Bridge occurrence name into the SOLIDWORKS component feature.</summary>
    Rename,

    /// <summary>Keep the native Part name; identity remains the component ID.</summary>
    IdentityOnly,
}

/// <summary>How unique native Parts are loaded before occurrences are inserted.</summary>
public enum SolidWorksPartLoadMode
{
    /// <summary>Open every unique Part with <c>OpenDoc6</c> and activate the assembly per group.</summary>
    Preload,

    /// <summary>Let the documented insertion call load the Part, without an explicit open/activate.</summary>
    Implicit,
}

/// <summary>How the assembly document is opened for planning and verification.</summary>
public enum SolidWorksAssemblyOpenMode
{
    /// <summary>Normal silent open; component documents load as SOLIDWORKS decides.</summary>
    Default,

    /// <summary>Silent open with <c>swOpenDocOptions_LoadLightweight</c>.</summary>
    Lightweight,
}

/// <summary>Part-document lifecycle work for one synchronization.</summary>
public sealed record SolidWorksPartLoadMetrics(
    string Mode,
    int OpenCalls,
    int ActivateCalls,
    int CloseCalls,
    int TrackedDocuments,
    long OpenMs,
    long ActivateMs,
    long CloseMs,
    long TrackMs);

/// <summary>Per-occurrence insertion work, so a benchmark can separate COM costs.</summary>
public sealed record SolidWorksInsertionSample(
    string OccurrenceName,
    string Action,
    long InsertMs,
    long TransformMs,
    long IdentityMs,
    long RenameMs);

/// <summary>
/// Insertion work for one synchronization: documented insertion API, COM call counts and time
/// spent in insertion, transform application, identity read and occurrence naming.
/// </summary>
public sealed record SolidWorksInsertionMetrics(
    string Strategy,
    int AddComponentCalls,
    int BatchAddCalls,
    int TransformCalls,
    int IdentityReadCalls,
    int RenameCalls,
    long AddComponentMs,
    long BatchAddMs,
    long TransformMs,
    long IdentityReadMs,
    long RenameMs,
    IReadOnlyList<SolidWorksInsertionSample> Samples);

/// <summary>Documented SOLIDWORKS insertion path used for new occurrences.</summary>
public enum SolidWorksInsertionStrategy
{
    /// <summary>One <c>IAssemblyDoc.AddComponent5</c> plus one solve per occurrence.</summary>
    Sequential,

    /// <summary>One <c>IAssemblyDoc.AddComponents3</c> call per unique native Part.</summary>
    Batched,
}

/// <summary>Actual progress emitted by the assembly synchronization service.</summary>
public sealed record SolidWorksSyncProgress(
    string Stage,
    string? ComponentId,
    string? OccurrenceName,
    int Completed,
    int Total,
    string? Message);

/// <summary>
/// Applies a deterministic repeat-import plan to an assembly whose Bridge ownership state file
/// is present. The assembly is opened, changed in place and saved; it is never recreated and
/// no component is deleted.
/// </summary>
public sealed class SolidWorksAssemblySyncService
{
    private readonly ISldWorks _solidWorks;
    private readonly int _maxOpenParts;
    private readonly SolidWorksInsertionStrategy _insertionStrategy;
    private readonly SolidWorksOccurrenceNaming _occurrenceNaming;
    private readonly SolidWorksPartLoadMode _partLoadMode;
    private readonly SolidWorksAssemblyOpenMode _assemblyOpenMode;

    public SolidWorksAssemblySyncService(
        ISldWorks solidWorks,
        int maxOpenParts = SolidWorksPartGroupPlanner.DefaultMaxOpenParts,
        SolidWorksInsertionStrategy insertionStrategy = SolidWorksInsertionStrategy.Batched,
        SolidWorksOccurrenceNaming occurrenceNaming = SolidWorksOccurrenceNaming.IdentityOnly,
        SolidWorksPartLoadMode partLoadMode = SolidWorksPartLoadMode.Implicit,
        SolidWorksAssemblyOpenMode assemblyOpenMode = SolidWorksAssemblyOpenMode.Default)
    {
        _solidWorks = solidWorks ?? throw new ArgumentNullException(nameof(solidWorks));
        _maxOpenParts = Math.Max(1, maxOpenParts);
        _insertionStrategy = insertionStrategy;
        _occurrenceNaming = occurrenceNaming;
        _partLoadMode = partLoadMode;
        _assemblyOpenMode = assemblyOpenMode;
    }

    private int AssemblyOpenOptions =>
        _assemblyOpenMode == SolidWorksAssemblyOpenMode.Lightweight
            ? (int)swOpenDocOptions_e.swOpenDocOptions_Silent
              | (int)swOpenDocOptions_e.swOpenDocOptions_LoadLightweight
            : (int)swOpenDocOptions_e.swOpenDocOptions_Silent;

    public SolidWorksAssemblySyncResult Sync(
        string assemblyPath,
        PackageReadResult package,
        SolidWorksImportPlan importPlan,
        SolidWorksPlacementPlan placementPlan,
        SolidWorksPlacedBoardOccurrence? board = null,
        string? appliedPreviewId = null,
        IReadOnlyList<string>? excludedDesignators = null,
        Action<SolidWorksSyncProgress>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(importPlan);
        ArgumentNullException.ThrowIfNull(placementPlan);

        var diagnostics = new List<SolidWorksDiagnostic>();
        var warnings = new List<string>();
        var path = string.Empty;
        var statePath = string.Empty;
        BridgeSyncHistoryEntry? journalEntry = null;
        BridgeAssemblyState? journalState = null;
        ModelDoc2? document = null;
        var appliedUpdated = 0;
        var appliedAdded = 0;
        var assemblySaved = false;
        var stateCommitted = false;
        var verificationFailed = false;
        var totalWatch = Stopwatch.StartNew();
        var phaseWatch = new Stopwatch();
        long openAssemblyMs = 0;
        long partLoadMs = 0;
        long insertionMs = 0;
        long saveMs = 0;
        long verifyMs = 0;
        var partOpens = 0;
        var partCloses = 0;
        var assemblySaves = 0;
        var assemblyReopens = 0;
        var partGroupsCount = 0;
        var uniqueParts = 0;
        var insertion = new SolidWorksInsertionRecorder();
        var partLoad = new SolidWorksPartLoadRecorder();
        SolidWorksVerificationMetrics? verification = null;

        SolidWorksDocumentTracker tracker;
        try
        {
            tracker = SolidWorksDocumentTracker.Capture(_solidWorks);
        }
        catch (Exception ex)
        {
            diagnostics.Add(Error(
                "SW-SYNC-136",
                "documents",
                "The open-document baseline could not be captured: " + ex.GetType().Name + "."));
            return FailureWithoutTracker(path, diagnostics, warnings);
        }

        if (!tracker.BaselineAvailable)
        {
            diagnostics.Add(Error(
                "SW-SYNC-150",
                "documents",
                "The open-document baseline is " + tracker.BaselineStatus +
                "; repeat import cannot prove the target is not already open."));
            return Failure(path, diagnostics, warnings, tracker);
        }

        try
        {
            try
            {
                path = Path.GetFullPath(assemblyPath);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                diagnostics.Add(Error("SW-SYNC-101", "assembly", "Assembly path is invalid: " + ex.GetType().Name + "."));
                return Failure(path, diagnostics, warnings, tracker);
            }

            if (!package.IsSuccess)
            {
                diagnostics.Add(Error("SW-SYNC-102", "package", "The exchange package was not read successfully."));
                diagnostics.AddRange(ConvertPackageDiagnostics(package.Diagnostics));
                return Failure(path, diagnostics, warnings, tracker);
            }

            if (!importPlan.IsValid)
            {
                diagnostics.Add(Error("SW-SYNC-103", "package", "The import plan is not valid."));
                diagnostics.AddRange(importPlan.Errors);
                return Failure(path, diagnostics, warnings, tracker);
            }

            if (!placementPlan.IsValid)
            {
                diagnostics.Add(Error("SW-SYNC-104", "package", "The placement plan is not valid."));
                diagnostics.AddRange(placementPlan.Errors);
                return Failure(path, diagnostics, warnings, tracker);
            }

            if (!IsFullInventory(placementPlan))
            {
                diagnostics.Add(Error(
                    "SW-SYNC-137",
                    "package",
                    "Repeat import requires the full placement inventory; a filtered or truncated plan was supplied."));
                return Failure(path, diagnostics, warnings, tracker);
            }

            if (!File.Exists(path))
            {
                diagnostics.Add(Error("SW-SYNC-105", path, "The bridge assembly is missing."));
                return Failure(path, diagnostics, warnings, tracker);
            }

            statePath = BridgeAssemblyState.SidePathFor(path);
            var state = BridgeAssemblyStateStore.TryLoad(statePath, out var stateError);
            if (state is null)
            {
                diagnostics.Add(Error("SW-SYNC-106", statePath, stateError));
                return Failure(path, diagnostics, warnings, tracker);
            }

            if (!string.Equals(state.AssemblyFileName, Path.GetFileName(path), StringComparison.OrdinalIgnoreCase))
            {
                diagnostics.Add(Error("SW-SYNC-107", statePath, "The state file belongs to a different assembly."));
                return Failure(path, diagnostics, warnings, tracker);
            }

            if (!TryPreflightStateWrite(statePath, diagnostics))
            {
                return Failure(path, diagnostics, warnings, tracker);
            }

            if (_solidWorks.GetOpenDocument(path) is not null
                || tracker.IsBaselinePath(path))
            {
                diagnostics.Add(Error(
                    "SW-SYNC-108",
                    path,
                    "The bridge assembly is already open; its saved state cannot be confirmed."));
                return Failure(path, diagnostics, warnings, tracker);
            }

            var openErrors = 0;
            var openWarnings = 0;
            phaseWatch.Restart();
            document = _solidWorks.OpenDoc6(
                path,
                (int)swDocumentTypes_e.swDocASSEMBLY,
                AssemblyOpenOptions,
                string.Empty,
                ref openErrors,
                ref openWarnings) as ModelDoc2;
            AddLoadWarnings(diagnostics, openWarnings);
            if (HasAlreadyOpenWarning(openWarnings))
            {
                diagnostics.Add(Error(
                    "SW-SYNC-139",
                    path,
                    "The bridge assembly was already open; its saved state cannot be confirmed."));
                return Failure(path, diagnostics, warnings, tracker);
            }

            if (document is null || openErrors != 0 || document.GetType() != (int)swDocumentTypes_e.swDocASSEMBLY)
            {
                diagnostics.Add(Error("SW-SYNC-109", path, "The bridge assembly could not be opened as an assembly."));
                return Failure(path, diagnostics, warnings, tracker);
            }

            tracker.Track(document, openWarnings);
            openAssemblyMs = phaseWatch.ElapsedMilliseconds;
            var assembly = document as AssemblyDoc;
            if (assembly is null)
            {
                diagnostics.Add(Error("SW-SYNC-110", path, "AssemblyDoc is unavailable."));
                CloseAndReport(diagnostics, tracker, document);
                return Failure(path, diagnostics, warnings, tracker);
            }

            var openComponentPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var actual = ReadComponents(
                assembly,
                diagnostics,
                StateConfirmsEmptyInventory(state),
                state.Identities,
                componentPaths: openComponentPaths);
            if (actual is null || diagnostics.Any(item => item.Severity == SolidWorksDiagnosticSeverity.Error))
            {
                CloseAndReport(diagnostics, tracker, document);
                return Failure(path, diagnostics, warnings, tracker);
            }

            // Opening the assembly loaded its component documents; they are Bridge-owned for this
            // operation and must be closed again by the bounded cleanup. The paths were already
            // read from the occurrence inventory, so no second component enumeration is needed.
            tracker.TrackOpenDocuments(openComponentPaths);

            var incomplete = BridgeSyncHistory.FindIncomplete(state);
            if (incomplete is not null)
            {
                diagnostics.Add(new SolidWorksDiagnostic(
                    "SW-SYNC-151",
                    SolidWorksDiagnosticSeverity.Warning,
                    statePath,
                    "An unfinished synchronization was found after restart; it is not treated as successful."));
                var recoveryProbe = new List<SolidWorksDiagnostic>();
                var recoveredState = state with
                {
                    Entities = incomplete.After?.Entities ?? state.Entities,
                    Board = incomplete.After?.Board ?? state.Board,
                };
                if (incomplete.After is null
                    || !VerifyPersistedState(recoveredState, actual, null, recoveryProbe))
                {
                    diagnostics.Add(Error(
                        "SW-SYNC-152",
                        statePath,
                        "The unfinished synchronization does not match the saved assembly; automatic recovery is refused."));
                    CloseAndReport(diagnostics, tracker, document);
                    return Failure(
                        path,
                        diagnostics,
                        warnings,
                        tracker,
                        status: "uncertain",
                        journalState: state,
                        journalEntry: incomplete with
                        {
                            Status = BridgeSyncStatus.Uncertain,
                            ResultStatus = "uncertain",
                        },
                        journalStatePath: statePath);
                }

                var recoveredPackageId = Guid.TryParseExact(incomplete.PackageId ?? string.Empty, "D", out var parsedPackageId)
                    ? parsedPackageId
                    : (Guid?)null;
                state = recoveredState with
                {
                    ConfirmedSyncId = incomplete.SyncId,
                    ConfirmedPackageId = recoveredPackageId,
                };
                var recoveredEntry = incomplete with
                {
                    Status = BridgeSyncStatus.Verified,
                    ResultStatus = "recovered",
                    Verified = true,
                    Recovered = true,
                    After = incomplete.After,
                };
                if (!TryCommitJournal(statePath, state, recoveredEntry, diagnostics))
                {
                    CloseAndReport(diagnostics, tracker, document);
                    return Failure(path, diagnostics, warnings, tracker, status: "uncertain");
                }
            }

            var excluded = BridgeSyncExclusionPlan.Normalize(excludedDesignators);
            var occurrences = BridgeSyncExclusionPlan.EffectiveOccurrences(
                placementPlan.Requests, state, excluded);
            var plan = SolidWorksAssemblySyncPlanner.Build(occurrences, state, actual, path);
            diagnostics.AddRange(plan.Diagnostics);
            var packageId = package.Manifest?.PackageId;
            var totalMutations = plan.Updated + plan.Added;
            var completedMutations = 0;

            var requestedInventory = BridgeSyncInventory.OfRequests(
                occurrences,
                board,
                SolidWorksPlacedAssemblyService.BoardOccurrenceName);
            var detected = BridgeSyncChangeDetector.Detect(BridgeSyncInventory.Of(state), requestedInventory).ToList();
            detected.AddRange(plan.Decisions
                .Where(item => item.Action == SolidWorksSyncAction.Conflict)
                .Select(item => new BridgeSyncChange(
                    BridgeSyncChangeCategory.Conflict,
                    item.Key,
                    item.ComponentId,
                    item.BodyOrdinal,
                    item.Reason,
                    state.Entities.FirstOrDefault(entity =>
                        string.Equals(entity.OccurrenceName, item.OccurrenceName, StringComparison.Ordinal)),
                    null,
                    null,
                    null)));
            foreach (var diagnostic in plan.Diagnostics.Where(item =>
                         item.Code is "SW-SYNC-149" or "SW-SYNC-147"))
            {
                detected.Add(new BridgeSyncChange(
                    BridgeSyncChangeCategory.IdentityUnresolved,
                    diagnostic.Path,
                    null,
                    null,
                    diagnostic.Message,
                    null,
                    null,
                    null,
                    null));
            }

            var detectedEntry = BridgeSyncHistory.Create(
                packageId,
                state.ConfirmedSyncId,
                BridgeSyncInventory.Of(state),
                detected,
                DateTimeOffset.UtcNow) with
            {
                After = requestedInventory,
            };

            if (!plan.CanApply)
            {
                diagnostics.Add(Error("SW-SYNC-111", path, "Repeat import was blocked before any assembly change."));
                CloseAndReport(diagnostics, tracker, document);
                return Failure(
                    path,
                    diagnostics,
                    warnings,
                    tracker,
                    conflicts: plan.Conflicts,
                    journalState: state,
                    journalEntry: detectedEntry,
                    journalStatePath: statePath);
            }

            var boardConflict = CheckBoard(state, actual, board, diagnostics);
            if (boardConflict)
            {
                CloseAndReport(diagnostics, tracker, document);
                return Failure(
                    path,
                    diagnostics,
                    warnings,
                    tracker,
                    conflicts: 1,
                    journalState: state,
                    journalEntry: detectedEntry,
                    journalStatePath: statePath);
            }

            if (packageId is not null
                && state.ConfirmedPackageId == packageId
                && detected.All(item => item.Category == BridgeSyncChangeCategory.Preserved))
            {
                CloseAndReport(diagnostics, tracker, document);
                return new SolidWorksAssemblySyncResult(
                    path,
                    plan.Status,
                    true,
                    plan.Updated,
                    plan.Added,
                    plan.MarkedStale,
                    plan.Skipped,
                    plan.Conflicts,
                    warnings,
                    diagnostics,
                    tracker.Snapshot(),
                    BridgeSyncHistory.Summarize(state, 0, plan.Conflicts) with { NewChanges = 0 },
                    new SolidWorksSyncMetrics(
                        0, 0, 0, 0, 0, 0, 0, 0, 0,
                        openAssemblyMs, 0, 0, 0, 0, totalWatch.ElapsedMilliseconds));
            }

            var requests = occurrences.ToDictionary(
                item => SolidWorksAssemblySyncPlanner.BuildKey(item.ComponentId, item.BodyOrdinal),
                StringComparer.Ordinal);
            var partGroups = SolidWorksPartGroupPlanner.Build(
                plan.Decisions,
                requests,
                _maxOpenParts);
            partGroupsCount = partGroups.Count;
            uniqueParts = partGroups
                .SelectMany(group => group.PartPaths)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();
            var observedMax = partGroups.Count == 0
                ? 0
                : partGroups.Max(group => group.PartPaths.Count);
            var liveAdded = new Dictionary<string, Component2>(StringComparer.Ordinal);
            var appliedIds = new Dictionary<string, int>(StringComparer.Ordinal);
            var verifiedBodyParts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            diagnostics.Add(new SolidWorksDiagnostic(
                "SW-SYNC-149",
                SolidWorksDiagnosticSeverity.Info,
                "parts",
                "Bounded Part loading: limit=" + _maxOpenParts.ToString(CultureInfo.InvariantCulture) +
                " groups=" + partGroups.Count.ToString(CultureInfo.InvariantCulture) +
                " maxPartsInGroup=" + observedMax.ToString(CultureInfo.InvariantCulture) + "."));

            journalState = state;
            journalEntry = detectedEntry with
            {
                Status = BridgeSyncStatus.Planned,
                ResultStatus = "planned",
            };
            if (!TryCommitJournal(statePath, state, journalEntry, diagnostics))
            {
                CloseAndReport(diagnostics, tracker, document);
                return Failure(path, diagnostics, warnings, tracker);
            }

            for (var groupIndex = 0; groupIndex < partGroups.Count; groupIndex++)
            {
                var group = partGroups[groupIndex];
                progress?.Invoke(new SolidWorksSyncProgress(
                    "part-group", null, null, groupIndex + 1, partGroups.Count,
                    _partLoadMode == SolidWorksPartLoadMode.Preload
                        ? "Loading " + group.PartPaths.Count.ToString(CultureInfo.InvariantCulture) +
                          " native part(s)"
                        : "Inserting " + group.Decisions.Count.ToString(CultureInfo.InvariantCulture) +
                          " occurrence(s)"));
                phaseWatch.Restart();
                if (_partLoadMode == SolidWorksPartLoadMode.Preload)
                {
                    var loaded = LoadUniqueParts(group.PartPaths, tracker, diagnostics);
                    var openMs = phaseWatch.ElapsedMilliseconds;
                    phaseWatch.Restart();
                    loaded = loaded && ActivateAssembly(document!, diagnostics);
                    var activateMs = phaseWatch.ElapsedMilliseconds;
                    partLoad.Open(group.PartPaths.Count, openMs);
                    partLoad.Activate(activateMs);
                    partLoadMs += openMs + activateMs;
                    if (!loaded)
                    {
                        if (!tracker.ComUnavailable)
                            CloseAndReport(diagnostics, tracker, document);
                        return Failure(
                            path,
                            diagnostics,
                            warnings,
                            tracker,
                            appliedUpdated,
                            appliedAdded,
                            plan.MarkedStale,
                            plan.Skipped,
                            plan.Conflicts,
                            SyncFailureStatus(assemblySaved, stateCommitted, appliedUpdated + appliedAdded),
                            journalState: journalState,
                            journalEntry: journalEntry,
                            journalStatePath: statePath);
                    }

                    partOpens += group.PartPaths.Count;
                }
                else if (!VerifyPartFiles(group.PartPaths, diagnostics))
                {
                    if (!tracker.ComUnavailable)
                        CloseAndReport(diagnostics, tracker, document);
                    return Failure(
                        path,
                        diagnostics,
                        warnings,
                        tracker,
                        appliedUpdated,
                        appliedAdded,
                        plan.MarkedStale,
                        plan.Skipped,
                        plan.Conflicts,
                        SyncFailureStatus(assemblySaved, stateCommitted, appliedUpdated + appliedAdded),
                        journalState: journalState,
                        journalEntry: journalEntry,
                        journalStatePath: statePath);
                }

                phaseWatch.Restart();

                var groupComponents = new Dictionary<string, Component2>(StringComparer.Ordinal);
                var addDecisions = group.Decisions
                    .Where(item => item.Action == SolidWorksSyncAction.Add)
                    .ToArray();
                var inserted = InsertOccurrences(
                    assembly,
                    addDecisions,
                    requests,
                    groupComponents,
                    appliedIds,
                    tracker,
                    insertion,
                    diagnostics);

                appliedAdded += groupComponents.Count;
                if (!inserted)
                    break;

                foreach (var decision in addDecisions)
                {
                    completedMutations++;
                    progress?.Invoke(new SolidWorksSyncProgress(
                        "assembly-change", decision.ComponentId, decision.OccurrenceName,
                        completedMutations, totalMutations, decision.Action.ToString()));
                }

                foreach (var decision in group.Decisions.Where(item =>
                             item.Action == SolidWorksSyncAction.ReplaceGeometry))
                {
                    completedMutations++;
                    progress?.Invoke(new SolidWorksSyncProgress(
                        "assembly-change", decision.ComponentId, decision.OccurrenceName,
                        completedMutations, totalMutations, decision.Action.ToString()));
                    appliedUpdated += ReplaceGeometry(assembly, requests[decision.Key], decision, state, diagnostics);
                }

                if (groupComponents.Count != addDecisions.Length)
                    break;

                if (_occurrenceNaming == SolidWorksOccurrenceNaming.Rename)
                {
                    var renameWatch = Stopwatch.StartNew();
                    var renamed = RenameGroupComponents(assembly, groupComponents, diagnostics);
                    insertion.Rename(renameWatch.ElapsedMilliseconds);
                    if (!renamed)
                    {
                        if (!tracker.ComUnavailable)
                            CloseAndReport(diagnostics, tracker, document);
                        return Failure(
                            path,
                            diagnostics,
                            warnings,
                            tracker,
                            appliedUpdated,
                            appliedAdded,
                            plan.MarkedStale,
                            plan.Skipped,
                            plan.Conflicts,
                            SyncFailureStatus(assemblySaved, stateCommitted, appliedUpdated + appliedAdded),
                            journalState: journalState,
                            journalEntry: journalEntry,
                            journalStatePath: statePath);
                    }
                }

                foreach (var item in groupComponents)
                    liveAdded[item.Key] = item.Value;

                insertionMs += phaseWatch.ElapsedMilliseconds;
                phaseWatch.Restart();

                if (!VerifyAppliedGroup(
                        assembly,
                        group.Decisions,
                        requests,
                        state,
                        liveAdded,
                        appliedIds,
                        _occurrenceNaming == SolidWorksOccurrenceNaming.Rename,
                        verifiedBodyParts,
                        diagnostics))
                {
                    if (!tracker.ComUnavailable)
                        CloseAndReport(diagnostics, tracker, document);
                    return Failure(
                        path,
                        diagnostics,
                        warnings,
                        tracker,
                        appliedUpdated,
                        appliedAdded,
                        plan.MarkedStale,
                        plan.Skipped,
                        plan.Conflicts,
                        SyncFailureStatus(assemblySaved, stateCommitted, appliedUpdated + appliedAdded),
                        journalState: journalState,
                        journalEntry: journalEntry,
                        journalStatePath: statePath);
                }

                // The assembly is saved once after all occurrences are inserted. Closing the
                // group's Part documents keeps the open-document count bounded without the old
                // Save/Reopen per group, which multiplied rebuild and disk I/O by the group count.
                verifyMs += phaseWatch.ElapsedMilliseconds;
                var closeWatch = Stopwatch.StartNew();
                var closed = ReleasePartDocuments(group.PartPaths, diagnostics);
                partLoad.Close(closed, closeWatch.ElapsedMilliseconds);
                partCloses += closed;
                progress?.Invoke(new SolidWorksSyncProgress(
                    "part-group-completed", null, null, groupIndex + 1, partGroups.Count,
                    "Native part group released"));
            }

            var applied = appliedUpdated + appliedAdded;
            if (_partLoadMode == SolidWorksPartLoadMode.Implicit
                && partGroups.Count > 0)
            {
                // Parts loaded by the insertion call stay referenced by the assembly even after
                // CloseDoc. One ownership snapshot after all groups lets cleanup close exactly
                // those documents; taking it per group scales with the growing document list.
                var trackWatch = Stopwatch.StartNew();
                var tracked = tracker.TrackOpenDocuments(
                    partGroups
                        .SelectMany(group => group.PartPaths)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToArray());
                partLoad.Track(tracked, trackWatch.ElapsedMilliseconds);
            }

            if (applied > 0 && journalEntry is not null && journalState is not null)
            {
                journalEntry = journalEntry with
                {
                    Status = BridgeSyncStatus.Applied,
                    ResultStatus = "applied",
                };
                TryCommitJournal(statePath, journalState, journalEntry, diagnostics);
            }

            var expectedMutations = plan.Updated + plan.Added;
            if (applied != expectedMutations)
            {
                diagnostics.Add(Error(
                    "SW-SYNC-112",
                    path,
                    "Only " + applied.ToString(CultureInfo.InvariantCulture) + " of " +
                    expectedMutations.ToString(CultureInfo.InvariantCulture) + " mutation(s) were applied."));
                CloseAndReport(diagnostics, tracker, document);
                return Failure(
                    path,
                    diagnostics,
                    warnings,
                    tracker,
                    appliedUpdated,
                    appliedAdded,
                    plan.MarkedStale,
                    plan.Skipped,
                    plan.Conflicts,
                    SyncFailureStatus(assemblySaved, stateCommitted, applied),
                    journalState: journalState,
                    journalEntry: journalEntry,
                    journalStatePath: statePath);
            }

            var saveErrors = 0;
            var saveWarnings = 0;
            phaseWatch.Restart();
            var saved = document!.Save3(
                (int)swSaveAsOptions_e.swSaveAsOptions_Silent,
                ref saveErrors,
                ref saveWarnings);
            saveMs += phaseWatch.ElapsedMilliseconds;
            assemblySaves++;
            AddSaveWarnings(diagnostics, saveWarnings);
            if (!SolidWorksFileGuard.IsSaveSuccessful(saved, saveErrors, path))
            {
                diagnostics.Add(Error(
                    "SW-SYNC-113",
                    path,
                    "Saving the synchronized assembly failed (errors=" +
                    saveErrors.ToString(CultureInfo.InvariantCulture) + ")."));
                CloseAndReport(diagnostics, tracker, document);
                return Failure(
                    path,
                    diagnostics,
                    warnings,
                    tracker,
                    appliedUpdated,
                    appliedAdded,
                    plan.MarkedStale,
                    plan.Skipped,
                    plan.Conflicts,
                    SyncFailureStatus(assemblySaved, stateCommitted, applied),
                    journalState: journalState,
                    journalEntry: journalEntry,
                    journalStatePath: statePath);
            }

            assemblySaved = true;
            var nextState = BuildNextState(state, plan, requests);
            var identities = BuildIdentities(
                nextState,
                plan,
                requests,
                appliedIds,
                journalEntry?.SyncId ?? string.Empty,
                diagnostics);
            if (identities is null)
            {
                CloseAndReport(diagnostics, tracker, document);
                return Failure(
                    path,
                    diagnostics,
                    warnings,
                    tracker,
                    appliedUpdated,
                    appliedAdded,
                    plan.MarkedStale,
                    plan.Skipped,
                    plan.Conflicts,
                    SyncFailureStatus(assemblySaved, stateCommitted, appliedUpdated + appliedAdded),
                    journalState: journalState,
                    journalEntry: journalEntry,
                    journalStatePath: statePath);
            }

            nextState = nextState with
            {
                IdentitySchemaVersion = BridgeOccurrenceIdentityCatalog.CurrentSchemaVersion,
                Identities = identities,
            };

            var verifyWatch = new Stopwatch();
            var verifyCalls = new SolidWorksComCallCounter();
            verifyWatch.Start();
            CloseAndReport(diagnostics, tracker, document);
            document = null;
            var closeBeforeReopenMs = verifyWatch.ElapsedMilliseconds;

            verifyWatch.Restart();
            var reopenErrors = 0;
            var reopenWarnings = 0;
            assemblyReopens++;
            document = _solidWorks.OpenDoc6(
                path,
                (int)swDocumentTypes_e.swDocASSEMBLY,
                AssemblyOpenOptions,
                string.Empty,
                ref reopenErrors,
                ref reopenWarnings) as ModelDoc2;
            AddLoadWarnings(diagnostics, reopenWarnings);
            var reopenOpenMs = verifyWatch.ElapsedMilliseconds;
            if (HasAlreadyOpenWarning(reopenWarnings))
            {
                diagnostics.Add(Error(
                    "SW-SYNC-139",
                    path,
                    "The saved assembly was already open during verification."));
                verificationFailed = true;
                CloseAndReport(diagnostics, tracker, document);
                return Failure(
                    path,
                    diagnostics,
                    warnings,
                    tracker,
                    appliedUpdated,
                    appliedAdded,
                    plan.MarkedStale,
                    plan.Skipped,
                    plan.Conflicts,
                    SyncFailureStatus(assemblySaved, stateCommitted, applied, verificationFailed),
                    journalState: journalState,
                    journalEntry: journalEntry,
                    journalStatePath: statePath);
            }

            if (document is null
                || reopenErrors != 0
                || document.GetType() != (int)swDocumentTypes_e.swDocASSEMBLY
                || document is not AssemblyDoc reopenedAssembly)
            {
                diagnostics.Add(Error(
                    "SW-SYNC-144",
                    path,
                    "The saved assembly could not be reopened for verification."));
                verificationFailed = true;
                CloseAndReport(diagnostics, tracker, document);
                return Failure(
                    path,
                    diagnostics,
                    warnings,
                    tracker,
                    appliedUpdated,
                    appliedAdded,
                    plan.MarkedStale,
                    plan.Skipped,
                    plan.Conflicts,
                    SyncFailureStatus(assemblySaved, stateCommitted, applied, verificationFailed),
                    journalState: journalState,
                    journalEntry: journalEntry,
                    journalStatePath: statePath);
            }

            verifyWatch.Restart();
            tracker.Track(document, reopenWarnings);
            var trackReopenedMs = verifyWatch.ElapsedMilliseconds;

            var reopenedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var enumeratedById = new Dictionary<int, Component2>();
            verifyWatch.Restart();
            var reopenedActual = ReadComponents(
                reopenedAssembly,
                diagnostics,
                identities: nextState.Identities,
                calls: verifyCalls,
                verificationOnly: true,
                componentPaths: reopenedPaths,
                componentsById: enumeratedById);
            var readComponentsMs = verifyWatch.ElapsedMilliseconds;

            verifyWatch.Restart();
            tracker.TrackOpenDocuments(reopenedPaths);
            trackReopenedMs += verifyWatch.ElapsedMilliseconds;

            verifyWatch.Restart();
            var identifiersResolved = VerifyComponentIdLookup(
                reopenedAssembly,
                nextState.Identities,
                enumeratedById,
                diagnostics,
                verifyCalls);
            var idLookupMs = verifyWatch.ElapsedMilliseconds;

            verifyWatch.Restart();
            var persistedStateVerified = reopenedActual is not null
                && identifiersResolved
                && !diagnostics.Any(item => item.Severity == SolidWorksDiagnosticSeverity.Error)
                && VerifyPersistedState(nextState, reopenedActual, board, diagnostics);
            var stateVerifyMs = verifyWatch.ElapsedMilliseconds;
            if (!persistedStateVerified)
            {
                if (!diagnostics.Any(item => item.Code == "SW-SYNC-142"))
                {
                    diagnostics.Add(Error(
                        "SW-SYNC-142",
                        path,
                        "The saved assembly does not match the expected bridge ownership state."));
                }

                verificationFailed = true;
                CloseAndReport(diagnostics, tracker, document);
                return Failure(
                    path,
                    diagnostics,
                    warnings,
                    tracker,
                    appliedUpdated,
                    appliedAdded,
                    plan.MarkedStale,
                    plan.Skipped,
                    plan.Conflicts,
                    SyncFailureStatus(assemblySaved, stateCommitted, applied, verificationFailed),
                    journalState: journalState,
                    journalEntry: journalEntry,
                    journalStatePath: statePath);
            }

            verifyWatch.Restart();
            CloseAndReport(diagnostics, tracker, document);
            document = null;
            var closeAfterMs = verifyWatch.ElapsedMilliseconds;
            var verificationTotalMs = closeBeforeReopenMs
                + reopenOpenMs + trackReopenedMs + readComponentsMs + idLookupMs
                + stateVerifyMs + closeAfterMs;
            verifyMs += verificationTotalMs;
            verification = new SolidWorksVerificationMetrics(
                closeBeforeReopenMs,
                reopenOpenMs,
                trackReopenedMs,
                readComponentsMs,
                idLookupMs,
                stateVerifyMs,
                closeAfterMs,
                verificationTotalMs,
                nextState.Identities.Count,
                verifyCalls.GetComponentByIdCalls,
                verifyCalls.GetIdCalls,
                verifyCalls.GetComponentsCalls,
                tracker.SnapshotReads,
                verifyCalls.PathReads,
                verifyCalls.TransformReads);

            warnings.AddRange(plan.Diagnostics
                .Where(item => item.Severity == SolidWorksDiagnosticSeverity.Warning)
                .Select(item => item.Message));
            warnings.AddRange(tracker.Warnings);

            var assemblyVerified = !diagnostics.Any(item =>
                item.Severity == SolidWorksDiagnosticSeverity.Error
                && item.Code is not ("SW-SYNC-CLEANUP-STATUS" or "SW-SYNC-CLEANUP-EXCEPTION"));
            var cleanupVerified = tracker.CleanupStatus == SolidWorksCleanupStatus.Verified;
            var success = assemblyVerified && cleanupVerified;
            if (!success && assemblyVerified && !diagnostics.Any(item => item.Code == "SW-SYNC-CLEANUP-STATUS"))
            {
                diagnostics.Add(Error(
                    "SW-SYNC-CLEANUP-STATUS",
                    "documents",
                    "Document cleanup is " + tracker.CleanupStatus + "; repeat import cannot be considered successful."));
            }

            if (journalEntry is null || journalState is null)
            {
                diagnostics.Add(Error(
                    "SW-SYNC-145",
                    statePath,
                    "The synchronization journal entry is missing after verification."));
                return Failure(path, diagnostics, warnings, tracker);
            }

            var verifiedEntry = journalEntry with
            {
                Status = BridgeSyncStatus.Verified,
                ResultStatus = success ? plan.Status : "failed",
                Verified = assemblyVerified,
                After = BridgeSyncInventory.Of(nextState),
            };
            var verifiedState = string.IsNullOrWhiteSpace(appliedPreviewId)
                ? nextState
                : nextState with { AppliedPreviewId = appliedPreviewId };
            if (!TryCommitJournal(statePath, verifiedState, verifiedEntry, diagnostics))
            {
                diagnostics.Add(Error(
                    "SW-SYNC-114",
                    statePath,
                    "The assembly was saved but its bridge state and journal could not be updated."));
                return Failure(
                    path,
                    diagnostics,
                    warnings,
                    tracker,
                    appliedUpdated,
                    appliedAdded,
                    plan.MarkedStale,
                    plan.Skipped,
                    plan.Conflicts,
                    SyncFailureStatus(assemblySaved, stateCommitted, applied),
                    journalState: journalState,
                    journalEntry: journalEntry,
                    journalStatePath: statePath);
            }

            stateCommitted = true;
            var committedState = verifiedState with
            {
                History = BridgeSyncHistory.Replace(journalState.History, verifiedEntry),
                ActiveSyncId = null,
                ConfirmedSyncId = verifiedEntry.SyncId,
                ConfirmedPackageId = packageId,
            };
            progress?.Invoke(new SolidWorksSyncProgress(
                "save-reopen", null, null, completedMutations, totalMutations,
                success ? "Verified" : "Not verified"));
            progress?.Invoke(new SolidWorksSyncProgress(
                "final", null, null, completedMutations, totalMutations,
                success ? "Passed" : "Failed"));
            var metrics = new SolidWorksSyncMetrics(
                applied,
                uniqueParts,
                partGroupsCount,
                partOpens,
                partCloses,
                Math.Max(0, applied - uniqueParts),
                assemblySaves,
                assemblyReopens,
                0,
                openAssemblyMs,
                partLoadMs,
                insertionMs,
                saveMs,
                verifyMs,
                totalWatch.ElapsedMilliseconds,
                insertion.Build(_insertionStrategy.ToString()),
                partLoad.Build(_partLoadMode.ToString()),
                verification);
            return new SolidWorksAssemblySyncResult(
                path,
                success ? plan.Status : "failed",
                success,
                plan.Updated,
                plan.Added,
                plan.MarkedStale,
                plan.Skipped,
                plan.Conflicts,
                warnings,
                diagnostics,
                tracker.Snapshot(),
                BridgeSyncHistory.Summarize(committedState, applied, plan.Conflicts),
                metrics);
        }
        catch (Exception ex)
        {
            diagnostics.Add(Error(
                "SW-SYNC-136",
                path,
                "Repeat import failed unexpectedly: " + ex.GetType().Name + "."));
            if (SolidWorksComFailure.IsUnavailable(ex) || tracker.ComUnavailable)
            {
                diagnostics.Add(Error(
                    "SW-SYNC-146",
                    "documents",
                    "SOLIDWORKS COM/RPC became unavailable; no further document cleanup was attempted."));
            }
            else
            {
                try
                {
                    CloseAndReport(diagnostics, tracker, document);
                }
                catch (Exception cleanupEx)
                {
                    diagnostics.Add(Error(
                        "SW-SYNC-CLEANUP-EXCEPTION",
                        "documents",
                        "Document cleanup failed during exception handling: " + cleanupEx.GetType().Name + "."));
                }
            }

            return Failure(
                path,
                diagnostics,
                warnings,
                tracker,
                appliedUpdated,
                appliedAdded,
                status: SyncFailureStatus(
                    assemblySaved,
                    stateCommitted,
                    appliedUpdated + appliedAdded,
                    verificationFailed),
                journalState: journalState,
                journalEntry: journalEntry,
                journalStatePath: statePath);
        }
    }

    internal static string SyncFailureStatus(
        bool assemblySaved,
        bool stateCommitted,
        int appliedMutations,
        bool verificationFailed = false)
    {
        if (stateCommitted)
            return "failed";
        if (verificationFailed)
            return "verification_failed";
        if (assemblySaved)
            return "state_update_required";
        return appliedMutations > 0 ? "uncertain" : "failed";
    }

    internal static bool IsFullInventory(SolidWorksPlacementPlan placementPlan) =>
        placementPlan.RequestedDesignators.Count == 0
        && placementPlan.MissingDesignators.Count == 0
        && placementPlan.Requests.Count == placementPlan.SupportedBodyReferences;

    /// <summary>
    /// SOLIDWORKS reports null from GetComponents for an empty assembly. Only a state whose confirmed
    /// history proves an empty baseline may turn that result into an empty inventory.
    /// </summary>
    internal static bool StateConfirmsEmptyInventory(BridgeAssemblyState state) =>
        state.Entities.Count == 0
        && state.Board is null
        && state.ConfirmedSyncId is not null
        && state.History.Any(item =>
            item.SyncId == state.ConfirmedSyncId
            && item.Verified
            && item.After is { Entities.Count: 0, Board: null });

    internal static bool VerifyPersistedState(
        BridgeAssemblyState expected,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot> actual,
        SolidWorksPlacedBoardOccurrence? requestedBoard,
        List<SolidWorksDiagnostic> diagnostics)
    {
        var expectedCount = expected.Entities.Count + (expected.Board is null ? 0 : 1);
        if (actual.Count != expectedCount)
        {
            diagnostics.Add(Error(
                "SW-SYNC-142",
                "assembly",
                "Reopened assembly has " + actual.Count.ToString(CultureInfo.InvariantCulture) +
                " occurrences; " + expectedCount.ToString(CultureInfo.InvariantCulture) + " were expected."));
            return false;
        }

        var hasIdentityMap = expected.Identities.Count > 0;
        var byId = new Dictionary<int, SolidWorksAssemblyComponentSnapshot>();
        var byName = new Dictionary<string, SolidWorksAssemblyComponentSnapshot>(StringComparer.Ordinal);
        foreach (var component in actual)
        {
            if (component.SolidWorksComponentId > 0 && !byId.TryAdd(component.SolidWorksComponentId, component))
            {
                diagnostics.Add(Error(
                    "SW-SYNC-142",
                    component.OccurrenceName,
                    "Duplicated SOLIDWORKS component ID in the reopened assembly."));
                return false;
            }

            if (!byName.TryAdd(component.OccurrenceName, component) && !hasIdentityMap)
            {
                diagnostics.Add(Error(
                    "SW-SYNC-142",
                    component.OccurrenceName,
                    "Duplicated occurrence name in the reopened assembly."));
                return false;
            }
        }

        var verified = true;
        foreach (var entity in expected.Entities)
        {
            var component = BridgeOccurrenceIdentityResolver.FindActual(
                actual,
                BridgeOccurrenceIdentityResolver.ForEntity(expected, entity),
                hasIdentityMap ? null : entity.OccurrenceName);
            if (component is null
                || !string.Equals(
                    component.NativePartFileName,
                    entity.NativePartFileName,
                    StringComparison.OrdinalIgnoreCase)
                || !SolidWorksAssemblySyncPlanner.TransformMatches(entity.AppliedTransform, component.Transform))
            {
                diagnostics.Add(Error(
                    "SW-SYNC-142",
                    entity.Designator,
                    "The reopened occurrence does not match the expected part or transform."));
                verified = false;
            }
        }

        if (expected.Board is not null)
        {
            var boardIdentity = BridgeOccurrenceIdentityResolver.Board(expected);
            var boardComponent = BridgeOccurrenceIdentityResolver.FindActual(
                actual,
                boardIdentity,
                boardIdentity is null ? expected.Board.OccurrenceName : null);
            if (boardComponent is null
                || !string.Equals(
                    boardComponent.NativePartFileName,
                    expected.Board.NativePartFileName,
                    StringComparison.OrdinalIgnoreCase)
                || !SolidWorksAssemblySyncPlanner.TransformMatches(expected.Board.AppliedTransform, boardComponent.Transform)
                || !boardComponent.IsFixed)
            {
                diagnostics.Add(Error(
                    "SW-SYNC-142",
                    expected.Board.OccurrenceName,
                    "The reopened board occurrence does not match the expected part, transform or fixed state."));
                verified = false;
            }
        }

        if (requestedBoard is not null && expected.Board is not null)
        {
            var requestedPart = SolidWorksAssemblySyncPlanner.PartFileName(requestedBoard.NativePartPath);
            if (!string.Equals(
                    requestedPart,
                    expected.Board.NativePartFileName,
                    StringComparison.OrdinalIgnoreCase))
            {
                diagnostics.Add(Error(
                    "SW-SYNC-142",
                    expected.Board.OccurrenceName,
                    "The reopened board geometry does not match the package."));
                verified = false;
            }
        }

        return verified;
    }

    private static bool HasAlreadyOpenWarning(int warnings) =>
        (warnings & (int)swFileLoadWarning_e.swFileLoadWarning_AlreadyOpen) != 0;

    private static bool TryPreflightStateWrite(
        string path,
        List<SolidWorksDiagnostic> diagnostics)
    {
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            if (File.Exists(path))
            {
                using var existing = new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Write,
                    FileShare.None);
            }

            var probe = path + ".preflight-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
            return true;
        }
        catch (Exception ex)
        {
            diagnostics.Add(Error(
                "SW-SYNC-138",
                path,
                "Bridge state is not writable before any CAD mutation: " + ex.GetType().Name + "."));
            return false;
        }
    }

    private static bool CheckBoard(
        BridgeAssemblyState state,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot> actual,
        SolidWorksPlacedBoardOccurrence? board,
        List<SolidWorksDiagnostic> diagnostics)
    {
        if (state.Board is null)
        {
            if (board is null)
                return false;
            diagnostics.Add(Error(
                "SW-SYNC-148",
                "board",
                "The package contains a board occurrence that is not owned by the bridge state; no mutation was applied."));
            return true;
        }

        var component = BridgeOccurrenceIdentityResolver.FindActual(
            actual,
            BridgeOccurrenceIdentityResolver.Board(state),
            state.Board.OccurrenceName);
        if (component is null)
        {
            diagnostics.Add(Error("SW-SYNC-115", state.Board.OccurrenceName, "The board occurrence is missing."));
            return true;
        }

        if (!string.Equals(
                component.NativePartFileName,
                state.Board.NativePartFileName,
                StringComparison.OrdinalIgnoreCase)
            || !SolidWorksAssemblySyncPlanner.TransformMatches(state.Board.AppliedTransform, component.Transform))
        {
            diagnostics.Add(Error(
                "SW-SYNC-116",
                state.Board.OccurrenceName,
                "The board occurrence differs from recorded bridge state."));
            return true;
        }

        if (board is not null)
        {
            var requestedPart = SolidWorksAssemblySyncPlanner.PartFileName(board.NativePartPath);
            if (!string.Equals(requestedPart, state.Board.NativePartFileName, StringComparison.OrdinalIgnoreCase))
            {
                diagnostics.Add(Error(
                    "SW-SYNC-117",
                    state.Board.OccurrenceName,
                    "The package board geometry changed; repeat import does not replace the fixed board."));
                return true;
            }

            if (!SolidWorksAssemblySyncPlanner.TransformMatches(
                    state.Board.AppliedTransform,
                    board.RequestedTransform))
            {
                diagnostics.Add(Error(
                    "SW-SYNC-148",
                    state.Board.OccurrenceName,
                    "The package board placement changed; repeat import does not move the fixed board."));
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// A persisted identity must resolve through <c>IAssemblyDoc.GetComponentByID</c> after the
    /// final save and reopen; otherwise the side-car points at a component that no longer exists.
    /// </summary>
    private static bool VerifyComponentIdLookup(
        AssemblyDoc assembly,
        IReadOnlyList<BridgeOccurrenceIdentity> identities,
        IReadOnlyDictionary<int, Component2> enumeratedComponents,
        List<SolidWorksDiagnostic> diagnostics,
        SolidWorksComCallCounter? calls = null)
    {
        var verified = true;
        foreach (var identity in identities)
        {
            try
            {
                var resolved = assembly.GetComponentByID(identity.SolidWorksComponentId) as Component2;
                if (calls is not null)
                    calls.GetComponentByIdCalls++;
                if (resolved is null)
                {
                    diagnostics.Add(Error(
                        "SW-SYNC-154",
                        identity.BridgeOccurrenceId,
                        "GetComponentByID did not resolve the persisted SOLIDWORKS component ID."));
                    verified = false;
                    continue;
                }

                // The resolved COM object must be the same component instance that the reopened
                // inventory enumerated; no extra identity round-trip is needed for that proof.
                if (!enumeratedComponents.TryGetValue(identity.SolidWorksComponentId, out var enumerated)
                    || !SameComObject(resolved, enumerated))
                {
                    diagnostics.Add(Error(
                        "SW-SYNC-154",
                        identity.BridgeOccurrenceId,
                        "GetComponentByID resolved a component that is not in the reopened inventory."));
                    verified = false;
                }
            }
            catch (Exception ex)
            {
                diagnostics.Add(Error(
                    "SW-SYNC-154",
                    identity.BridgeOccurrenceId,
                    "GetComponentByID verification failed: " + ex.GetType().Name + "."));
                verified = false;
            }
        }

        return verified;
    }

    private static bool SameComObject(object left, object right)
    {
        var leftPointer = Marshal.GetIUnknownForObject(left);
        var rightPointer = Marshal.GetIUnknownForObject(right);
        try
        {
            return leftPointer == rightPointer;
        }
        finally
        {
            if (leftPointer != IntPtr.Zero)
                Marshal.Release(leftPointer);
            if (rightPointer != IntPtr.Zero)
                Marshal.Release(rightPointer);
        }
    }

    internal static List<SolidWorksAssemblyComponentSnapshot>? ReadComponents(
        AssemblyDoc assembly,
        List<SolidWorksDiagnostic> diagnostics,
        bool allowEmptyAssembly = false,
        IReadOnlyList<BridgeOccurrenceIdentity>? identities = null,
        SolidWorksComCallCounter? calls = null,
        bool verificationOnly = false,
        HashSet<string>? componentPaths = null,
        Dictionary<int, Component2>? componentsById = null,
        Action<BridgeInventoryDiagnostics>? reportInventory = null)
    {
        var components = new List<SolidWorksAssemblyComponentSnapshot>();
        var identitiesByComponent = identities?
            .GroupBy(item => item.SolidWorksComponentId)
            .ToDictionary(group => group.Key, group => group.First());
        // Nested components of a Bridge subassembly are internal SOLIDWORKS structure, not
        // additional Altium logical occurrences. Only top-level occurrences enter the inventory;
        // the identity and duplicate checks below therefore apply to top-level occurrences only.
        var rawComponents = assembly.GetComponents(true);
        if (calls is not null)
            calls.GetComponentsCalls++;
        if (rawComponents is not object[] items)
        {
            // SOLIDWORKS returns null (not an empty array) for a genuinely empty assembly.
            // Only the explicit bootstrap/preview path may accept that as an empty inventory;
            // every other caller still fails closed because the inventory cannot be proven.
            if (allowEmptyAssembly && rawComponents is null)
            {
                reportInventory?.Invoke(BridgeInventoryDiagnostics.None);
                return components;
            }

            reportInventory?.Invoke(BridgeInventoryDiagnostics.None);
            diagnostics.Add(Error("SW-SYNC-118", "assembly", "GetComponents returned no components."));
            return null;
        }

        var nestedComponents = 0;
        if (reportInventory is not null)
        {
            try
            {
                var allComponents = assembly.GetComponents(false);
                if (calls is not null)
                    calls.GetComponentsCalls++;
                if (allComponents is object[] allItems)
                    nestedComponents = Math.Max(0, allItems.Length - items.Length);
            }
            catch
            {
                // Nested occurrences are diagnostic only; failing to count them must not block
                // the top-level inventory or change the import decision.
            }
        }

        var topLevel = new List<(Component2 Component, int ComponentId)>(items.Length);
        var duplicateComponentIds = new List<int>();
        var seenComponentIds = new HashSet<int>();
        foreach (var item in items)
        {
            if (item is not Component2 component)
            {
                reportInventory?.Invoke(new BridgeInventoryDiagnostics(
                    items.Length, nestedComponents, topLevel.Count, duplicateComponentIds));
                diagnostics.Add(Error("SW-SYNC-119", "assembly", "An assembly component is not a Component2."));
                return null;
            }

            int componentId;
            try
            {
                componentId = component.GetID();
                if (calls is not null)
                    calls.GetIdCalls++;
            }
            catch (Exception ex)
            {
                reportInventory?.Invoke(new BridgeInventoryDiagnostics(
                    items.Length, nestedComponents, topLevel.Count, duplicateComponentIds));
                diagnostics.Add(Error(
                    "SW-SYNC-120",
                    "assembly",
                    "An assembly component ID could not be read: " + ex.GetType().Name + "."));
                return null;
            }

            if (componentId <= 0)
            {
                reportInventory?.Invoke(new BridgeInventoryDiagnostics(
                    items.Length, nestedComponents, topLevel.Count, duplicateComponentIds));
                diagnostics.Add(Error("SW-SYNC-120", "assembly", "An assembly component has no valid component ID."));
                return null;
            }

            topLevel.Add((component, componentId));
            if (!seenComponentIds.Add(componentId) && !duplicateComponentIds.Contains(componentId))
                duplicateComponentIds.Add(componentId);
        }

        if (reportInventory is not null && duplicateComponentIds.Count > 1)
            duplicateComponentIds.Sort();
        reportInventory?.Invoke(new BridgeInventoryDiagnostics(
            items.Length,
            nestedComponents,
            topLevel.Count,
            duplicateComponentIds.ToArray()));

        if (duplicateComponentIds.Count > 0)
        {
            diagnostics.Add(Error(
                "SW-SYNC-120",
                "assembly",
                "The assembly contains a duplicate SOLIDWORKS component ID."));
            return null;
        }

        foreach (var (component, componentId) in topLevel)
        {
            BridgeOccurrenceIdentity? identity = null;
            var identityKnown = identitiesByComponent is not null
                && identitiesByComponent.TryGetValue(componentId, out identity)
                && identity is not null;
            var name = identityKnown
                ? identity!.BridgeOccurrenceId
                : component.Name2 ?? component.Name ?? string.Empty;
            if (string.IsNullOrWhiteSpace(name))
            {
                diagnostics.Add(Error("SW-SYNC-120", "assembly", "An assembly component has no occurrence name."));
                return null;
            }

            if (!TryReadTransform(component, out var matrix, out var reason))
            {
                diagnostics.Add(Error("SW-SYNC-121", name, "Occurrence transform could not be read: " + reason));
                return null;
            }

            if (calls is not null)
                calls.TransformReads++;

            bool fixedState;
            if (verificationOnly
                && !string.Equals(name, SolidWorksPlacedAssemblyService.BoardOccurrenceName, StringComparison.Ordinal))
            {
                // Fixed state is only part of the verification contract for the board occurrence.
                fixedState = false;
            }
            else
            {
                try
                {
                    fixedState = component.IsFixed();
                }
                catch (Exception ex)
                {
                    diagnostics.Add(Error("SW-SYNC-122", name, "Occurrence fixed state could not be read: " + ex.GetType().Name + "."));
                    return null;
                }
            }

            var suppressed = false;
            if (!verificationOnly)
            {
                try
                {
                    suppressed = component.IsSuppressed();
                }
                catch
                {
                    // Suppression is diagnostic only; the sync decision never changes it.
                }
            }

            string fullPath;
            try
            {
                fullPath = component.GetPathName();
            }
            catch (Exception ex)
            {
                diagnostics.Add(Error("SW-SYNC-121", name, "Occurrence path could not be read: " + ex.GetType().Name + "."));
                return null;
            }

            if (calls is not null)
                calls.PathReads++;
            componentPaths?.Add(fullPath);
            componentsById?[componentId] = component;
            components.Add(new SolidWorksAssemblyComponentSnapshot(
                name,
                SolidWorksAssemblySyncPlanner.PartFileName(fullPath),
                matrix,
                fixedState,
                suppressed,
                componentId));
        }

        return components;
    }

    private static bool VerifyPartFiles(
        IReadOnlyCollection<string> paths,
        List<SolidWorksDiagnostic> diagnostics)
    {
        var verified = true;
        foreach (var path in paths)
        {
            if (File.Exists(path))
                continue;

            diagnostics.Add(Error("SW-SYNC-123", path, "Native SLDPRT is missing."));
            verified = false;
        }

        return verified;
    }

    private bool LoadUniqueParts(
        IReadOnlyCollection<string> paths,
        SolidWorksDocumentTracker tracker,
        List<SolidWorksDiagnostic> diagnostics)    {
        foreach (var path in paths)
        {
            if (!File.Exists(path))
            {
                diagnostics.Add(Error("SW-SYNC-123", path, "Native SLDPRT is missing."));
                continue;
            }

            var errors = 0;
            var warnings = 0;
            var part = _solidWorks.OpenDoc6(
                path,
                (int)swDocumentTypes_e.swDocPART,
                (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
                string.Empty,
                ref errors,
                ref warnings);
            AddLoadWarnings(diagnostics, warnings);
            if (part is not ModelDoc2 document || errors != 0)
            {
                diagnostics.Add(Error(
                    "SW-SYNC-124",
                    path,
                    "Native SLDPRT could not be opened (errors=" + errors.ToString(CultureInfo.InvariantCulture) + ")."));
                continue;
            }

            tracker.Track(document, warnings);
        }

        return !diagnostics.Any(item => item.Severity == SolidWorksDiagnosticSeverity.Error);
    }

    private int ReleasePartDocuments(
        IReadOnlyCollection<string> paths,
        List<SolidWorksDiagnostic> diagnostics)
    {
        var closed = 0;
        foreach (var path in paths)
        {
            try
            {
                _solidWorks.CloseDoc(path);
                closed++;
            }
            catch (Exception ex) when (SolidWorksComFailure.IsUnavailable(ex))
            {
                throw;
            }
            catch (Exception ex)
            {
                diagnostics.Add(new SolidWorksDiagnostic(
                    "SW-SYNC-151",
                    SolidWorksDiagnosticSeverity.Warning,
                    path,
                    "The native Part document could not be released after its occurrences were inserted: " +
                    ex.GetType().Name + "."));
            }
        }

        return closed;
    }

    private bool ActivateAssembly(ModelDoc2 document, List<SolidWorksDiagnostic> diagnostics)
    {
        try
        {
            var title = document.GetTitle();
            var errors = 0;
            var active = _solidWorks.ActivateDoc3(title, false, 0, ref errors) as ModelDoc2;
            if (active is null || errors != 0)
            {
                diagnostics.Add(Error(
                    "SW-SYNC-147",
                    title,
                    "The Bridge assembly could not be reactivated after loading a Part group (errors=" +
                    errors.ToString(CultureInfo.InvariantCulture) + ")."));
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            diagnostics.Add(Error(
                "SW-SYNC-147",
                "assembly",
                "The Bridge assembly could not be reactivated after loading a Part group: " +
                ex.GetType().Name + "."));
            return false;
        }
    }

    private static bool RenameGroupComponents(
        AssemblyDoc assembly,
        IReadOnlyDictionary<string, Component2> components,
        List<SolidWorksDiagnostic> diagnostics)
    {
        foreach (var (occurrenceName, component) in components)
        {
            try
            {
                var defaultName = component.Name2;
                var feature = string.IsNullOrWhiteSpace(defaultName)
                    ? null
                    : assembly.FeatureByName(defaultName) as Feature;
                if (feature is null)
                {
                    diagnostics.Add(Error(
                        "SW-SYNC-141",
                        occurrenceName,
                        "The component feature for the new occurrence was not found."));
                    return false;
                }

                // SOLIDWORKS 2026 ignores Component2.Name2 on insertion; renaming the component
                // feature after all group insertions is the verified authoritative path.
                feature.Name = occurrenceName;
                if (!string.Equals(component.Name2, occurrenceName, StringComparison.Ordinal))
                {
                    diagnostics.Add(Error(
                        "SW-SYNC-141",
                        occurrenceName,
                        "The new occurrence name was not retained by SOLIDWORKS (expected='" +
                        occurrenceName + "', actual='" + (component.Name2 ?? string.Empty) + "')."));
                    return false;
                }
            }
            catch (Exception ex)
            {
                diagnostics.Add(Error(
                    "SW-SYNC-126",
                    occurrenceName,
                    "The new occurrence could not be named: " + ex.GetType().Name + "."));
                return false;
            }
        }

        return true;
    }

    private static bool VerifyAppliedGroup(
        AssemblyDoc assembly,
        IReadOnlyList<SolidWorksSyncDecision> decisions,
        IReadOnlyDictionary<string, SolidWorksPlacedOccurrence> requests,
        BridgeAssemblyState state,
        IReadOnlyDictionary<string, Component2> liveAdded,
        IReadOnlyDictionary<string, int> appliedIds,
        bool requireOccurrenceNames,
        HashSet<string> verifiedBodyParts,
        List<SolidWorksDiagnostic> diagnostics)
    {
        var verified = true;
        foreach (var decision in decisions)
        {
            if (!requests.TryGetValue(decision.Key, out var request))
            {
                diagnostics.Add(Error(
                    "SW-SYNC-142",
                    decision.Key,
                    "A bounded Part group has no placement request."));
                verified = false;
                continue;
            }

            Matrix4x4D expectedTransform;
            Component2? component;
            if (decision.Action == SolidWorksSyncAction.Add)
            {
                expectedTransform = request.RequestedTransform;
                if (!liveAdded.TryGetValue(decision.OccurrenceName, out component)
                    || !appliedIds.TryGetValue(decision.OccurrenceName, out var expectedComponentId)
                    || component.GetID() != expectedComponentId)
                {
                    diagnostics.Add(Error(
                        "SW-SYNC-142",
                        decision.OccurrenceName,
                        "The added occurrence ID is missing or changed after a bounded Part group."));
                    verified = false;
                    continue;
                }
            }
            else
            {
                var previous = state.Entities.FirstOrDefault(item =>
                    string.Equals(item.OccurrenceName, decision.OccurrenceName, StringComparison.Ordinal));
                if (previous is null)
                {
                    diagnostics.Add(Error(
                        "SW-SYNC-142",
                        decision.OccurrenceName,
                        "The replaced occurrence has no previous Bridge transform."));
                    verified = false;
                    continue;
                }

                expectedTransform = previous.AppliedTransform;
                var identity = state.Identities.FirstOrDefault(item =>
                    string.Equals(item.BridgeOccurrenceId, decision.OccurrenceName, StringComparison.Ordinal));
                component = identity is null
                    ? null
                    : assembly.GetComponentByID(identity.SolidWorksComponentId) as Component2;
                if (identity is null)
                {
                    diagnostics.Add(Error(
                        "SW-SYNC-142",
                        decision.OccurrenceName,
                        "The replaced occurrence has no persistent identity."));
                    verified = false;
                    continue;
                }
            }

            if (component is null)
            {
                diagnostics.Add(Error(
                    "SW-SYNC-142",
                    decision.OccurrenceName,
                    "The occurrence is missing after a bounded Part group."));
                verified = false;
                continue;
            }

            var expectedId = decision.Action == SolidWorksSyncAction.Add
                ? appliedIds.GetValueOrDefault(decision.OccurrenceName)
                : state.Identities.FirstOrDefault(item =>
                    string.Equals(item.BridgeOccurrenceId, decision.OccurrenceName, StringComparison.Ordinal))
                    ?.SolidWorksComponentId ?? 0;
            if (expectedId <= 0 || component.GetID() != expectedId)
            {
                diagnostics.Add(Error(
                    "SW-SYNC-142",
                    decision.OccurrenceName,
                    "The occurrence SOLIDWORKS component ID changed after a bounded Part group."));
                verified = false;
                continue;
            }

            var expectedPart = SolidWorksAssemblySyncPlanner.PartFileName(request.NativePartPath);
            var actualPart = SolidWorksAssemblySyncPlanner.PartFileName(component.GetPathName());
            var nameMatches = !requireOccurrenceNames
                || string.Equals(component.Name2, decision.OccurrenceName, StringComparison.Ordinal);
            var partMatches = string.Equals(actualPart, expectedPart, StringComparison.OrdinalIgnoreCase);
            var transformMatches = TryReadTransform(component, out var actualTransform, out var transformError)
                && SolidWorksAssemblySyncPlanner.TransformMatches(expectedTransform, actualTransform);
            if (!nameMatches || !partMatches || !transformMatches)
            {
                diagnostics.Add(Error(
                    "SW-SYNC-142",
                    decision.OccurrenceName,
                    "The occurrence does not match after a bounded Part group " +
                    "(name='" + (component.Name2 ?? string.Empty) + "', expectedPart='" + expectedPart +
                    "', actualPart='" + actualPart + "', transformMatch=" + transformMatches.ToString() +
                    (transformMatches ? string.Empty : ", transformError='" + transformError + "'") + ")."));
                verified = false;
                continue;
            }

            // Geometry is a property of the native Part, not of the occurrence: verify each unique
            // Part once per apply instead of re-reading solid bodies for every reused occurrence.
            var partKey = request.NativePartPath ?? string.Empty;
            if (verifiedBodyParts.Add(partKey))
            {
                if (component.GetModelDoc2() is not PartDoc part)
                {
                    diagnostics.Add(Error(
                        "SW-SYNC-142",
                        decision.OccurrenceName,
                        "The inserted occurrence has no open native Part for geometry verification."));
                    verifiedBodyParts.Remove(partKey);
                    verified = false;
                    continue;
                }

                var bodyCount = (part.GetBodies2((int)swBodyType_e.swSolidBody, false) as object[])?.Length ?? 0;
                if (bodyCount <= 0)
                {
                    diagnostics.Add(Error(
                        "SW-SYNC-142",
                        decision.OccurrenceName,
                        "The inserted native Part contains no solid bodies."));
                    verifiedBodyParts.Remove(partKey);
                    verified = false;
                }
            }
        }

        return verified;
    }

    /// <summary>
    /// Registers the already-open documents loaded by opening a Bridge assembly. Paths are read
    /// from the component occurrences without resolving their documents, so a lightweight
    /// component never forces a Part load. Only documents that are actually open are tracked.
    /// </summary>
    internal static (int Components, int DistinctPaths, int UnresolvedPaths, int TrackedDocuments) TrackOpenAssemblyComponents(
        AssemblyDoc assembly,
        SolidWorksDocumentTracker tracker,
        SolidWorksComCallCounter? calls = null)
    {
        var rawComponents = assembly.GetComponents(false);
        if (calls is not null)
            calls.GetComponentsCalls++;
        if (rawComponents is not object[] items)
            return (0, 0, 0, 0);

        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var components = 0;
        var unresolved = 0;
        foreach (var item in items)
        {
            if (item is not Component2 component)
            {
                unresolved++;
                continue;
            }

            components++;
            try
            {
                if (component.IsSuppressed())
                    continue;
            }
            catch
            {
                // Suppression is diagnostic only; continue and try to read the path.
            }

            try
            {
                var path = SolidWorksPath.Normalize(component.GetPathName());
                if (calls is not null)
                    calls.PathReads++;
                if (path is null)
                    unresolved++;
                else
                    paths.Add(path);
            }
            catch
            {
                unresolved++;
            }
        }

        var tracked = tracker.TrackOpenDocuments(paths);
        return (components, paths.Count, unresolved, tracked);
    }

    /// <summary>
    /// A repeat import never claims a board occurrence that the confirmed side-car does not own.
    /// A board-bearing package for a Bridge assembly without a board is not a board-add request.
    /// When the side-car owns a board, the package occurrence is still passed so a changed board
    /// package remains a fail-closed <c>SW-SYNC-148</c> conflict.
    /// </summary>
    public static SolidWorksPlacedBoardOccurrence? RequestedBoardForRepeatSync(
        BridgeAssemblyState? state,
        SolidWorksPlacedBoardOccurrence? packageBoard) =>
        state?.Board is null ? null : packageBoard;

    /// <summary>
    /// Inserts every new occurrence of one bounded Part group. The batched strategy uses one
    /// documented <c>IAssemblyDoc.AddComponents3</c> call per unique native Part; the sequential
    /// strategy keeps the verified AddComponent5 + solve path for comparison.
    /// </summary>
    private bool InsertOccurrences(
        AssemblyDoc assembly,
        IReadOnlyList<SolidWorksSyncDecision> decisions,
        IReadOnlyDictionary<string, SolidWorksPlacedOccurrence> requests,
        Dictionary<string, Component2> groupComponents,
        Dictionary<string, int> appliedIds,
        SolidWorksDocumentTracker tracker,
        SolidWorksInsertionRecorder recorder,
        List<SolidWorksDiagnostic> diagnostics)
    {
        if (decisions.Count == 0)
            return true;

        return _insertionStrategy == SolidWorksInsertionStrategy.Batched
            ? InsertOccurrencesBatched(
                assembly, decisions, requests, groupComponents, appliedIds, recorder, diagnostics)
            : InsertOccurrencesSequential(
                assembly, decisions, requests, groupComponents, appliedIds, tracker, recorder, diagnostics);
    }

    private bool InsertOccurrencesSequential(
        AssemblyDoc assembly,
        IReadOnlyList<SolidWorksSyncDecision> decisions,
        IReadOnlyDictionary<string, SolidWorksPlacedOccurrence> requests,
        Dictionary<string, Component2> groupComponents,
        Dictionary<string, int> appliedIds,
        SolidWorksDocumentTracker tracker,
        SolidWorksInsertionRecorder recorder,
        List<SolidWorksDiagnostic> diagnostics)
    {
        var success = true;
        foreach (var decision in decisions)
        {
            var request = requests[decision.Key];
            var addWatch = Stopwatch.StartNew();
            var component = AddComponent(assembly, request, decision.OccurrenceName, tracker, diagnostics);
            var addMs = addWatch.ElapsedMilliseconds;
            long transformMs = 0;
            long identityMs = 0;
            var componentId = 0;
            if (component is not null)
            {
                var transformWatch = Stopwatch.StartNew();
                var transformed = ApplyTransform(
                    component, request.RequestedTransform, decision.Designator, diagnostics);
                transformMs = transformWatch.ElapsedMilliseconds;
                if (transformed)
                {
                    var identityWatch = Stopwatch.StartNew();
                    componentId = TryReadComponentId(component, decision.OccurrenceName, diagnostics);
                    identityMs = identityWatch.ElapsedMilliseconds;
                }
            }

            recorder.AddSequential(decision.OccurrenceName, addMs, transformMs, identityMs);
            if (componentId <= 0)
            {
                success = false;
                continue;
            }

            groupComponents[decision.OccurrenceName] = component!;
            appliedIds[decision.OccurrenceName] = componentId;
        }

        return success;
    }

    private bool InsertOccurrencesBatched(
        AssemblyDoc assembly,
        IReadOnlyList<SolidWorksSyncDecision> decisions,
        IReadOnlyDictionary<string, SolidWorksPlacedOccurrence> requests,
        Dictionary<string, Component2> groupComponents,
        Dictionary<string, int> appliedIds,
        SolidWorksInsertionRecorder recorder,
        List<SolidWorksDiagnostic> diagnostics)
    {
        var names = new string[decisions.Count];
        var transforms = new double[decisions.Count * 16];
        for (var index = 0; index < decisions.Count; index++)
        {
            var request = requests[decisions[index].Key];
            names[index] = request.NativePartPath;
            if (!SolidWorksTransformConverter.TryToArrayData(
                    request.RequestedTransform,
                    out var data,
                    out var conversionError))
            {
                diagnostics.Add(Error("SW-SYNC-132", decisions[index].Designator, conversionError));
                return false;
            }

            Array.Copy(data, 0, transforms, index * 16, 16);
        }

        var batchWatch = Stopwatch.StartNew();
        object? raw;
        try
        {
            raw = assembly.AddComponents3(
                names,
                transforms,
                new string[names.Length]);
        }
        catch (Exception ex) when (!SolidWorksComFailure.IsUnavailable(ex))
        {
            diagnostics.Add(Error(
                "SW-SYNC-153",
                "part-group",
                "IAssemblyDoc.AddComponents3 failed: " + ex.GetType().Name + "."));
            return false;
        }

        var batchMs = batchWatch.ElapsedMilliseconds;
        recorder.BatchCall(batchMs);
        var items = raw switch
        {
            object[] array => array,
            Component2 single when names.Length == 1 => new object[] { single },
            _ => null,
        };
        if (items is null || items.Length != names.Length)
        {
            diagnostics.Add(Error(
                "SW-SYNC-153",
                "part-group",
                "IAssemblyDoc.AddComponents3 returned " +
                (items is null ? "no component array" : items.Length.ToString(CultureInfo.InvariantCulture) + " component(s)") +
                " for " + names.Length.ToString(CultureInfo.InvariantCulture) + " request(s)."));
            return false;
        }

        var success = true;
        for (var index = 0; index < items.Length; index++)
        {
            var decision = decisions[index];
            if (items[index] is not Component2 component)
            {
                diagnostics.Add(Error(
                    "SW-SYNC-153",
                    decision.OccurrenceName,
                    "IAssemblyDoc.AddComponents3 returned a missing component for a requested occurrence."));
                success = false;
                continue;
            }

            var identityWatch = Stopwatch.StartNew();
            var componentId = TryReadComponentId(component, decision.OccurrenceName, diagnostics);
            var identityMs = identityWatch.ElapsedMilliseconds;
            recorder.AddBatched(decision.OccurrenceName, batchMs / names.Length, identityMs);
            if (componentId <= 0)
            {
                success = false;
                continue;
            }

            groupComponents[decision.OccurrenceName] = component;
            appliedIds[decision.OccurrenceName] = componentId;
        }

        return success;
    }
    private static int TryReadComponentId(
        Component2 component,
        string occurrenceName,
        List<SolidWorksDiagnostic> diagnostics)
    {
        try
        {
            var componentId = component.GetID();
            if (componentId > 0)
                return componentId;

            diagnostics.Add(Error(
                "SW-SYNC-120",
                occurrenceName,
                "The inserted occurrence has no valid component ID."));
        }
        catch (Exception ex)
        {
            diagnostics.Add(Error(
                "SW-SYNC-120",
                occurrenceName,
                "The inserted occurrence ID could not be read: " + ex.GetType().Name + "."));
        }

        return 0;
    }

    private Component2? AddComponent(
        AssemblyDoc assembly,
        SolidWorksPlacedOccurrence occurrence,
        string occurrenceName,
        SolidWorksDocumentTracker tracker,
        List<SolidWorksDiagnostic> diagnostics)
    {
        var component = assembly.AddComponent5(
            occurrence.NativePartPath,
            (int)swAddComponentConfigOptions_e.swAddComponentConfigOptions_CurrentSelectedConfig,
            string.Empty,
            false,
            string.Empty,
            0,
            0,
            0);
        if (component is null)
        {
            diagnostics.Add(Error(
                "SW-SYNC-125",
                occurrence.Designator,
                "AddComponent5 returned null; no duplicate component was created."));
            return null;
        }

        if (component.GetModelDoc2() is ModelDoc2 part)
            tracker.Track(part);

        return component;
    }

    /// <summary>
    /// Inserts every new occurrence of one bounded Part group. The batched strategy uses one
    /// documented <c>IAssemblyDoc.AddComponents3</c> call per unique native Part; the sequential
    /// strategy keeps the verified AddComponent5 + solve path for comparison.
    /// </summary>

    private int ReplaceGeometry(
        AssemblyDoc assembly,
        SolidWorksPlacedOccurrence request,
        SolidWorksSyncDecision decision,
        BridgeAssemblyState state,
        List<SolidWorksDiagnostic> diagnostics)
    {
        var identity = state.Identities.FirstOrDefault(item =>
            string.Equals(item.BridgeOccurrenceId, decision.OccurrenceName, StringComparison.Ordinal));
        if (identity is null)
        {
            diagnostics.Add(Error(
                "SW-SYNC-127",
                decision.OccurrenceName,
                "The bridge-owned occurrence has no persistent identity before geometry replacement."));
            return 0;
        }

        var component = assembly.GetComponentByID(identity.SolidWorksComponentId) as Component2;
        if (component is null)
        {
            diagnostics.Add(Error(
                "SW-SYNC-127",
                decision.OccurrenceName,
                "The bridge-owned occurrence disappeared before geometry replacement."));
            return 0;
        }

        var entity = state.Entities.First(item => string.Equals(
            item.OccurrenceName,
            decision.OccurrenceName,
            StringComparison.Ordinal));
        var preservedTransform = entity.AppliedTransform;

        try
        {
            var result = component.ReplaceReference(request.NativePartPath);
            if (result != 0)
            {
                diagnostics.Add(Error(
                    "SW-SYNC-128",
                    decision.OccurrenceName,
                    "ReplaceReference returned a non-zero result (" +
                    result.ToString(CultureInfo.InvariantCulture) + "); the replacement cannot be confirmed."));
                return 0;
            }
        }
        catch (Exception ex)
        {
            diagnostics.Add(Error(
                "SW-SYNC-129",
                decision.OccurrenceName,
                "ReplaceReference failed: " + ex.GetType().Name + "."));
            return 0;
        }

        var partName = SolidWorksAssemblySyncPlanner.PartFileName(component.GetPathName());
        if (!string.Equals(partName, decision.RequestedPartFileName, StringComparison.OrdinalIgnoreCase))
        {
            diagnostics.Add(Error(
                "SW-SYNC-130",
                decision.OccurrenceName,
                "The occurrence still references the old part after geometry replacement."));
            return 0;
        }

        return ApplyTransform(component, preservedTransform, request.Designator, diagnostics) ? 1 : 0;
    }

    private bool ApplyTransform(
        Component2 component,
        Matrix4x4D transform,
        string designator,
        List<SolidWorksDiagnostic> diagnostics)
    {
        if (_solidWorks.GetMathUtility() is not IMathUtility mathUtility)
        {
            diagnostics.Add(Error("SW-SYNC-131", designator, "IMathUtility is unavailable."));
            return false;
        }

        if (!SolidWorksTransformConverter.TryToArrayData(transform, out var arrayData, out var conversionError))
        {
            diagnostics.Add(Error("SW-SYNC-132", designator, conversionError));
            return false;
        }

        if (mathUtility.CreateTransform(arrayData) is not MathTransform mathTransform)
        {
            diagnostics.Add(Error("SW-SYNC-133", designator, "CreateTransform returned null."));
            return false;
        }

        if (!component.SetTransformAndSolve3(mathTransform, true))
        {
            diagnostics.Add(Error("SW-SYNC-134", designator, "SetTransformAndSolve3 returned false."));
            return false;
        }

        if (!TryReadTransform(component, out var actual, out var reason)
            || !SolidWorksAssemblySyncPlanner.TransformMatches(transform, actual))
        {
            diagnostics.Add(Error(
                "SW-SYNC-135",
                designator,
                "The occurrence transform could not be verified after mutation: " + reason));
            return false;
        }

        return true;
    }

    private static IReadOnlyList<BridgeOccurrenceIdentity>? BuildIdentities(
        BridgeAssemblyState state,
        SolidWorksSyncPlan plan,
        IReadOnlyDictionary<string, SolidWorksPlacedOccurrence> requests,
        IReadOnlyDictionary<string, int> appliedIds,
        string syncId,
        List<SolidWorksDiagnostic> diagnostics)
    {
        if (string.IsNullOrWhiteSpace(syncId))
        {
            diagnostics.Add(Error(
                "SW-SYNC-149",
                "state",
                "A sync id is required to persist occurrence identity."));
            return null;
        }

        var existing = state.Identities
            .GroupBy(item => item.BridgeOccurrenceId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var identities = new List<BridgeOccurrenceIdentity>();
        foreach (var decision in plan.Decisions)
        {
            if (decision.Action is not (SolidWorksSyncAction.Add
                or SolidWorksSyncAction.ReplaceGeometry
                or SolidWorksSyncAction.Preserve
                or SolidWorksSyncAction.Reactivate))
            {
                continue;
            }

            if (!requests.TryGetValue(decision.Key, out var request))
            {
                diagnostics.Add(Error("SW-SYNC-149", decision.Key, "The identity has no placement request."));
                return null;
            }

            int componentId;
            if (decision.Action == SolidWorksSyncAction.Add)
            {
                if (!appliedIds.TryGetValue(decision.OccurrenceName, out componentId))
                {
                    diagnostics.Add(Error(
                        "SW-SYNC-149",
                        decision.OccurrenceName,
                        "The added occurrence has no persisted SOLIDWORKS component ID."));
                    return null;
                }
            }
            else if (!existing.TryGetValue(decision.OccurrenceName, out var previous))
            {
                diagnostics.Add(Error(
                    "SW-SYNC-149",
                    decision.OccurrenceName,
                    "The existing occurrence has no persistent SOLIDWORKS component identity."));
                return null;
            }
            else
            {
                componentId = previous.SolidWorksComponentId;
            }

            if (identities.Any(item =>
                    item.SolidWorksComponentId == componentId
                    || string.Equals(item.BridgeOccurrenceId, decision.OccurrenceName, StringComparison.Ordinal)))
            {
                diagnostics.Add(Error(
                    "SW-SYNC-149",
                    decision.OccurrenceName,
                    "The occurrence identity is duplicated."));
                return null;
            }

            identities.Add(new BridgeOccurrenceIdentity(
                componentId,
                decision.OccurrenceName,
                request.ComponentId,
                request.BodyOrdinal,
                syncId,
                SolidWorksAssemblySyncPlanner.PartFileName(request.NativePartPath)));
        }

        var catalog = new BridgeOccurrenceIdentityCatalog(
            BridgeOccurrenceIdentityCatalog.SchemaName,
            BridgeOccurrenceIdentityCatalog.CurrentSchemaVersion,
            identities);
        var errors = catalog.Validate();
        if (errors.Count > 0)
        {
            foreach (var error in errors)
                diagnostics.Add(Error("SW-SYNC-149", "state", error));
            return null;
        }

        return identities;
    }

    internal static BridgeAssemblyState BuildNextState(
        BridgeAssemblyState state,
        SolidWorksSyncPlan plan,
        IReadOnlyDictionary<string, SolidWorksPlacedOccurrence> requests)
    {
        var byName = new Dictionary<string, BridgeAssemblyEntity>(StringComparer.Ordinal);
        foreach (var entity in state.Entities)
            byName[entity.OccurrenceName] = entity with { Status = BridgeAssemblyEntityStatus.Stale };

        foreach (var decision in plan.Decisions.Where(item =>
                     item.Action is SolidWorksSyncAction.Preserve
                         or SolidWorksSyncAction.Reactivate
                         or SolidWorksSyncAction.ReplaceGeometry
                         or SolidWorksSyncAction.Add))
        {
            var request = requests[decision.Key];
            var transform = decision.Action == SolidWorksSyncAction.Add
                ? request.RequestedTransform
                : byName[decision.OccurrenceName].AppliedTransform;
            byName[decision.OccurrenceName] = new BridgeAssemblyEntity(
                request.ComponentId,
                request.BodyOrdinal,
                request.Designator,
                decision.OccurrenceName,
                SolidWorksAssemblySyncPlanner.PartFileName(request.NativePartPath),
                transform,
                BridgeAssemblyEntityStatus.Active);
        }

        return state with { Entities = byName.Values.ToArray() };
    }

    private SolidWorksAssemblySyncResult Failure(
        string path,
        List<SolidWorksDiagnostic> diagnostics,
        List<string> warnings,
        SolidWorksDocumentTracker tracker,
        int updated = 0,
        int added = 0,
        int markedStale = 0,
        int skipped = 0,
        int conflicts = 0,
        string? status = null,
        BridgeAssemblyState? journalState = null,
        BridgeSyncHistoryEntry? journalEntry = null,
        string? journalStatePath = null)
    {
        BridgeSyncHistoryEntry? terminalEntry = null;
        if (journalEntry is not null && journalState is not null && !string.IsNullOrEmpty(journalStatePath))
        {
            var terminalStatus = status is "uncertain" or "verification_failed" or "state_update_required"
                ? BridgeSyncStatus.Uncertain
                : BridgeSyncStatus.Rejected;
            terminalEntry = journalEntry with
            {
                Status = terminalStatus,
                ResultStatus = status ?? "failed",
                Verified = false,
                After = terminalStatus == BridgeSyncStatus.Uncertain ? journalEntry.After : null,
            };
            TryCommitJournal(journalStatePath, journalState, terminalEntry, diagnostics);
        }

        warnings.AddRange(tracker.Warnings);
        var summaryState = journalState is null || terminalEntry is null
            ? journalState
            : journalState with
            {
                History = BridgeSyncHistory.Replace(journalState.History, terminalEntry),
                ActiveSyncId = null,
            };
        var summary = summaryState is null
            ? null
            : BridgeSyncHistory.Summarize(summaryState, updated + added, conflicts);
        return new SolidWorksAssemblySyncResult(
            path,
            status ?? "failed",
            false,
            updated,
            added,
            markedStale,
            skipped,
            conflicts,
            warnings,
            diagnostics,
            tracker.Snapshot(),
            summary);
    }

    private static bool TryCommitJournal(
        string statePath,
        BridgeAssemblyState state,
        BridgeSyncHistoryEntry entry,
        List<SolidWorksDiagnostic> diagnostics)
    {
        var packageId = Guid.TryParseExact(entry.PackageId ?? string.Empty, "D", out var parsedPackageId)
            ? parsedPackageId
            : (Guid?)null;
        var committed = state with
        {
            History = BridgeSyncHistory.Replace(state.History, entry),
            ActiveSyncId = BridgeSyncHistory.IsIncomplete(entry) ? entry.SyncId : null,
            ConfirmedSyncId = entry.Status == BridgeSyncStatus.Verified ? entry.SyncId : state.ConfirmedSyncId,
            ConfirmedPackageId = entry.Status == BridgeSyncStatus.Verified && packageId is not null
                ? packageId
                : state.ConfirmedPackageId,
        };

        try
        {
            BridgeAssemblyStateStore.Write(statePath, committed);
            return true;
        }
        catch (Exception ex)
        {
            diagnostics.Add(Error(
                "SW-SYNC-145",
                statePath,
                "The synchronization journal could not be committed: " + ex.GetType().Name + "."));
            return false;
        }
    }

    private static SolidWorksAssemblySyncResult FailureWithoutTracker(
        string path,
        List<SolidWorksDiagnostic> diagnostics,
        List<string> warnings) =>
        new(
            path,
            "failed",
            false,
            0,
            0,
            0,
            0,
            0,
            warnings,
            diagnostics,
            new SolidWorksDocumentLifecycle(
                0,
                0,
                0,
                0,
                warnings.ToArray(),
                SolidWorksCleanupStatus.Unavailable));

    private static void CloseAndReport(
        List<SolidWorksDiagnostic> diagnostics,
        SolidWorksDocumentTracker tracker,
        ModelDoc2? preferredFirst = null)
    {
        foreach (var warning in tracker.CloseCreated(preferredFirst))
        {
            diagnostics.Add(new SolidWorksDiagnostic(
                "SW-SYNC-CLEANUP",
                SolidWorksDiagnosticSeverity.Warning,
                "documents",
                warning));
        }

        if (tracker.CleanupStatus == SolidWorksCleanupStatus.Verified)
            return;
        if (diagnostics.Any(item => item.Code == "SW-SYNC-CLEANUP-STATUS"))
            return;

        diagnostics.Add(Error(
            "SW-SYNC-CLEANUP-STATUS",
            "documents",
            "Document cleanup is " + tracker.CleanupStatus + "; repeat import cannot be considered successful."));
    }

    private static void AddLoadWarnings(List<SolidWorksDiagnostic> diagnostics, int warnings)
    {
        foreach (var flag in SolidWorksWarningDecoder.DecodeLoadWarnings(warnings))
        {
            diagnostics.Add(new SolidWorksDiagnostic(
                "SW-SYNC-LOAD-WARNING",
                SolidWorksDiagnosticSeverity.Warning,
                "assembly",
                "Open warning " + flag.Name + " (" + flag.Value.ToString(CultureInfo.InvariantCulture) + ")."));
        }
    }

    private static void AddSaveWarnings(List<SolidWorksDiagnostic> diagnostics, int warnings)
    {
        foreach (var flag in SolidWorksWarningDecoder.DecodeSaveWarnings(warnings))
        {
            diagnostics.Add(new SolidWorksDiagnostic(
                "SW-SYNC-SAVE-WARNING",
                SolidWorksDiagnosticSeverity.Warning,
                "assembly",
                "Save warning " + flag.Name + " (" + flag.Value.ToString(CultureInfo.InvariantCulture) + ")."));
        }
    }

    private static bool TryReadTransform(
        Component2 component,
        out Matrix4x4D transform,
        out string error)
    {
        var mathTransform = component.GetTotalTransform(false);
        if (mathTransform?.ArrayData is not double[] data)
        {
            transform = default;
            error = "MathTransform.ArrayData is unavailable.";
            return false;
        }

        return SolidWorksTransformConverter.TryFromArrayData(data, out transform, out error);
    }

    private static IEnumerable<SolidWorksDiagnostic> ConvertPackageDiagnostics(
        IEnumerable<PackageDiagnostic> diagnostics) =>
        diagnostics.Select(item => new SolidWorksDiagnostic(
            item.Code,
            item.Severity == PackageDiagnosticSeverity.Error
                ? SolidWorksDiagnosticSeverity.Error
                : SolidWorksDiagnosticSeverity.Warning,
            item.Path,
            item.Message));

    private static SolidWorksDiagnostic Error(string code, string path, string message) =>
        new(code, SolidWorksDiagnosticSeverity.Error, path, message);

    private static SolidWorksDiagnostic Warning(string code, string path, string message) =>
        new(code, SolidWorksDiagnosticSeverity.Warning, path, message);
}

/// <summary>
/// Accumulates insertion COM calls and per-occurrence timing so a benchmark can separate
/// insertion, transform application and identity registration instead of one aggregate number.
/// </summary>
internal sealed class SolidWorksInsertionRecorder
{
    private readonly List<SolidWorksInsertionSample> _samples = new();
    private int _addComponentCalls;
    private int _batchAddCalls;
    private int _transformCalls;
    private int _identityReadCalls;
    private int _renameCalls;
    private long _addComponentMs;
    private long _batchAddMs;
    private long _transformMs;
    private long _identityReadMs;
    private long _renameMs;

    public void AddSequential(string occurrenceName, long insertMs, long transformMs, long identityMs)
    {
        _addComponentCalls++;
        _addComponentMs += insertMs;
        _transformCalls++;
        _transformMs += transformMs;
        AddSample(occurrenceName, insertMs, transformMs, identityMs);
    }

    public void BatchCall(long milliseconds)
    {
        _batchAddCalls++;
        _batchAddMs += milliseconds;
    }

    public void AddBatched(string occurrenceName, long attributedInsertMs, long identityMs) =>
        AddSample(occurrenceName, attributedInsertMs, 0, identityMs);

    public void Rename(long milliseconds)
    {
        _renameCalls++;
        _renameMs += milliseconds;
    }

    public SolidWorksInsertionMetrics Build(string strategy) =>
        new(
            strategy,
            _addComponentCalls,
            _batchAddCalls,
            _transformCalls,
            _identityReadCalls,
            _renameCalls,
            _addComponentMs,
            _batchAddMs,
            _transformMs,
            _identityReadMs,
            _renameMs,
            _samples.ToArray());

    private void AddSample(string occurrenceName, long insertMs, long transformMs, long identityMs)
    {
        _identityReadCalls++;
        _identityReadMs += identityMs;
        _samples.Add(new SolidWorksInsertionSample(
            occurrenceName,
            "Add",
            insertMs,
            transformMs,
            identityMs,
            0));
    }
}

/// <summary>
/// Accumulates the native Part document lifecycle so an apply can separate explicit opening,
/// assembly activation, ownership tracking and closing from the insertion work itself.
/// </summary>
internal sealed class SolidWorksPartLoadRecorder
{
    private int _openCalls;
    private int _activateCalls;
    private int _closeCalls;
    private int _trackedDocuments;
    private long _openMs;
    private long _activateMs;
    private long _closeMs;
    private long _trackMs;

    public void Open(int calls, long milliseconds)
    {
        _openCalls += calls;
        _openMs += milliseconds;
    }

    public void Activate(long milliseconds)
    {
        _activateCalls++;
        _activateMs += milliseconds;
    }

    public void Track(int documents, long milliseconds)
    {
        _trackedDocuments += documents;
        _trackMs += milliseconds;
    }

    public void Close(int calls, long milliseconds)
    {
        _closeCalls += calls;
        _closeMs += milliseconds;
    }

    public SolidWorksPartLoadMetrics Build(string mode) =>
        new(
            mode,
            _openCalls,
            _activateCalls,
            _closeCalls,
            _trackedDocuments,
            _openMs,
            _activateMs,
            _closeMs,
            _trackMs);
}

/// <summary>Counts the COM round-trips performed by one verification pass.</summary>
internal sealed class SolidWorksComCallCounter
{
    public int GetComponentsCalls;
    public int GetIdCalls;
    public int GetComponentByIdCalls;
    public int PathReads;
    public int TransformReads;
}
