using System.Globalization;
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
    SolidWorksDocumentLifecycle Lifecycle);

/// <summary>
/// Applies a deterministic repeat-import plan to an assembly whose Bridge ownership state file
/// is present. The assembly is opened, changed in place and saved; it is never recreated and
/// no component is deleted.
/// </summary>
public sealed class SolidWorksAssemblySyncService
{
    private readonly ISldWorks _solidWorks;

    public SolidWorksAssemblySyncService(ISldWorks solidWorks)
    {
        _solidWorks = solidWorks ?? throw new ArgumentNullException(nameof(solidWorks));
    }

    public SolidWorksAssemblySyncResult Sync(
        string assemblyPath,
        PackageReadResult package,
        SolidWorksImportPlan importPlan,
        SolidWorksPlacementPlan placementPlan,
        SolidWorksPlacedBoardOccurrence? board = null)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(importPlan);
        ArgumentNullException.ThrowIfNull(placementPlan);

        var diagnostics = new List<SolidWorksDiagnostic>();
        var tracker = SolidWorksDocumentTracker.Capture(_solidWorks);
        var warnings = new List<string>();
        var path = string.Empty;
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

        if (!File.Exists(path))
        {
            diagnostics.Add(Error("SW-SYNC-105", path, "The bridge assembly is missing."));
            return Failure(path, diagnostics, warnings, tracker);
        }

        var statePath = BridgeAssemblyState.SidePathFor(path);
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

        if (_solidWorks.GetOpenDocument(path) is not null)
        {
            diagnostics.Add(Error(
                "SW-SYNC-108",
                path,
                "The bridge assembly is already open; its saved state cannot be confirmed."));
            return Failure(path, diagnostics, warnings, tracker);
        }

