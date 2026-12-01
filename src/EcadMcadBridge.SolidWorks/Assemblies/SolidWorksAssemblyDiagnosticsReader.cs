using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Interop;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>Result of a strictly read-only inspection of an existing bridge assembly.</summary>
public sealed record SolidWorksAssemblyReadResult(
    bool Success,
    IReadOnlyList<SolidWorksAssemblyComponentSnapshot> Components,
    IReadOnlyList<string> Warnings,
    string? Error,
    SolidWorksDocumentLifecycle? Lifecycle = null);

/// <summary>
/// Reads the live occurrence inventory without saving, adding, replacing or deleting anything.
/// It connects only to an already running SOLIDWORKS instance and closes only documents it opened.
/// </summary>
public sealed class SolidWorksAssemblyDiagnosticsReader
{
    private readonly ISldWorks _solidWorks;

    public SolidWorksAssemblyDiagnosticsReader(ISldWorks solidWorks)
    {
        ArgumentNullException.ThrowIfNull(solidWorks);
        _solidWorks = solidWorks;
    }

    public SolidWorksAssemblyReadResult Read(string assemblyPath, bool allowEmptyAssembly = false)
    {
        var warnings = new List<string>();
        SolidWorksDocumentTracker tracker;
        try
        {
            tracker = SolidWorksDocumentTracker.Capture(_solidWorks);
        }
        catch (Exception ex)
        {
            return Failure("The open-document baseline could not be captured: " + ex.GetType().Name + ".");
        }

        if (!tracker.BaselineAvailable)
        {
            return Failure(
                "The open-document baseline is " + tracker.BaselineStatus +
                "; actual assembly ownership could not be confirmed.",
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
        var diagnostics = new List<SolidWorksDiagnostic>();
        try
        {
            document = _solidWorks.GetOpenDocument(path) as ModelDoc2;
            if (document is not null)
            {
                warnings.Add("The assembly was already open; its live in-memory inventory was inspected.");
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
                    warnings.Add("SOLIDWORKS reported the assembly as already open; no document was closed.");
                }

                closeDocument = tracker.Track(document, loadWarnings);
                if (document is null || errors != 0 || document.GetType() != (int)swDocumentTypes_e.swDocASSEMBLY)
                {
                    return Failure(
                        "The bridge assembly could not be opened as an assembly.",
                        CloseIfNeeded(tracker, document, closeDocument));
                }
            }

            var assembly = document as AssemblyDoc;
            if (assembly is null)
            {
                return Failure(
                    "AssemblyDoc is unavailable.",
                    CloseIfNeeded(tracker, document, closeDocument));
            }

            var components = SolidWorksAssemblySyncService.ReadComponents(
                assembly,
                diagnostics,
                allowEmptyAssembly);
            if (components is null || diagnostics.Any(item => item.Severity == SolidWorksDiagnosticSeverity.Error))
            {
                var reason = diagnostics.FirstOrDefault(item => item.Severity == SolidWorksDiagnosticSeverity.Error);
                return Failure(
                    reason is null
                        ? "The assembly inventory could not be read."
                        : reason.Message,
                    CloseIfNeeded(tracker, document, closeDocument));
            }

            warnings.AddRange(tracker.CloseCreated());
            if (closeDocument && tracker.CleanupStatus != SolidWorksCleanupStatus.Verified
                && _solidWorks.GetOpenDocument(path) is not null)
            {
                // Fail-closed cleanup closes nothing while any post-baseline document lacks proven
                // ownership. A read-only inspection must still not leave the assembly it opened in
                // the session, so the root document is closed on its own; remaining references stay
                // open and are reported.
                try
                {
                    _solidWorks.CloseDoc(document.GetTitle());
                }
                catch (Exception ex)
                {
                    warnings.Add("The inspected assembly could not be closed: " + ex.GetType().Name + ".");
                }

                if (_solidWorks.GetOpenDocument(path) is not null)
                    warnings.Add("The inspected assembly is still open after the read-only inspection.");
            }

            return new SolidWorksAssemblyReadResult(
                true,
                components,
                warnings,
                null,
                tracker.Snapshot());
        }
        catch (Exception ex)
        {
            return Failure(
                "Assembly inspection failed: " + ex.GetType().Name + ".",
                CloseIfNeeded(tracker, document, closeDocument));
        }
    }

    private static SolidWorksDocumentLifecycle CloseIfNeeded(
        SolidWorksDocumentTracker tracker,
        ModelDoc2? document,
        bool closeDocument)
    {
        if (!closeDocument || document is null)
            return tracker.Snapshot();

        tracker.CloseCreated(document);
        return tracker.Snapshot();
    }

    private static SolidWorksAssemblyReadResult Failure(
        string error,
        SolidWorksDocumentLifecycle? lifecycle = null) =>
        new(false, Array.Empty<SolidWorksAssemblyComponentSnapshot>(), Array.Empty<string>(), error, lifecycle);
}
