using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Interop;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>Documents Bridge can prove it caused to load while reading an assembly.</summary>
public sealed record SolidWorksAssemblyDocumentScope(
    int ComponentOccurrences,
    int DistinctComponentPaths,
    int UnresolvedComponentPaths,
    int TrackedDocuments);

/// <summary>Result of a strictly read-only inspection of an existing bridge assembly.</summary>
public sealed record SolidWorksAssemblyReadResult(
    bool Success,
    IReadOnlyList<SolidWorksAssemblyComponentSnapshot> Components,
    IReadOnlyList<string> Warnings,
    string? Error,
    SolidWorksDocumentLifecycle? Lifecycle = null,
    SolidWorksAssemblyDocumentScope? DocumentScope = null,
    BridgeInventoryDiagnostics? InventoryDiagnostics = null);

/// <summary>
/// Reads the live occurrence inventory without saving, adding, replacing or deleting anything.
/// It connects only to an already running SOLIDWORKS instance and closes only documents it
/// positively opened, including the component documents loaded by opening the assembly.
/// </summary>
public sealed class SolidWorksAssemblyDiagnosticsReader
{
    private readonly ISldWorks _solidWorks;

    public SolidWorksAssemblyDiagnosticsReader(ISldWorks solidWorks)
    {
        ArgumentNullException.ThrowIfNull(solidWorks);
        _solidWorks = solidWorks;
    }

