using System.Globalization;
using EcadMcadBridge.SolidWorks.Importing;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>Final classification of a prepared-STEP to SOLIDWORKS Part import.</summary>
public enum BridgePartImportStatus
{
    Verified,
    ImportedUnverified,
    ImportFailed,
    GeometryMismatch,
    Blocked,
}

/// <summary>Measured geometry of an imported part.</summary>
public sealed record BridgePartGeometry(
    int SolidBodyCount,
    int SurfaceBodyCount,
    double MinX,
    double MinY,
    double MinZ,
    double MaxX,
    double MaxY,
    double MaxZ)
{
    public bool IsEmpty => SolidBodyCount + SurfaceBodyCount == 0;

    public double SizeX => MaxX - MinX;

    public double SizeY => MaxY - MinY;

    public double SizeZ => MaxZ - MinZ;
}

/// <summary>Operator-facing result of importing one prepared STEP artifact into a SLDPRT.</summary>
public sealed record BridgePartImportResult(
    BridgePartImportStatus Status,
    string ArtifactId,
    string? PartPath,
    string? SourceStepSha256,
    BridgePartGeometry? Imported,
    BridgePartGeometry? Reopened,
    bool Saved,
    bool ReopenedDocument,
    IReadOnlyList<string> Diagnostics,
    IReadOnlyList<string> Deviations,
    string Reason);

/// <summary>
/// Imports one prepared STEP artifact into a real SOLIDWORKS Part using the documented
/// LoadFile4/GetBodies2/GetBodyBox/SaveAs3/OpenDoc6 API, then verifies the imported and reopened
/// geometry against the prepared artifact metadata. It never reports Verified without a geometry check.
/// </summary>
public sealed class BridgeStepPartImportService
{
    /// <summary>Pre-declared bounding-box tolerance (mm) used for expected/actual comparison.</summary>
    public const double BoundingBoxToleranceMm = 0.5;

    private const double MetresToMm = 1000.0;

    private static readonly HashSet<string> SupportedUnits = new(StringComparer.OrdinalIgnoreCase)
    {
        "mm",
        "cm",
        "m",
        "um",
    };

    private readonly ISldWorks _solidWorks;
    private readonly BridgePreparedGeometryArtifactStore _store;

    public BridgeStepPartImportService(ISldWorks solidWorks, BridgePreparedGeometryArtifactStore? store = null)
    {
        _solidWorks = solidWorks ?? throw new ArgumentNullException(nameof(solidWorks));
        _store = store ?? new BridgePreparedGeometryArtifactStore();
    }

    public BridgePartImportResult Import(
        string artifactId,
        string targetPartPath,
        BridgeSyncExecutionJournalService? journal = null,
        string? executionId = null)
    {
        if (!TryPreflight(artifactId, targetPartPath, out var context, out var blocked))
            return blocked!;

        string? stepId = null;
        if (journal is not null && executionId is not null)
        {
            if (!journal.TryStartStep(
                    executionId,
                    BridgeSyncStepAction.Add,
                    null,
                    null,
                    Path.GetFileName(targetPartPath),
                    context.Artifact.PreparedSha256,
                    targetPartPath,
                    DateTimeOffset.UtcNow,
                    out stepId,
                    out var stepError))
            {
                return Result(BridgePartImportStatus.Blocked, artifactId, null, null, null, null,
                    false, false, new[] { stepError }, Array.Empty<string>(),
                    "The import could not be journaled; no CAD mutation was attempted.");
            }
        }

        var result = ImportCore(context, artifactId, targetPartPath);
        if (journal is not null && executionId is not null && stepId is not null)
        {
            var stepStatus = result.Status switch
            {
                BridgePartImportStatus.Verified => BridgeSyncStepStatus.Completed,
                BridgePartImportStatus.ImportedUnverified => BridgeSyncStepStatus.Uncertain,
                _ => BridgeSyncStepStatus.Failed,
            };
            journal.TryCompleteStep(
                executionId,
                stepId,
                stepStatus,
                result.Status == BridgePartImportStatus.Verified ? null : result.Reason,
                result.Diagnostics,
                DateTimeOffset.UtcNow,
                out _);
        }

        return result;
    }