        var openErrors = 0;
        var openWarnings = 0;
        var document = _solidWorks.OpenDoc6(
            path,
            (int)swDocumentTypes_e.swDocASSEMBLY,
            (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
            string.Empty,
            ref openErrors,
            ref openWarnings) as ModelDoc2;
        AddLoadWarnings(diagnostics, openWarnings);
        if (document is null || openErrors != 0 || document.GetType() != (int)swDocumentTypes_e.swDocASSEMBLY)
        {
            diagnostics.Add(Error("SW-SYNC-109", path, "The bridge assembly could not be opened as an assembly."));
            return Failure(path, diagnostics, warnings, tracker);
        }

        tracker.Track(document, openWarnings);
        var assembly = document as AssemblyDoc;
        if (assembly is null)
        {
            diagnostics.Add(Error("SW-SYNC-110", path, "AssemblyDoc is unavailable."));
            CloseAndReport(diagnostics, tracker, document);
            return Failure(path, diagnostics, warnings, tracker);
        }

        var actual = ReadComponents(assembly, diagnostics);
        if (actual is null || diagnostics.Any(item => item.Severity == SolidWorksDiagnosticSeverity.Error))
        {
            CloseAndReport(diagnostics, tracker, document);
            return Failure(path, diagnostics, warnings, tracker);
        }

        var occurrences = placementPlan.Requests
            .Select(request => new SolidWorksPlacedOccurrence(
                request.ComponentId,
                request.Designator,
                request.BodyOrdinal,
                request.NativePartPath,
                request.Transform))
            .ToArray();
        var plan = SolidWorksAssemblySyncPlanner.Build(occurrences, state, actual, path);
        diagnostics.AddRange(plan.Diagnostics);
        if (!plan.CanApply)
        {
            diagnostics.Add(Error("SW-SYNC-111", path, "Repeat import was blocked before any assembly change."));
            CloseAndReport(diagnostics, tracker, document);
            return Failure(path, diagnostics, warnings, tracker);
        }

        var boardConflict = CheckBoard(state, actual, board, diagnostics);
        if (boardConflict)
        {
            CloseAndReport(diagnostics, tracker, document);
            return Failure(path, diagnostics, warnings, tracker);
        }

        var requests = occurrences.ToDictionary(
            item => SolidWorksAssemblySyncPlanner.BuildKey(item.ComponentId, item.BodyOrdinal),
            StringComparer.Ordinal);
        var neededParts = plan.Decisions
            .Where(item => item.Action is SolidWorksSyncAction.Add or SolidWorksSyncAction.ReplaceGeometry)
            .Select(item => requests[item.Key].NativePartPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (!LoadUniqueParts(neededParts, tracker, diagnostics))
        {
            CloseAndReport(diagnostics, tracker, document);
            return Failure(path, diagnostics, warnings, tracker);
        }

        var applied = 0;
        foreach (var decision in plan.Decisions)
        {
            var request = requests[decision.Key];
            switch (decision.Action)
            {
                case SolidWorksSyncAction.Add:
                    applied += AddComponent(assembly, request, decision.OccurrenceName, tracker, diagnostics);
                    break;
                case SolidWorksSyncAction.ReplaceGeometry:
                    applied += ReplaceGeometry(assembly, request, decision, state, diagnostics);
                    break;
                case SolidWorksSyncAction.Preserve:
                case SolidWorksSyncAction.MarkStale:
                case SolidWorksSyncAction.Conflict:
                    break;
            }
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
            return Failure(path, diagnostics, warnings, tracker);
        }

        var saveErrors = 0;
        var saveWarnings = 0;
        var saved = document.Save3(
            (int)swSaveAsOptions_e.swSaveAsOptions_Silent,
            ref saveErrors,
            ref saveWarnings);
        AddSaveWarnings(diagnostics, saveWarnings);
        if (!SolidWorksFileGuard.IsSaveSuccessful(saved, saveErrors, path))
        {
            diagnostics.Add(Error(
                "SW-SYNC-113",
                path,
                "Saving the synchronized assembly failed (errors=" +
                saveErrors.ToString(CultureInfo.InvariantCulture) + ")."));
            CloseAndReport(diagnostics, tracker, document);
            return Failure(path, diagnostics, warnings, tracker);
        }

        var nextState = BuildNextState(state, plan, requests);
        try
        {
            BridgeAssemblyStateStore.Write(statePath, nextState);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            diagnostics.Add(Error(
                "SW-SYNC-114",
                statePath,
                "The assembly was saved but its bridge state could not be updated: " + ex.GetType().Name + "."));
            CloseAndReport(diagnostics, tracker, document);
            return Failure(path, diagnostics, warnings, tracker);
        }

        CloseAndReport(diagnostics, tracker, document);
        warnings.AddRange(plan.Diagnostics
            .Where(item => item.Severity == SolidWorksDiagnosticSeverity.Warning)
            .Select(item => item.Message));
        warnings.AddRange(tracker.Warnings);

        var success = diagnostics.All(item => item.Severity != SolidWorksDiagnosticSeverity.Error)
            && tracker.CleanupStatus == SolidWorksCleanupStatus.Verified;
        if (!success && !diagnostics.Any(item => item.Severity == SolidWorksDiagnosticSeverity.Error))
        {
            diagnostics.Add(Error(
                "SW-SYNC-CLEANUP-STATUS",
                "documents",
                "Document cleanup is " + tracker.CleanupStatus + "; repeat import cannot be considered successful."));
        }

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
            tracker.Snapshot());
    }

    private static bool CheckBoard(
        BridgeAssemblyState state,
        IReadOnlyList<SolidWorksAssemblyComponentSnapshot> actual,
        SolidWorksPlacedBoardOccurrence? board,
        List<SolidWorksDiagnostic> diagnostics)
    {
        if (state.Board is null)
            return false;

        var component = actual.FirstOrDefault(item =>
            string.Equals(item.OccurrenceName, state.Board.OccurrenceName, StringComparison.Ordinal));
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
        }

