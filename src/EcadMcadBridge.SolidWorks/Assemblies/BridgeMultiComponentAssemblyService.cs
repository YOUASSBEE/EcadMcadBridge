using System.Globalization;
using EcadMcadBridge.SolidWorks.Importing;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>Final status of a multi-component assembly synchronization.</summary>
public enum BridgeMultiAssemblyStatus
{
    Verified,
    NoOp,
    ImportedUnverified,
    GeometryMismatch,
    IdentityMismatch,
    ImportFailed,
    Blocked,
}

/// <summary>One component requested for the control assembly.</summary>
public sealed record BridgeAssemblyComponent(
    string ComponentId,
    int BodyOrdinal,
    string ArtifactId);

/// <summary>Verified instance of one component in the assembly.</summary>
public sealed record BridgeAssemblyInstanceResult(
    string ComponentId,
    int BodyOrdinal,
    string ArtifactId,
    string OccurrenceName,
    string PartPath,
    int SolidBodyCount,
    int SurfaceBodyCount,
    string BoundingBox,
    string Status);

/// <summary>Operator-facing result of the multi-component assembly synchronization.</summary>
public sealed record BridgeMultiAssemblyResult(
    BridgeMultiAssemblyStatus Status,
    string AssemblyPath,
    string? AssemblySha256,
    IReadOnlyList<BridgeAssemblyInstanceResult> Instances,
    IReadOnlyList<string> Diagnostics,
    IReadOnlyList<string> Deviations,
    bool Saved,
    bool Reopened,
    string Reason);

/// <summary>
/// Builds one control SOLIDWORKS assembly from several independently identified components. It reuses
/// the prepared-STEP pipeline and the BRIDGE-000081 Part import service; CAD mutations stay sequential.
/// </summary>
public sealed class BridgeMultiComponentAssemblyService
{
    private readonly ISldWorks _solidWorks;
    private readonly BridgePreparedGeometryArtifactStore _store;
    private readonly BridgeStepPartImportService _importService;

    public BridgeMultiComponentAssemblyService(
        ISldWorks solidWorks,
        BridgePreparedGeometryArtifactStore? store = null)
    {
        _solidWorks = solidWorks ?? throw new ArgumentNullException(nameof(solidWorks));
        _store = store ?? new BridgePreparedGeometryArtifactStore();
        _importService = new BridgeStepPartImportService(solidWorks, _store);
    }