    private bool TryPreflight(
        string artifactId,
        string targetPartPath,
        out ImportContext context,
        out BridgePartImportResult? blocked)
    {
        context = default!;
        blocked = null;
        if (!_store.TryGet(artifactId, out var artifact, out var artifactError) || artifact is null)
        {
            blocked = Result(BridgePartImportStatus.Blocked, artifactId, null, null, null, null,
                false, false, new[] { artifactError }, Array.Empty<string>(),
                "The prepared artifact is unavailable or invalid.");
            return false;
        }

        if (artifact.Status is not (BridgePreparationStatus.Prepared or BridgePreparationStatus.Reused)
            || !string.Equals(artifact.ValidationStatus, "Valid", StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(artifact.KernelIdentity)
            || string.IsNullOrWhiteSpace(artifact.KernelVersion)
            || string.IsNullOrWhiteSpace(artifact.Provenance)
            || string.Equals(artifact.Provenance, "unknown", StringComparison.OrdinalIgnoreCase)
            || artifact.BodyCount <= 0
            || !SupportedUnits.Contains(artifact.Units))
        {
            blocked = Result(BridgePartImportStatus.Blocked, artifactId, null, artifact.PreparedSha256, null, null,
                false, false,
                new[] { "The prepared artifact is not importable (validation, provenance, units, bodies or kernel identity)." },
                Array.Empty<string>(), "Preflight rejected the prepared artifact.");
            return false;
        }

        if (!_store.TryGetContentPath(artifactId, out var stepPath, out var pathError))
        {
            blocked = Result(BridgePartImportStatus.Blocked, artifactId, null, artifact.PreparedSha256, null, null,
                false, false, new[] { pathError }, Array.Empty<string>(),
                "The prepared STEP content is missing.");
            return false;
        }

        var sourceSha = Sha256(File.ReadAllBytes(stepPath));
        if (!string.Equals(sourceSha, artifact.PreparedSha256, StringComparison.OrdinalIgnoreCase))
        {
            blocked = Result(BridgePartImportStatus.Blocked, artifactId, targetPartPath, sourceSha, null, null,
                false, false,
                new[] { "The prepared STEP changed after preparation (SHA-256 mismatch)." },
                Array.Empty<string>(), "Stale prepared STEP; import was refused.");
            return false;
        }

        if (File.Exists(targetPartPath))
        {
            blocked = Result(BridgePartImportStatus.Blocked, artifactId, targetPartPath, sourceSha, null, null,
                false, false,
                new[] { "The target SLDPRT already exists; a duplicate part was not created." },
                Array.Empty<string>(), "Target part already exists.");
            return false;
        }

        if (!TryParseBox(artifact.BoundingBox, out var expectedBox))
        {
            blocked = Result(BridgePartImportStatus.Blocked, artifactId, null, sourceSha, null, null,
                false, false, new[] { "The prepared artifact has no usable bounding box." },
                Array.Empty<string>(), "Preflight rejected the prepared artifact.");
            return false;
        }

        context = new ImportContext(artifact, stepPath, sourceSha, expectedBox);
        return true;
    }

    private BridgePartImportResult ImportCore(ImportContext context, string artifactId, string targetPartPath)
    {
        var diagnostics = new List<string>();
        var deviations = new List<string>();
        var expectedBodyCount = context.Artifact.BodyCount;
        ModelDoc2? document = null;
        var imported = default(BridgePartGeometry);
        try
        {
            var importData = _solidWorks.GetImportFileData(context.StepPath) as IImportStepData;
            if (importData is null)
            {
                diagnostics.Add("SOLIDWORKS did not return IImportStepData for the prepared STEP.");
                return Result(BridgePartImportStatus.ImportFailed, artifactId, null, context.SourceSha, null, null,
                    false, false, diagnostics, deviations, "STEP import could not start.");
            }

            importData.MapConfigurationData = false;
            var errors = 0;
            document = _solidWorks.LoadFile4(context.StepPath, "r", importData, ref errors) as ModelDoc2;
            if (document is null || errors != 0)
            {
                diagnostics.Add("LoadFile4 failed with errors=" +
                                errors.ToString(CultureInfo.InvariantCulture) + ".");
                return Result(BridgePartImportStatus.ImportFailed, artifactId, null, context.SourceSha, null, null,
                    false, false, diagnostics, deviations, "STEP import failed.");
            }

            if (document.GetType() != (int)swDocumentTypes_e.swDocPART || document is not PartDoc part)
            {
                diagnostics.Add("The imported document is not a SOLIDWORKS Part.");
                return Result(BridgePartImportStatus.ImportFailed, artifactId, null, context.SourceSha, null, null,
                    false, false, diagnostics, deviations, "STEP import produced no Part.");
            }

            imported = ReadGeometry(part);
            if (imported.IsEmpty)
            {
                deviations.Add("The imported part contains no bodies.");
                return Result(BridgePartImportStatus.GeometryMismatch, artifactId, null, context.SourceSha,
                    imported, null, false, false, diagnostics, deviations, "The imported part is empty.");
            }

            if (imported.SolidBodyCount != expectedBodyCount)
            {
                deviations.Add(
                    "Body count mismatch: expected " + expectedBodyCount.ToString(CultureInfo.InvariantCulture) +
                    ", actual " + imported.SolidBodyCount.ToString(CultureInfo.InvariantCulture) + ".");
            }

            if (!BoxMatches(context.ExpectedBox, imported))
                deviations.Add("Imported bounding box does not match the prepared STEP within tolerance.");

            if (deviations.Count > 0)
            {
                return Result(BridgePartImportStatus.GeometryMismatch, artifactId, null, context.SourceSha,
                    imported, null, false, false, diagnostics, deviations,
                    "The imported geometry does not match the prepared STEP.");
            }

            var saveErrors = 0;
            var saveWarnings = 0;
            var extension = document.Extension;
            var saved = extension is not null && extension.SaveAs3(
                targetPartPath,
                (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
                (int)swSaveAsOptions_e.swSaveAsOptions_Silent,
                null,
                null,
                ref saveErrors,
                ref saveWarnings);
            if (!saved || saveErrors != 0 || !File.Exists(targetPartPath) || new FileInfo(targetPartPath).Length == 0)
            {
                diagnostics.Add("SaveAs3 did not create a valid SLDPRT (returned=" +
                                saved.ToString(CultureInfo.InvariantCulture) +
                                ", errors=" + saveErrors.ToString(CultureInfo.InvariantCulture) +
                                ", warnings=" + saveWarnings.ToString(CultureInfo.InvariantCulture) + ").");
                return Result(BridgePartImportStatus.ImportFailed, artifactId, targetPartPath, context.SourceSha,
                    imported, null, false, false, diagnostics, deviations, "Saving the imported part failed.");
            }
        }
        catch (Exception ex)
        {
            diagnostics.Add("STEP import failed: " + ex.GetType().Name + ".");
            return Result(BridgePartImportStatus.ImportFailed, artifactId, targetPartPath, context.SourceSha,
                imported, null, false, false, diagnostics, deviations, "STEP import threw an exception.");
        }
        finally
        {
            TryClose(context.StepPath);
        }

        ModelDoc2? reopenedDocument = null;
        try
        {
            var reopenErrors = 0;
            var reopenWarnings = 0;
            reopenedDocument = _solidWorks.OpenDoc6(
                targetPartPath,
                (int)swDocumentTypes_e.swDocPART,
                (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
                string.Empty,
                ref reopenErrors,
                ref reopenWarnings) as ModelDoc2;
            if (reopenedDocument is null
                || reopenErrors != 0
                || reopenedDocument.GetType() != (int)swDocumentTypes_e.swDocPART
                || reopenedDocument is not PartDoc reopenedPart)
            {
                diagnostics.Add("The saved part could not be reopened (errors=" +
                                reopenErrors.ToString(CultureInfo.InvariantCulture) + ").");
                return Result(BridgePartImportStatus.ImportedUnverified, artifactId, targetPartPath,
                    context.SourceSha, imported, null, true, false, diagnostics, deviations,
                    "The part was saved but could not be reopened.");
            }

            var reopened = ReadGeometry(reopenedPart);
            if (reopened.SolidBodyCount != imported.SolidBodyCount)
                deviations.Add("Reopened body count differs from the imported part.");
            if (!BoxMatches(imported, reopened))
                deviations.Add("Reopened bounding box differs from the imported part.");
            if (reopened.IsEmpty)
                deviations.Add("The reopened part contains no bodies.");

            if (deviations.Count > 0)
            {
                return Result(BridgePartImportStatus.GeometryMismatch, artifactId, targetPartPath,
                    context.SourceSha, imported, reopened, true, true, diagnostics, deviations,
                    "The reopened geometry does not match the imported geometry.");
            }

            return Result(BridgePartImportStatus.Verified, artifactId, targetPartPath, context.SourceSha,
                imported, reopened, true, true, diagnostics, deviations,
                "The prepared STEP was imported, saved and verified after reopen.");
        }
        catch (Exception ex)
        {
            diagnostics.Add("Reopen verification failed: " + ex.GetType().Name + ".");
            return Result(BridgePartImportStatus.ImportedUnverified, artifactId, targetPartPath,
                context.SourceSha, imported, null, true, false, diagnostics, deviations,
                "The part was saved but reopen verification failed.");
        }
        finally
        {
            TryClose(targetPartPath);
        }
    }

    private BridgePartGeometry ReadGeometry(PartDoc part)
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
            minX = Math.Min(minX, box[0] * MetresToMm);
            minY = Math.Min(minY, box[1] * MetresToMm);
            minZ = Math.Min(minZ, box[2] * MetresToMm);
            maxX = Math.Max(maxX, box[3] * MetresToMm);
            maxY = Math.Max(maxY, box[4] * MetresToMm);
            maxZ = Math.Max(maxZ, box[5] * MetresToMm);
        }

        var hasBox = !double.IsInfinity(minX) && !double.IsInfinity(maxX);
        return new BridgePartGeometry(
            solidBodies.Length,
            surfaceBodies.Length,
            hasBox ? minX : 0,
            hasBox ? minY : 0,
            hasBox ? minZ : 0,
            hasBox ? maxX : 0,
            hasBox ? maxY : 0,
            hasBox ? maxZ : 0);
    }

    private static bool BoxMatches(StepBoundingBox expected, BridgePartGeometry actual) =>
        Math.Abs(expected.MinX - actual.MinX) <= BoundingBoxToleranceMm
        && Math.Abs(expected.MinY - actual.MinY) <= BoundingBoxToleranceMm
        && Math.Abs(expected.MinZ - actual.MinZ) <= BoundingBoxToleranceMm
        && Math.Abs(expected.MaxX - actual.MaxX) <= BoundingBoxToleranceMm
        && Math.Abs(expected.MaxY - actual.MaxY) <= BoundingBoxToleranceMm
        && Math.Abs(expected.MaxZ - actual.MaxZ) <= BoundingBoxToleranceMm;

    private static bool BoxMatches(BridgePartGeometry expected, BridgePartGeometry actual) =>
        Math.Abs(expected.MinX - actual.MinX) <= BoundingBoxToleranceMm
        && Math.Abs(expected.MinY - actual.MinY) <= BoundingBoxToleranceMm
        && Math.Abs(expected.MinZ - actual.MinZ) <= BoundingBoxToleranceMm
        && Math.Abs(expected.MaxX - actual.MaxX) <= BoundingBoxToleranceMm
        && Math.Abs(expected.MaxY - actual.MaxY) <= BoundingBoxToleranceMm
        && Math.Abs(expected.MaxZ - actual.MaxZ) <= BoundingBoxToleranceMm;

    private static bool TryParseBox(string value, out StepBoundingBox box)
    {
        box = default!;
        var parts = value.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 6)
            return false;
        var values = new double[6];
        for (var index = 0; index < 6; index++)
        {
            if (!double.TryParse(parts[index], NumberStyles.Float, CultureInfo.InvariantCulture, out values[index])
                || !double.IsFinite(values[index]))
            {
                return false;
            }
        }

        box = new StepBoundingBox(values[0], values[1], values[2], values[3], values[4], values[5]);
        return true;
    }

    private void TryClose(string path)
    {
        try
        {
            _solidWorks.CloseDoc(path);
        }
        catch
        {
            // Closing a document that is already closed is not an error for this service.
        }
    }

    private static string Sha256(byte[] content) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content)).ToLowerInvariant();

    private static BridgePartImportResult Result(
        BridgePartImportStatus status,
        string artifactId,
        string? partPath,
        string? sourceSha,
        BridgePartGeometry? imported,
        BridgePartGeometry? reopened,
        bool saved,
        bool reopenedDocument,
        IReadOnlyList<string> diagnostics,
        IReadOnlyList<string> deviations,
        string reason) =>
        new(status, artifactId, partPath, sourceSha, imported, reopened, saved, reopenedDocument,
            diagnostics, deviations, reason);

    private sealed record ImportContext(
        BridgePreparedGeometryArtifact Artifact,
        string StepPath,
        string SourceSha,
        StepBoundingBox ExpectedBox);
}