    public SolidWorksAssemblyReadResult Read(
        string assemblyPath,
        bool allowEmptyAssembly = false,
        Action<string>? progress = null)
    {
        var warnings = new List<string>();
        SolidWorksDocumentTracker tracker;
        try
        {
            tracker = SolidWorksDocumentTracker.Capture(_solidWorks);
        }
        catch (Exception ex)
        {
            return Failure(
                "SW-DOC-160: The open-document baseline could not be captured: " +
                ex.GetType().Name + ".");
        }

        if (!tracker.BaselineAvailable)
        {
            return Failure(
                "SW-DOC-160: The open-document baseline is " + tracker.BaselineStatus +
                "; actual assembly ownership and cleanup could not be confirmed.",
                tracker.Snapshot());
        }

        string path;
        try
        {
            path = Path.GetFullPath(assemblyPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Failure("Assembly path is invalid: " + ex.GetType().Name + ".", tracker.Snapshot());
        }

        if (!File.Exists(path))
        {
            return Failure("The bridge assembly is missing: " + path, tracker.Snapshot());
        }

        ModelDoc2? document = null;
        var closeDocument = false;
        var scope = new SolidWorksAssemblyDocumentScope(0, 0, 0, 0);
        var diagnostics = new List<SolidWorksDiagnostic>();
        try
        {
            document = _solidWorks.GetOpenDocument(path) as ModelDoc2;
            if (document is not null)
            {
                warnings.Add(
                    "SW-DOC-165: The assembly was already open; its live in-memory inventory was " +
                    "inspected and it will not be closed.");
            }
            else
            {
                var errors = 0;
                var loadWarnings = 0;
                document = _solidWorks.OpenDoc6(
                    path,
                    (int)swDocumentTypes_e.swDocASSEMBLY,
                    (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
                    string.Empty,
                    ref errors,
                    ref loadWarnings) as ModelDoc2;
                if ((loadWarnings & (int)swFileLoadWarning_e.swFileLoadWarning_AlreadyOpen) != 0)
                {
                    warnings.Add(
                        "SW-DOC-165: SOLIDWORKS reported the assembly as already open; " +
                        "no document was closed.");
                }

                closeDocument = tracker.Track(document, loadWarnings);
                if (document is null || errors != 0 || document.GetType() != (int)swDocumentTypes_e.swDocASSEMBLY)
                {
                    return Failure(
                        "The bridge assembly could not be opened as an assembly.",
                        CloseAndReport(tracker, document, closeDocument, path, warnings, scope, progress),
                        scope,
                        warnings);
                }
            }

            progress?.Invoke("preview-documents-track");
            var assembly = document as AssemblyDoc;
            if (assembly is null)
            {
                return Failure(
                    "AssemblyDoc is unavailable.",
                    CloseAndReport(tracker, document, closeDocument, path, warnings, scope, progress),
                    scope,
                    warnings);
            }

            var tracked = SolidWorksAssemblySyncService.TrackOpenAssemblyComponents(assembly, tracker);
            scope = new SolidWorksAssemblyDocumentScope(
                tracked.Components,
                tracked.DistinctPaths,
                tracked.UnresolvedPaths,
                tracked.TrackedDocuments);
            if (scope.UnresolvedComponentPaths > 0)
            {
                warnings.Add(
                    "SW-DOC-161: " + scope.UnresolvedComponentPaths +
                    " assembly component document path(s) could not be resolved; their document " +
                    "ownership is ambiguous and they were left untouched.");
            }

            progress?.Invoke("preview-components-read");
            BridgeInventoryDiagnostics? inventoryDiagnostics = null;
            var components = SolidWorksAssemblySyncService.ReadComponents(
                assembly,
                diagnostics,
                allowEmptyAssembly,
                reportInventory: value => inventoryDiagnostics = value);
            if (components is null || diagnostics.Any(item => item.Severity == SolidWorksDiagnosticSeverity.Error))
            {
                var reason = diagnostics.FirstOrDefault(item => item.Severity == SolidWorksDiagnosticSeverity.Error);
                return Failure(
                    reason is null
                        ? "The assembly inventory could not be read."
                        : reason.Message,
                    CloseAndReport(tracker, document, closeDocument, path, warnings, scope, progress),
                    scope,
                    warnings,
                    inventoryDiagnostics);
            }

            var lifecycle = CloseAndReport(
                tracker,
                document,
                closeDocument,
                path,
                warnings,
                scope,
                progress);
            return new SolidWorksAssemblyReadResult(
                true,
                components,
                warnings,
                null,
                lifecycle,
                scope,
                inventoryDiagnostics);
        }
        catch (Exception ex)
        {
            return Failure(
                "Assembly inspection failed: " + ex.GetType().Name + ".",
                CloseAndReport(tracker, document, closeDocument, path, warnings, scope, progress),
                scope,
                warnings);
        }
    }

    private SolidWorksDocumentLifecycle CloseAndReport(
        SolidWorksDocumentTracker tracker,
        ModelDoc2? document,
        bool closeDocument,
        string path,
        List<string> warnings,
        SolidWorksAssemblyDocumentScope scope,
        Action<string>? progress)
    {
        if (!closeDocument || document is null)
            return tracker.Snapshot();

        progress?.Invoke("preview-documents-cleanup");
        warnings.AddRange(tracker.CloseCreated(document));
        progress?.Invoke("preview-documents-cleanup:" + tracker.CleanupStatus);

        if (tracker.CleanupStatus == SolidWorksCleanupStatus.Verified)
            return tracker.Snapshot();

        var lifecycle = tracker.Snapshot();
        warnings.Add(
            "SW-DOC-162: Document cleanup is " + tracker.CleanupStatus +
            " (baseline=" + lifecycle.BaselineDocuments.ToString(System.Globalization.CultureInfo.InvariantCulture) +
            ", created=" + lifecycle.CreatedDocuments.ToString(System.Globalization.CultureInfo.InvariantCulture) +
            ", closed=" + lifecycle.ClosedDocuments.ToString(System.Globalization.CultureInfo.InvariantCulture) +
            ", remaining=" + lifecycle.RemainingCreatedDocuments.ToString(System.Globalization.CultureInfo.InvariantCulture) +
            ", componentPaths=" + scope.DistinctComponentPaths.ToString(System.Globalization.CultureInfo.InvariantCulture) +
            ", trackedDocuments=" + scope.TrackedDocuments.ToString(System.Globalization.CultureInfo.InvariantCulture) +
            ").");

        if (tracker.ComUnavailable)
        {
            warnings.Add(
                "SW-DOC-163: SOLIDWORKS COM/RPC is unavailable; no further document operation " +
                "was attempted.");
            return tracker.Snapshot();
        }

        bool assemblyOpen;
        try
        {
            assemblyOpen = _solidWorks.GetOpenDocument(path) is not null;
        }
        catch (Exception ex)
        {
            warnings.Add(
                "SW-DOC-163: The open-document state could not be read after cleanup: " +
                ex.GetType().Name + ".");
            return tracker.Snapshot();
        }

        if (!assemblyOpen)
            return tracker.Snapshot();

        if (tracker.CloseOwned(document, out var reason))
        {
            warnings.Add(
                "SW-DOC-164: The inspected assembly was closed separately after fail-closed cleanup " +
                "left other documents open.");
        }
        else
        {
            warnings.Add(
                "SW-DOC-164: The inspected assembly is still open after cleanup: " + reason + ".");
        }

        return tracker.Snapshot();
    }

    private static SolidWorksAssemblyReadResult Failure(
        string error,
        SolidWorksDocumentLifecycle? lifecycle = null,
        SolidWorksAssemblyDocumentScope? scope = null,
        IReadOnlyList<string>? warnings = null,
        BridgeInventoryDiagnostics? inventoryDiagnostics = null) =>
        new(
            false,
            Array.Empty<SolidWorksAssemblyComponentSnapshot>(),
            warnings ?? Array.Empty<string>(),
            error,
            lifecycle,
            scope,
            inventoryDiagnostics);
}