    public BridgeMultiAssemblyResult Sync(
        IReadOnlyList<BridgeAssemblyComponent> components,
        string templatePath,
        string assemblyPath,
        string workDirectory,
        BridgeSyncExecutionJournalService? journal = null,
        string? executionId = null)
    {
        var diagnostics = new List<string>();
        var deviations = new List<string>();
        Directory.CreateDirectory(workDirectory);
        if (components.Count == 0)
            return Result(BridgeMultiAssemblyStatus.Blocked, assemblyPath, null, Array.Empty<BridgeAssemblyInstanceResult>(),
                diagnostics.Append("No components were requested.").ToArray(), deviations, false, false,
                "Nothing to synchronize.");

        var identities = new HashSet<string>(StringComparer.Ordinal);
        foreach (var component in components)
        {
            var identity = component.ComponentId + "\u001f" + component.BodyOrdinal.ToString(CultureInfo.InvariantCulture);
            if (!identities.Add(identity))
                return Result(BridgeMultiAssemblyStatus.IdentityMismatch, assemblyPath, null,
                    Array.Empty<BridgeAssemblyInstanceResult>(),
                    diagnostics.Append("Duplicate logical component identity: " + identity).ToArray(), deviations,
                    false, false, "Component identity is not unique.");
        }

        var prepared = new List<(BridgeAssemblyComponent Component, BridgePreparedGeometryArtifact Artifact, string PartPath)>();
        foreach (var component in components)
        {
            if (!_store.TryGet(component.ArtifactId, out var artifact, out var artifactError) || artifact is null)
            {
                diagnostics.Add(artifactError);
                return Result(BridgeMultiAssemblyStatus.Blocked, assemblyPath, null,
                    Array.Empty<BridgeAssemblyInstanceResult>(), diagnostics, deviations, false, false,
                    "A prepared geometry artifact is unavailable.");
            }

            var partPath = Path.Combine(
                workDirectory,
                SolidWorksAssemblySyncPlanner.BuildOccurrenceName(component.ComponentId, component.BodyOrdinal) + ".SLDPRT");
            prepared.Add((component, artifact, partPath));
        }

        // Repeat/NoOp: an existing assembly with the exact expected composition is accepted without mutation.
        if (File.Exists(assemblyPath))
        {
            var existing = VerifyAssembly(assemblyPath, prepared, diagnostics, deviations);
            if (existing.Status == BridgeMultiAssemblyStatus.Verified)
            {
                return Result(BridgeMultiAssemblyStatus.NoOp, assemblyPath,
                    Sha256(File.ReadAllBytes(assemblyPath)), existing.Instances, diagnostics, deviations,
                    true, existing.Opened, "The assembly already contains the expected verified instances; no CAD mutation.");
            }

            diagnostics.Add("The existing assembly does not match the expected composition; it was not modified.");
            return Result(existing.Status, assemblyPath, Sha256(File.ReadAllBytes(assemblyPath)),
                existing.Instances, diagnostics, deviations, true, existing.Opened,
                "The existing assembly does not match the expected composition.");
        }

        // Stage: import each part sequentially through the BRIDGE-000081 service.
        var instances = new List<BridgeAssemblyInstanceResult>();
        foreach (var (component, artifact, partPath) in prepared)
        {
            var import = _importService.Import(artifact.ArtifactId, partPath, journal, executionId);
            if (import.Status != BridgePartImportStatus.Verified)
            {
                diagnostics.AddRange(import.Diagnostics);
                deviations.AddRange(import.Deviations);
                var status = import.Status switch
                {
                    BridgePartImportStatus.ImportFailed => BridgeMultiAssemblyStatus.ImportFailed,
                    BridgePartImportStatus.GeometryMismatch => BridgeMultiAssemblyStatus.GeometryMismatch,
                    _ => BridgeMultiAssemblyStatus.Blocked,
                };
                return Result(status, assemblyPath, null, instances, diagnostics, deviations, false, false,
                    "Part import failed for " + component.ComponentId + ": " + import.Reason);
            }

            instances.Add(new BridgeAssemblyInstanceResult(
                component.ComponentId,
                component.BodyOrdinal,
                component.ArtifactId,
                Path.GetFileNameWithoutExtension(partPath),
                partPath,
                import.Imported?.SolidBodyCount ?? 0,
                import.Imported?.SurfaceBodyCount ?? 0,
                import.Imported is null ? string.Empty : Box(import.Imported),
                "Verified"));
        }

        ModelDoc2? document = null;
        try
        {
            document = _solidWorks.NewDocument(templatePath, 0, 0, 0) as ModelDoc2;
            if (document is null || document.GetType() != (int)swDocumentTypes_e.swDocASSEMBLY
                || document is not AssemblyDoc assembly)
            {
                return Result(BridgeMultiAssemblyStatus.Blocked, assemblyPath, null, instances, diagnostics,
                    deviations, false, false, "A SOLIDWORKS assembly document could not be created.");
            }

            foreach (var (component, _, partPath) in prepared)
            {
                // The returned component is not used as proof: the composition check below is authoritative.
                _ = assembly.AddComponent5(
                    partPath,
                    (int)swAddComponentConfigOptions_e.swAddComponentConfigOptions_CurrentSelectedConfig,
                    string.Empty,
                    false,
                    string.Empty,
                    0,
                    0,
                    0);
            }

            var composition = VerifyAssembly(document, prepared, diagnostics, deviations);
            if (composition.Status != BridgeMultiAssemblyStatus.Verified)
            {
                return Result(composition.Status, assemblyPath, null, composition.Instances, diagnostics,
                    deviations, false, false, composition.Reason);
            }

            var saveErrors = 0;
            var saveWarnings = 0;
            var extension = document.Extension;
            var saved = extension is not null && extension.SaveAs3(
                assemblyPath,
                (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
                (int)swSaveAsOptions_e.swSaveAsOptions_Silent,
                null,
                null,
                ref saveErrors,
                ref saveWarnings);
            if (!saved || saveErrors != 0 || !File.Exists(assemblyPath))
            {
                diagnostics.Add("SaveAs3 did not create the assembly (errors=" +
                                saveErrors.ToString(CultureInfo.InvariantCulture) + ").");
                return Result(BridgeMultiAssemblyStatus.ImportFailed, assemblyPath, null, composition.Instances,
                    diagnostics, deviations, false, false, "Saving the assembly failed.");
            }

            TryClose(assemblyPath);
        }
        catch (Exception ex)
        {
            diagnostics.Add("Assembly synchronization failed: " + ex.GetType().Name + ": " + ex.Message);
            diagnostics.Add(ex.StackTrace ?? string.Empty);
            return Result(BridgeMultiAssemblyStatus.ImportFailed, assemblyPath, null, instances, diagnostics,
                deviations, false, false, "Assembly synchronization threw an exception.");
        }

        var reopened = VerifyAssembly(assemblyPath, prepared, diagnostics, deviations);
        var assemblySha = File.Exists(assemblyPath) ? Sha256(File.ReadAllBytes(assemblyPath)) : null;
        if (reopened.Status != BridgeMultiAssemblyStatus.Verified)
        {
            return Result(reopened.Status, assemblyPath, assemblySha, reopened.Instances, diagnostics,
                deviations, true, reopened.Opened, "The reopened assembly does not match the expected composition.");
        }

        return Result(BridgeMultiAssemblyStatus.Verified, assemblyPath, assemblySha, reopened.Instances,
            diagnostics, deviations, true, reopened.Opened,
            "All components were imported, added, saved and verified after reopen.");
    }

    private AssemblyComposition VerifyAssembly(
        string assemblyPath,
        IReadOnlyList<(BridgeAssemblyComponent Component, BridgePreparedGeometryArtifact Artifact, string PartPath)> prepared,
        List<string> diagnostics,
        List<string> deviations)
    {
        var openErrors = 0;
        var openWarnings = 0;
        var document = _solidWorks.OpenDoc6(
            assemblyPath,
            (int)swDocumentTypes_e.swDocASSEMBLY,
            (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
            string.Empty,
            ref openErrors,
            ref openWarnings) as ModelDoc2;
        try
        {
            if (document is null || document is not AssemblyDoc assembly)
            {
                diagnostics.Add("The assembly could not be opened.");
                return new AssemblyComposition(BridgeMultiAssemblyStatus.ImportedUnverified,
                    Array.Empty<BridgeAssemblyInstanceResult>(), "Assembly reopen failed.", false);
            }

            return VerifyAssembly(document, prepared, diagnostics, deviations) with { Opened = true };
        }
        finally
        {
            TryClose(assemblyPath);
        }
    }

    private AssemblyComposition VerifyAssembly(
        ModelDoc2 document,
        IReadOnlyList<(BridgeAssemblyComponent Component, BridgePreparedGeometryArtifact Artifact, string PartPath)> prepared,
        List<string> diagnostics,
        List<string> deviations)
    {
        if (document is not AssemblyDoc assembly)
        {
            diagnostics.Add("The document is not an AssemblyDoc.");
            return new AssemblyComposition(BridgeMultiAssemblyStatus.ImportedUnverified,
                Array.Empty<BridgeAssemblyInstanceResult>(), "Assembly document unavailable.", true);
        }

        var existing = assembly.GetComponents(false) as object[] ?? Array.Empty<object>();
        var byName = new Dictionary<string, IComponent2>(StringComparer.Ordinal);
        foreach (var entry in existing)
        {
            if (entry is not IComponent2 component)
                continue;
            byName[component.Name2] = component;
        }

        if (existing.Length != prepared.Count)
            deviations.Add("Assembly component count " + existing.Length.ToString(CultureInfo.InvariantCulture) +
                           " differs from expected " + prepared.Count.ToString(CultureInfo.InvariantCulture) + ".");

        var instances = new List<BridgeAssemblyInstanceResult>();
        var status = BridgeMultiAssemblyStatus.Verified;
        foreach (var (component, artifact, partPath) in prepared)
        {
            var occurrenceName = Path.GetFileNameWithoutExtension(partPath);
            if (!byName.TryGetValue(occurrenceName, out var instance))
            {
                deviations.Add("Expected instance is missing: " + occurrenceName + ".");
                status = BridgeMultiAssemblyStatus.IdentityMismatch;
                continue;
            }

            var model = instance.GetModelDoc2() as PartDoc;
            if (model is null)
            {
                deviations.Add("The instance " + occurrenceName + " has no part document.");
                status = BridgeMultiAssemblyStatus.ImportedUnverified;
                continue;
            }

            var (solid, surface, box) = ReadGeometry(model);
            var instanceStatus = "Verified";
            if (solid != artifact.BodyCount)
            {
                deviations.Add("Body count mismatch for " + occurrenceName + ".");
                instanceStatus = "GeometryMismatch";
                if (status == BridgeMultiAssemblyStatus.Verified)
                    status = BridgeMultiAssemblyStatus.GeometryMismatch;
            }

            if (!string.IsNullOrWhiteSpace(artifact.BoundingBox) && !string.IsNullOrWhiteSpace(box))
            {
                if (!BoxMatches(artifact.BoundingBox, box))
                {
                    deviations.Add("Bounding box mismatch for " + occurrenceName + ".");
                    instanceStatus = "GeometryMismatch";
                    if (status == BridgeMultiAssemblyStatus.Verified)
                        status = BridgeMultiAssemblyStatus.GeometryMismatch;
                }
            }

            instances.Add(new BridgeAssemblyInstanceResult(
                component.ComponentId,
                component.BodyOrdinal,
                component.ArtifactId,
                occurrenceName,
                partPath,
                solid,
                surface,
                box,
                instanceStatus));
        }

        return new AssemblyComposition(status, instances,
            status == BridgeMultiAssemblyStatus.Verified
                ? "Assembly composition and geometry verified."
                : "Assembly composition or geometry does not match the expected state.", true);
    }

    private (int Solid, int Surface, string Box) ReadGeometry(PartDoc part)
    {
        var solidBodies = part.GetBodies2((int)swBodyType_e.swSolidBody, false) as object[] ?? Array.Empty<object>();
        var surfaceBodies = part.GetBodies2((int)swBodyType_e.swSheetBody, false) as object[] ?? Array.Empty<object>();
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity, minZ = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity, maxZ = double.NegativeInfinity;
        foreach (var entry in solidBodies.Concat(surfaceBodies))
        {
            if (entry is not IBody2 body)
                continue;
            if (body.GetBodyBox() is not double[] { Length: >= 6 } box)
                continue;
            minX = Math.Min(minX, box[0] * 1000.0);
            minY = Math.Min(minY, box[1] * 1000.0);
            minZ = Math.Min(minZ, box[2] * 1000.0);
            maxX = Math.Max(maxX, box[3] * 1000.0);
            maxY = Math.Max(maxY, box[4] * 1000.0);
            maxZ = Math.Max(maxZ, box[5] * 1000.0);
        }

        var hasBox = !double.IsInfinity(minX) && !double.IsInfinity(maxX);
        return (
            solidBodies.Length,
            surfaceBodies.Length,
            hasBox
                ? string.Join(",", new[] { minX, minY, minZ, maxX, maxY, maxZ }
                    .Select(value => value.ToString("R", CultureInfo.InvariantCulture)))
                : string.Empty);
    }

    private static bool BoxMatches(string expected, string actual)
    {
        var expectedValues = ParseBox(expected);
        var actualValues = ParseBox(actual);
        if (expectedValues is null || actualValues is null)
            return false;
        for (var index = 0; index < 6; index++)
        {
            if (Math.Abs(expectedValues[index] - actualValues[index]) > 0.5)
                return false;
        }

        return true;
    }

    private static double[]? ParseBox(string value)
    {
        var parts = value.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 6)
            return null;
        var values = new double[6];
        for (var index = 0; index < 6; index++)
        {
            if (!double.TryParse(parts[index], NumberStyles.Float, CultureInfo.InvariantCulture, out values[index]))
                return null;
        }

        return values;
    }

    private static string Box(BridgePartGeometry geometry) =>
        string.Join(",",
            new[] { geometry.MinX, geometry.MinY, geometry.MinZ, geometry.MaxX, geometry.MaxY, geometry.MaxZ }
                .Select(value => value.ToString("R", CultureInfo.InvariantCulture)));

    private void TryClose(string path)
    {
        try
        {
            _solidWorks.CloseDoc(path);
        }
        catch
        {
            // Closing an already closed document is not an error here.
        }
    }

    private static string Sha256(byte[] content) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content)).ToLowerInvariant();

    private static BridgeMultiAssemblyResult Result(
        BridgeMultiAssemblyStatus status,
        string assemblyPath,
        string? assemblySha,
        IReadOnlyList<BridgeAssemblyInstanceResult> instances,
        IReadOnlyList<string> diagnostics,
        IReadOnlyList<string> deviations,
        bool saved,
        bool reopened,
        string reason) =>
        new(status, assemblyPath, assemblySha, instances, diagnostics, deviations, saved, reopened, reason);

    private sealed record AssemblyComposition(
        BridgeMultiAssemblyStatus Status,
        IReadOnlyList<BridgeAssemblyInstanceResult> Instances,
        string Reason,
        bool Opened);
}
