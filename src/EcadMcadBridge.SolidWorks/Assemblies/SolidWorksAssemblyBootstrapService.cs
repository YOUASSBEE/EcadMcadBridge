using System.Globalization;
using EcadMcadBridge.Core.Placement;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Interop;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace EcadMcadBridge.SolidWorks.Assemblies;

public sealed record SolidWorksBootstrapResult(
    bool Success,
    string AssemblyPath,
    string SideCarPath,
    string AssemblyFileName,
    int ComponentCount,
    string? ConfirmedSyncId,
    string? SchemaVersion,
    bool LiveInventoryVerified,
    bool StateVerified,
    string? Error,
    IReadOnlyList<SolidWorksDiagnostic> Diagnostics,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Creates the first Bridge-owned SOLIDWORKS assembly. D-031: only a brand-new, empty assembly
/// may be initialized; existing assemblies keep failing closed through the normal preview/apply
/// ownership gate.
/// </summary>
public sealed class SolidWorksAssemblyBootstrapService
{
    private readonly ISldWorks? _solidWorks;
    private readonly Func<string, SolidWorksAssemblyReadResult> _readAssembly;

    public SolidWorksAssemblyBootstrapService(ISldWorks solidWorks)
        : this(
            solidWorks,
            path => new SolidWorksAssemblyDiagnosticsReader(solidWorks).Read(path, allowEmptyAssembly: true))
    {
    }

    internal SolidWorksAssemblyBootstrapService(
        Func<string, SolidWorksAssemblyReadResult> readAssembly) =>
        (_solidWorks, _readAssembly) = (null, readAssembly);

    private SolidWorksAssemblyBootstrapService(
        ISldWorks solidWorks,
        Func<string, SolidWorksAssemblyReadResult> readAssembly)
    {
        _solidWorks = solidWorks ?? throw new ArgumentNullException(nameof(solidWorks));
        _readAssembly = readAssembly ?? throw new ArgumentNullException(nameof(readAssembly));
    }

    /// <summary>Creates a new empty assembly from a template, verifies it, then writes the side-car.</summary>
    public SolidWorksBootstrapResult CreateEmpty(
        string templatePath,
        string assemblyPath,
        DateTimeOffset? timestampUtc = null)
    {
        var diagnostics = new List<SolidWorksDiagnostic>();
        var warnings = new List<string>();
        string path;
        try
        {
            path = Path.GetFullPath(assemblyPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Failure(assemblyPath, "Assembly path is invalid: " + ex.GetType().Name + ".", diagnostics, warnings);
        }

        var sidePath = BridgeAssemblyState.SidePathFor(path);
        var targetReason = string.Empty;
        if (_solidWorks is null)
            return Failure(path, "SOLIDWORKS is unavailable.", diagnostics, warnings);

        if (string.IsNullOrWhiteSpace(templatePath) || !File.Exists(templatePath))
            return Failure(path, "Assembly template is missing.", diagnostics, warnings);

        SolidWorksDocumentTracker tracker;
        try
        {
            tracker = SolidWorksDocumentTracker.Capture(_solidWorks);
        }
        catch (Exception ex)
        {
            return Failure(path, "The open-document baseline could not be captured: " + ex.GetType().Name + ".", diagnostics, warnings);
        }

        if (!tracker.BaselineAvailable)
            return Failure(
                path,
                "The open-document baseline is " + tracker.BaselineStatus +
                "; a new assembly cannot be proven distinct from user documents.",
                diagnostics,
                warnings);

        if (File.Exists(path) || Directory.Exists(path)
            || File.Exists(sidePath)
            || !SolidWorksFileGuard.TryValidateNewTarget(path, _solidWorks, out targetReason))
        {
            return Failure(
                path,
                string.IsNullOrWhiteSpace(targetReason)
                    ? "The target assembly or its state already exists."
                    : targetReason,
                diagnostics,
                warnings);
        }

        ModelDoc2? document = null;
        try
        {
            try
            {
                document = _solidWorks.NewDocument(templatePath, 0, 0, 0) as ModelDoc2;
            }
            catch (Exception ex)
            {
                return Failure(path, "NewDocument failed: " + ex.GetType().Name + ".", diagnostics, warnings, tracker);
            }

            if (document is null || document.GetType() != (int)swDocumentTypes_e.swDocASSEMBLY)
            {
                return Failure(path, "NewDocument did not create an assembly.", diagnostics, warnings, tracker);
            }

            if (!tracker.Track(document))
                return Failure(path, "The new assembly could not be tracked as Bridge-owned.", diagnostics, warnings, tracker);

            var title = document.GetTitle();
            var activateErrors = 0;
            var active = _solidWorks.ActivateDoc3(title, false, 0, ref activateErrors) as ModelDoc2;
            if (active is null || activateErrors != 0)
                return Failure(path, "The new assembly could not be activated.", diagnostics, warnings, tracker);

            var assembly = document as AssemblyDoc;
            if (assembly is null)
                return Failure(path, "AssemblyDoc is unavailable.", diagnostics, warnings, tracker);

            var componentCount = CountComponents(assembly);
            if (componentCount != 0)
            {
                return Failure(
                    path,
                    "The new assembly contains " + componentCount.ToString(CultureInfo.InvariantCulture) +
                    " component(s) before save; empty baseline refused.",
                    diagnostics,
                    warnings,
                    tracker);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var extension = document.Extension;
            if (extension is null)
                return Failure(path, "ModelDoc2.Extension is unavailable.", diagnostics, warnings, tracker);

            var saveErrors = 0;
            var saveWarnings = 0;
            bool saved;
            try
            {
                saved = extension.SaveAs3(
                    path,
                    (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
                    (int)swSaveAsOptions_e.swSaveAsOptions_Silent,
                    null,
                    null,
                    ref saveErrors,
                    ref saveWarnings);
            }
            catch (Exception ex)
            {
                return Failure(path, "SaveAs3 failed: " + ex.GetType().Name + ".", diagnostics, warnings, tracker);
            }

            if (!SolidWorksFileGuard.IsSaveSuccessful(saved, saveErrors, path))
            {
                return Failure(
                    path,
                    "Saving the new assembly failed (returned=" +
                    saved.ToString(CultureInfo.InvariantCulture) +
                    ", errors=" + saveErrors.ToString(CultureInfo.InvariantCulture) + ").",
                    diagnostics,
                    warnings,
                    tracker);
            }

            CloseAndReport(diagnostics, tracker, document);
            document = null;

            var openErrors = 0;
            var openWarnings = 0;
            ModelDoc2? reopened;
            try
            {
                reopened = _solidWorks.OpenDoc6(
                    path,
                    (int)swDocumentTypes_e.swDocASSEMBLY,
                    (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
                    string.Empty,
                    ref openErrors,
                    ref openWarnings) as ModelDoc2;
            }
            catch (Exception ex)
            {
                return Failure(path, "Reopen failed: " + ex.GetType().Name + ".", diagnostics, warnings, tracker);
            }

            if (reopened is null || openErrors != 0)
                return Failure(path, "The saved assembly could not be reopened.", diagnostics, warnings, tracker);

            if (!tracker.Track(reopened, openWarnings))
                return Failure(path, "The reopened assembly could not be tracked as Bridge-owned.", diagnostics, warnings, tracker);

            var reopenedAssembly = reopened as AssemblyDoc;
            var reopenedCount = reopenedAssembly is null ? -1 : CountComponents(reopenedAssembly);
            if (reopenedCount != 0)
            {
                return Failure(
                    path,
                    "The reopened assembly contains " + reopenedCount.ToString(CultureInfo.InvariantCulture) +
                    " component(s); empty baseline refused.",
                    diagnostics,
                    warnings,
                    tracker);
            }

            CloseAndReport(diagnostics, tracker, reopened);
            reopened = null;
            if (tracker.CleanupStatus != SolidWorksCleanupStatus.Verified)
                return Failure(path, "Bridge-created documents were not fully closed after verification.", diagnostics, warnings, tracker);
        }
        finally
        {
            CloseAndReport(diagnostics, tracker);
        }

        return Initialize(path, timestampUtc);
    }

    /// <summary>Initializes ownership for an existing, closed, provably empty assembly only.</summary>
    internal SolidWorksBootstrapResult Initialize(string assemblyPath, DateTimeOffset? timestampUtc = null)
    {
        var diagnostics = new List<SolidWorksDiagnostic>();
        var warnings = new List<string>();
        string path;
        try
        {
            path = Path.GetFullPath(assemblyPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Failure(assemblyPath, "Assembly path is invalid: " + ex.GetType().Name + ".", diagnostics, warnings);
        }

        var sidePath = BridgeAssemblyState.SidePathFor(path);
        if (!File.Exists(path))
            return Failure(path, "The bridge assembly is missing.", diagnostics, warnings);
        if (File.Exists(sidePath))
            return Failure(path, "Bridge state already exists; bootstrap never overwrites ownership.", diagnostics, warnings);

        SolidWorksAssemblyReadResult inspection;
        try
        {
            inspection = _readAssembly(path);
        }
        catch (Exception ex)
        {
            return Failure(path, "Assembly inspection failed: " + ex.GetType().Name + ".", diagnostics, warnings);
        }

        warnings.AddRange(inspection.Warnings);
        warnings.AddRange(inspection.Lifecycle?.Warnings ?? Array.Empty<string>());
        if (!inspection.Success)
            return Failure(path, inspection.Error ?? "The assembly inventory could not be read.", diagnostics, warnings);
        if (warnings.Any(item => item.Contains("already open", StringComparison.OrdinalIgnoreCase)))
            return Failure(path, "The assembly is already open; bootstrap refused to claim a live document.", diagnostics, warnings);
        if (inspection.Components.Count != 0)
        {
            return Failure(
                path,
                "The assembly contains " + inspection.Components.Count.ToString(CultureInfo.InvariantCulture) +
                " component(s); bootstrap refuses to claim user content.",
                diagnostics,
                warnings);
        }

        if (inspection.Lifecycle?.CleanupStatus != SolidWorksCleanupStatus.Verified)
            return Failure(path, "Bridge inspection documents were not fully closed.", diagnostics, warnings);

        var empty = new BridgeSyncInventory(Array.Empty<BridgeAssemblyEntity>(), null);
        var timestamp = timestampUtc ?? DateTimeOffset.UtcNow;
        var entry = BridgeSyncHistory.Create(null, null, empty, Array.Empty<BridgeSyncChange>(), timestamp) with
        {
            Status = BridgeSyncStatus.Verified,
            ResultStatus = "bootstrapped-empty-assembly",
            Verified = true,
            After = empty,
            Reason = "A new empty SOLIDWORKS assembly was created and saved by the Bridge.",
        };
        var state = new BridgeAssemblyState(
            BridgeAssemblyState.SchemaName,
            BridgeAssemblyState.SchemaVersionValue,
            Path.GetFileName(path),
            Array.Empty<BridgeAssemblyEntity>(),
            null)
        {
            History = new[] { entry },
            ActiveSyncId = null,
            ConfirmedSyncId = entry.SyncId,
            ConfirmedPackageId = null,
        };

        try
        {
            if (File.Exists(sidePath))
                return Failure(path, "Bridge state appeared during inspection; bootstrap refused to overwrite it.", diagnostics, warnings);
            BridgeAssemblyStateStore.Write(sidePath, state);
        }
        catch (Exception ex)
        {
            return Failure(path, "Bridge state could not be written: " + ex.GetType().Name + ".", diagnostics, warnings);
        }

        var reread = BridgeAssemblyStateStore.TryLoad(sidePath, out var readError);
        if (reread is null)
            return Failure(path, readError, diagnostics, warnings);

        var stateVerified = string.Equals(reread.Schema, BridgeAssemblyState.SchemaName, StringComparison.Ordinal)
            && string.Equals(reread.SchemaVersion, BridgeAssemblyState.SchemaVersionValue, StringComparison.Ordinal)
            && string.Equals(reread.AssemblyFileName, Path.GetFileName(path), StringComparison.OrdinalIgnoreCase)
            && reread.Entities.Count == 0
            && reread.Board is null
            && reread.ActiveSyncId is null
            && string.Equals(reread.ConfirmedSyncId, entry.SyncId, StringComparison.Ordinal)
            && reread.ConfirmedPackageId is null
            && reread.History.Count == 1
            && reread.History[0].Status == BridgeSyncStatus.Verified
            && reread.History[0].Verified
            && reread.History[0].After is { Entities.Count: 0, Board: null };

        var health = new BridgeSyncDiagnosticsService().Diagnose(
            path,
            inspection.Components,
            null,
            warnings);
        var liveVerified = health.ActualAssemblyVerified && health.RepeatSyncAllowed
            && health.BlockingReasons.Count == 0 && health.Uncertainties.Count == 0;
        if (!stateVerified || !liveVerified)
        {
            return Failure(
                path,
                "The written ownership state did not pass reread and diagnostics verification.",
                diagnostics,
                warnings);
        }

        return new SolidWorksBootstrapResult(
            true,
            path,
            sidePath,
            Path.GetFileName(path),
            inspection.Components.Count,
            reread.ConfirmedSyncId,
            reread.SchemaVersion,
            liveVerified,
            stateVerified,
            null,
            diagnostics,
            warnings);
    }

    private static int CountComponents(AssemblyDoc assembly)
    {
        try
        {
            return (assembly.GetComponents(false) as object[])?.Length ?? 0;
        }
        catch
        {
            return -1;
        }
    }

    private static void CloseAndReport(
        List<SolidWorksDiagnostic> diagnostics,
        SolidWorksDocumentTracker tracker,
        ModelDoc2? preferredFirst = null)
    {
        foreach (var warning in tracker.CloseCreated(preferredFirst))
        {
            diagnostics.Add(new SolidWorksDiagnostic(
                "SW-BOOT-WARN",
                SolidWorksDiagnosticSeverity.Warning,
                "documents",
                warning));
        }

        if (tracker.CleanupStatus != SolidWorksCleanupStatus.Verified
            && !diagnostics.Any(item => item.Code == "SW-BOOT-CLEANUP"))
        {
            diagnostics.Add(new SolidWorksDiagnostic(
                "SW-BOOT-CLEANUP",
                SolidWorksDiagnosticSeverity.Error,
                "documents",
                "Bridge-created documents were not fully closed."));
        }
    }

    private static SolidWorksBootstrapResult Failure(
        string path,
        string error,
        List<SolidWorksDiagnostic> diagnostics,
        List<string> warnings,
        SolidWorksDocumentTracker? tracker = null)
    {
        if (tracker is not null)
            CloseAndReport(diagnostics, tracker);
        if (!diagnostics.Any(item => item.Severity == SolidWorksDiagnosticSeverity.Error))
        {
            diagnostics.Add(new SolidWorksDiagnostic(
                "SW-BOOT-001",
                SolidWorksDiagnosticSeverity.Error,
                "bootstrap",
                error));
        }

        return new SolidWorksBootstrapResult(
            false,
            path,
            BridgeAssemblyState.SidePathFor(path),
            Path.GetFileName(path),
            0,
            null,
            null,
            false,
            false,
            error,
            diagnostics,
            warnings);
    }
}