        return false;
    }

    private static List<SolidWorksAssemblyComponentSnapshot>? ReadComponents(
        AssemblyDoc assembly,
        List<SolidWorksDiagnostic> diagnostics)
    {
        var components = new List<SolidWorksAssemblyComponentSnapshot>();
        if (assembly.GetComponents(false) is not object[] items)
        {
            diagnostics.Add(Error("SW-SYNC-118", "assembly", "GetComponents returned no components."));
            return null;
        }

        foreach (var item in items)
        {
            if (item is not Component2 component)
            {
                diagnostics.Add(Error("SW-SYNC-119", "assembly", "An assembly component is not a Component2."));
                return null;
            }

            var name = component.Name2 ?? component.Name ?? string.Empty;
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

            bool fixedState;
            try
            {
                fixedState = component.IsFixed();
            }
            catch (Exception ex)
            {
                diagnostics.Add(Error("SW-SYNC-122", name, "Occurrence fixed state could not be read: " + ex.GetType().Name + "."));
                return null;
            }

            components.Add(new SolidWorksAssemblyComponentSnapshot(
                name,
                SolidWorksAssemblySyncPlanner.PartFileName(component.GetPathName()),
                matrix,
                fixedState));
        }

        return components;
    }

    private bool LoadUniqueParts(
        IReadOnlyCollection<string> paths,
        SolidWorksDocumentTracker tracker,
        List<SolidWorksDiagnostic> diagnostics)
    {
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

    private int AddComponent(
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
            return 0;
        }

        try
        {
            component.Name2 = occurrenceName;
        }
        catch (Exception ex)
        {
            diagnostics.Add(Error(
                "SW-SYNC-126",
                occurrence.Designator,
                "The new occurrence could not be named: " + ex.GetType().Name + "."));
            return 0;
        }

        if (component.GetModelDoc2() is ModelDoc2 part)
            tracker.Track(part);

        return ApplyTransform(component, occurrence.RequestedTransform, occurrence.Designator, diagnostics) ? 1 : 0;
    }

    private int ReplaceGeometry(
        AssemblyDoc assembly,
        SolidWorksPlacedOccurrence request,
        SolidWorksSyncDecision decision,
        BridgeAssemblyState state,
        List<SolidWorksDiagnostic> diagnostics)
    {
        var component = (assembly.GetComponents(false) as object[])?
            .OfType<Component2>()
            .FirstOrDefault(item => string.Equals(
                item.Name2 ?? item.Name ?? string.Empty,
                decision.OccurrenceName,
                StringComparison.Ordinal));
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
                diagnostics.Add(Warning(
                    "SW-SYNC-128",
                    decision.OccurrenceName,
                    "ReplaceReference returned " + result.ToString(CultureInfo.InvariantCulture) + "; verifying the part path."));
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

    private static BridgeAssemblyState BuildNextState(
        BridgeAssemblyState state,
        SolidWorksSyncPlan plan,
        IReadOnlyDictionary<string, SolidWorksPlacedOccurrence> requests)
    {
        var entities = state.Entities.Select(entity => entity with { Status = BridgeAssemblyEntityStatus.Stale }).ToList();
        var byName = entities.ToDictionary(item => item.OccurrenceName, StringComparer.Ordinal);
        foreach (var decision in plan.Decisions.Where(item =>
                     item.Action is SolidWorksSyncAction.Preserve
                         or SolidWorksSyncAction.ReplaceGeometry
                         or SolidWorksSyncAction.Add))
        {
            var request = requests[decision.Key];
            var transform = decision.Action == SolidWorksSyncAction.Add
                ? request.RequestedTransform
                : byName[decision.OccurrenceName].AppliedTransform;
            var entity = new BridgeAssemblyEntity(
                request.ComponentId,
                request.BodyOrdinal,
                request.Designator,
                decision.OccurrenceName,
                SolidWorksAssemblySyncPlanner.PartFileName(request.NativePartPath),
                transform,
                BridgeAssemblyEntityStatus.Active);
            byName[decision.OccurrenceName] = entity;
            var removed = entities.RemoveAll(item =>
                string.Equals(item.OccurrenceName, decision.OccurrenceName, StringComparison.Ordinal));
            if (removed == 0)
                entities.Add(entity);
        }

        return state with { Entities = entities };
    }

    private SolidWorksAssemblySyncResult Failure(
        string path,
        List<SolidWorksDiagnostic> diagnostics,
        List<string> warnings,
        SolidWorksDocumentTracker tracker)
    {
        warnings.AddRange(tracker.Warnings);
        return new SolidWorksAssemblySyncResult(
            path,
            "failed",
            false,
            0,
            0,
            0,
            0,
            diagnostics.Count(item => item.Code.StartsWith("SW-SYNC-", StringComparison.Ordinal)
                && item.Severity == SolidWorksDiagnosticSeverity.Error),
            warnings,
            diagnostics,
            tracker.Snapshot());
    }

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
