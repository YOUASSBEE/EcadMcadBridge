using System.Globalization;
using EcadMcadBridge.SolidWorks.Importing;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace EcadMcadBridge.SolidWorks.Assemblies;

/// <summary>Classification of one expected/existing assembly occurrence.</summary>
public enum BridgeOccurrenceClassification
{
    Unchanged,
    Added,
    Changed,
    Removed,
    IdentityConflict,
    GeometryConflict,
    Unknown,
}

/// <summary>One occurrence observed in the live assembly.</summary>
public sealed record BridgeOccurrenceSnapshot(
    string OccurrenceName,
    string PartPath,
    string Transform,
    int SolidBodyCount,
    string BoundingBox,
    bool Suppressed = false);

/// <summary>One expected component of the incremental plan.</summary>
public sealed record BridgeExpectedComponent(
    string ComponentId,
    int BodyOrdinal,
    string ArtifactId,
    string NewPartPath,
    string GeometryFingerprint);

/// <summary>Reconciliation decision for one identity.</summary>
public sealed record BridgeReconciliationEntry(
    string ComponentId,
    int BodyOrdinal,
    string OccurrenceName,
    string? CurrentPartPath,
    BridgeOccurrenceClassification Classification,
    string Reason);

/// <summary>Result of reconciling the live assembly against the incremental plan.</summary>
public sealed record BridgeAssemblyReconciliationResult(
    IReadOnlyList<BridgeReconciliationEntry> Entries,
    IReadOnlyList<string> Blockers,
    bool CanProceed);

/// <summary>Final status of one in-place assembly update.</summary>
public enum BridgeInPlaceUpdateStatus
{
    Verified,
    NoOp,
    Updated,
    ImportedUnverified,
    GeometryMismatch,
    IdentityMismatch,
    Conflict,
    Blocked,
    RecoveryRequired,
    ImportFailed,
}

/// <summary>Result of one in-place update operation.</summary>
public sealed record BridgeInPlaceUpdateResult(
    BridgeInPlaceUpdateStatus Status,
    string AssemblyPath,
    IReadOnlyList<BridgeReconciliationEntry> Entries,
    IReadOnlyList<string> Diagnostics,
    IReadOnlyList<string> Deviations,
    bool Saved,
    bool Reopened,
    string Reason);

/// <summary>
/// Narrow CAD boundary used by the in-place update orchestration. The production implementation uses
/// the documented SOLIDWORKS API; tests use a deterministic fake. It is not an alternative sync engine.
/// </summary>
public interface IBridgeAssemblyAccess
{
    /// <summary>Returns the live occurrence inventory, or null when the assembly cannot be read.</summary>
    IReadOnlyList<BridgeOccurrenceSnapshot>? Read(string assemblyPath, bool reopen);

    /// <summary>Reads one part's geometry (solid body count + bounding box) before replacement.</summary>
    (int Solid, string Box) ReadPartGeometry(string partPath);

    bool ReplaceOccurrence(string assemblyPath, string occurrenceName, string newPartPath);

    bool AddOccurrence(string assemblyPath, string occurrenceName, string partPath);

    bool RemoveOccurrence(string assemblyPath, string occurrenceName);

    bool Save(string assemblyPath);
}

/// <summary>
/// Reconciles an existing assembly against the incremental plan by proven identity and applies only the
/// necessary changes. Unchanged occurrences must keep their part reference and transform.
/// </summary>
public sealed class BridgeInPlaceComponentUpdateService
{
    public static string OccurrenceName(string componentId, int bodyOrdinal) =>
        SolidWorksAssemblySyncPlanner.BuildOccurrenceName(componentId, bodyOrdinal);

    public BridgeAssemblyReconciliationResult Reconcile(
        IReadOnlyList<BridgeOccurrenceSnapshot> live,
        IReadOnlyList<BridgeExpectedComponent> expected,
        IReadOnlyList<(string ComponentId, int BodyOrdinal)> knownIdentities,
        IReadOnlyDictionary<string, string> previousGeometryByOccurrence)
    {
        var blockers = new List<string>();
        var entries = new List<BridgeReconciliationEntry>();
        var expectedByName = new Dictionary<string, BridgeExpectedComponent>(StringComparer.Ordinal);
        foreach (var component in expected)
        {
            var name = OccurrenceName(component.ComponentId, component.BodyOrdinal);
            if (!expectedByName.TryAdd(name, component))
            {
                blockers.Add("Duplicate expected identity for occurrence " + name + ".");
                entries.Add(new BridgeReconciliationEntry(component.ComponentId, component.BodyOrdinal, name,
                    null, BridgeOccurrenceClassification.IdentityConflict, "duplicate_expected_identity"));
            }
        }

        var liveByName = new Dictionary<string, BridgeOccurrenceSnapshot>(StringComparer.Ordinal);
        foreach (var occurrence in live)
        {
            if (!liveByName.TryAdd(occurrence.OccurrenceName, occurrence))
            {
                blockers.Add("Duplicate live occurrence " + occurrence.OccurrenceName + ".");
                continue;
            }
        }

        foreach (var (name, component) in expectedByName)
        {
            if (!liveByName.TryGetValue(name, out var occurrence))
            {
                entries.Add(new BridgeReconciliationEntry(component.ComponentId, component.BodyOrdinal, name,
                    null, BridgeOccurrenceClassification.Added, "missing_in_assembly"));
                continue;
            }

            var previousGeometry = previousGeometryByOccurrence.TryGetValue(name, out var fingerprint)
                ? fingerprint
                : string.Empty;
            var classification = string.Equals(previousGeometry, component.GeometryFingerprint, StringComparison.Ordinal)
                ? BridgeOccurrenceClassification.Unchanged
                : BridgeOccurrenceClassification.Changed;
            entries.Add(new BridgeReconciliationEntry(component.ComponentId, component.BodyOrdinal, name,
                occurrence.PartPath, classification,
                classification == BridgeOccurrenceClassification.Unchanged
                    ? "geometry_fingerprint_match"
                    : "geometry_fingerprint_changed"));
        }

        foreach (var occurrence in live.Where(item => !expectedByName.ContainsKey(item.OccurrenceName)))
        {
            var known = knownIdentities.FirstOrDefault(item =>
                string.Equals(OccurrenceName(item.ComponentId, item.BodyOrdinal), occurrence.OccurrenceName,
                    StringComparison.Ordinal));
            if (known.ComponentId is null)
            {
                entries.Add(new BridgeReconciliationEntry(string.Empty, 0, occurrence.OccurrenceName,
                    occurrence.PartPath, BridgeOccurrenceClassification.Unknown, "unknown_occurrence"));
                blockers.Add("Unknown occurrence " + occurrence.OccurrenceName + " cannot be reconciled.");
            }
            else
            {
                entries.Add(new BridgeReconciliationEntry(known.ComponentId, known.BodyOrdinal,
                    occurrence.OccurrenceName, occurrence.PartPath, BridgeOccurrenceClassification.Removed,
                    "confirmed_identity_missing_from_plan"));
            }
        }

        return new BridgeAssemblyReconciliationResult(entries, blockers, blockers.Count == 0);
    }

    public BridgeInPlaceUpdateResult Update(
        string assemblyPath,
        IReadOnlyList<BridgeExpectedComponent> expected,
        IReadOnlyList<(string ComponentId, int BodyOrdinal)> knownIdentities,
        IReadOnlyDictionary<string, string> previousGeometryByOccurrence,
        IBridgeAssemblyAccess access,
        Func<BridgeExpectedComponent, string>? importPart = null,
        Action<string>? cleanup = null)
    {
        var diagnostics = new List<string>();
        var deviations = new List<string>();
        var live = access.Read(assemblyPath, reopen: false);
        if (live is null)
            return Result(BridgeInPlaceUpdateStatus.Blocked, assemblyPath,
                new BridgeAssemblyReconciliationResult(Array.Empty<BridgeReconciliationEntry>(),
                    new[] { "The assembly could not be read." }, false),
                diagnostics, deviations, false, false, "The assembly could not be read.");
        var reconciliation = Reconcile(live, expected, knownIdentities, previousGeometryByOccurrence);
        if (!reconciliation.CanProceed)
            return Result(BridgeInPlaceUpdateStatus.Blocked, assemblyPath, reconciliation, diagnostics, deviations,
                false, false, "Assembly reconciliation found identity or unknown-occurrence blockers.");

        var changed = reconciliation.Entries
            .Where(item => item.Classification == BridgeOccurrenceClassification.Changed)
            .ToArray();
        var added = reconciliation.Entries
            .Where(item => item.Classification == BridgeOccurrenceClassification.Added)
            .ToArray();
        var removed = reconciliation.Entries
            .Where(item => item.Classification == BridgeOccurrenceClassification.Removed)
            .ToArray();
        if (changed.Length == 0 && added.Length == 0 && removed.Length == 0)
            return Result(BridgeInPlaceUpdateStatus.NoOp, assemblyPath, reconciliation, diagnostics, deviations,
                false, false, "The assembly already matches the incremental plan.");

        var baseline = live.ToDictionary(item => item.OccurrenceName, item => item, StringComparer.Ordinal);
        var replacementPaths = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in changed)
        {
            var component = expected.First(item =>
                string.Equals(OccurrenceName(item.ComponentId, item.BodyOrdinal), entry.OccurrenceName,
                    StringComparison.Ordinal));
            var newPart = importPart is null ? component.NewPartPath : importPart(component);
            if (string.IsNullOrWhiteSpace(newPart) || !File.Exists(newPart))
            {
                diagnostics.Add("The new prepared part for " + entry.OccurrenceName + " is unavailable.");
                return Result(BridgeInPlaceUpdateStatus.ImportFailed, assemblyPath, reconciliation, diagnostics,
                    deviations, false, false, "New geometry import failed.");
            }

            var (newSolid, newBox) = access.ReadPartGeometry(newPart);
            var newFingerprint = newSolid.ToString(CultureInfo.InvariantCulture) + "|" + newBox;
            if (!string.Equals(newFingerprint, component.GeometryFingerprint, StringComparison.Ordinal))
            {
                deviations.Add("New part geometry does not match the prepared artifact for " +
                               entry.OccurrenceName + "; the old component was not replaced.");
                return Result(BridgeInPlaceUpdateStatus.GeometryMismatch, assemblyPath, reconciliation,
                    diagnostics, deviations, false, false,
                    "New geometry verification failed before replacement.");
            }

            if (!access.ReplaceOccurrence(assemblyPath, entry.OccurrenceName, newPart))
            {
                diagnostics.Add("ReplaceComponents failed for " + entry.OccurrenceName + ".");
                return Result(BridgeInPlaceUpdateStatus.ImportFailed, assemblyPath, reconciliation, diagnostics,
                    deviations, false, false, "Component replacement failed.");
            }

            replacementPaths[entry.OccurrenceName] = newPart;
        }

        foreach (var entry in added)
        {
            var component = expected.First(item =>
                string.Equals(OccurrenceName(item.ComponentId, item.BodyOrdinal), entry.OccurrenceName,
                    StringComparison.Ordinal));
            var newPart = importPart is null ? component.NewPartPath : importPart(component);
            if (!access.AddOccurrence(assemblyPath, entry.OccurrenceName, newPart))
            {
                diagnostics.Add("AddComponent failed for " + entry.OccurrenceName + ".");
                return Result(BridgeInPlaceUpdateStatus.ImportFailed, assemblyPath, reconciliation, diagnostics,
                    deviations, false, false, "Component addition failed.");
            }

            replacementPaths[entry.OccurrenceName] = newPart;
        }

        foreach (var entry in removed)
        {
            if (!access.RemoveOccurrence(assemblyPath, entry.OccurrenceName))
            {
                diagnostics.Add("Removing occurrence failed for " + entry.OccurrenceName + ".");
                return Result(BridgeInPlaceUpdateStatus.ImportFailed, assemblyPath, reconciliation, diagnostics,
                    deviations, false, false, "Component removal failed.");
            }
        }

        var afterReplace = access.Read(assemblyPath, reopen: false);
        if (afterReplace is null)
        {
            diagnostics.Add("The assembly could not be read after replacement.");
            return Result(BridgeInPlaceUpdateStatus.RecoveryRequired, assemblyPath, reconciliation,
                diagnostics, deviations, false, false,
                "The assembly could not be verified after replacement; recovery is required.");
        }

        var replaceStatus = Verify(afterReplace, expected, baseline, replacementPaths, reconciliation, diagnostics,
            deviations, out var replaceDeviations);
        deviations.AddRange(replaceDeviations);
        if (replaceStatus != BridgeInPlaceUpdateStatus.Verified)
            return Result(replaceStatus, assemblyPath, reconciliation, diagnostics, deviations, false, false,
                "The assembly after replacement does not match the expected state.");

        if (!access.Save(assemblyPath))
        {
            diagnostics.Add("Saving the updated assembly failed.");
            return Result(BridgeInPlaceUpdateStatus.ImportFailed, assemblyPath, reconciliation, diagnostics,
                deviations, false, false, "Saving the updated assembly failed.");
        }

        var reopened = access.Read(assemblyPath, reopen: true);
        if (reopened is null)
        {
            diagnostics.Add("The updated assembly could not be reopened.");
            return Result(BridgeInPlaceUpdateStatus.ImportedUnverified, assemblyPath, reconciliation,
                diagnostics, deviations, true, false,
                "The assembly was saved but could not be reopened.");
        }

        var reopenStatus = Verify(reopened, expected, baseline, replacementPaths, reconciliation, diagnostics,
            deviations, out var reopenDeviations);
        deviations.AddRange(reopenDeviations);
        if (reopenStatus != BridgeInPlaceUpdateStatus.Verified)
            return Result(reopenStatus, assemblyPath, reconciliation, diagnostics, deviations, true, true,
                "The reopened assembly does not match the expected state.");

        return Result(BridgeInPlaceUpdateStatus.Updated, assemblyPath, reconciliation, diagnostics, deviations,
            true, true, "Only the requested components were updated and the assembly was verified after reopen.");
    }

    private static BridgeInPlaceUpdateStatus Verify(
        IReadOnlyList<BridgeOccurrenceSnapshot> snapshot,
        IReadOnlyList<BridgeExpectedComponent> expected,
        IReadOnlyDictionary<string, BridgeOccurrenceSnapshot> baseline,
        IReadOnlyDictionary<string, string> replacementPaths,
        BridgeAssemblyReconciliationResult reconciliation,
        List<string> diagnostics,
        List<string> deviations,
        out List<string> found)
    {
        found = new List<string>();
        var byName = snapshot.ToDictionary(item => item.OccurrenceName, StringComparer.Ordinal);
        var consumed = new HashSet<string>(StringComparer.Ordinal);
        var status = BridgeInPlaceUpdateStatus.Verified;
        foreach (var entry in reconciliation.Entries)
        {
            if (entry.Classification is BridgeOccurrenceClassification.IdentityConflict
                or BridgeOccurrenceClassification.Unknown)
            {
                deviations.Add("Unresolved identity remains: " + entry.OccurrenceName + ".");
                status = BridgeInPlaceUpdateStatus.IdentityMismatch;
                continue;
            }

            if (entry.Classification == BridgeOccurrenceClassification.Removed)
            {
                if (byName.ContainsKey(entry.OccurrenceName))
                {
                    deviations.Add("Removed occurrence is still present: " + entry.OccurrenceName + ".");
                    status = BridgeInPlaceUpdateStatus.GeometryMismatch;
                }

                continue;
            }

            var component = expected.First(item =>
                string.Equals(OccurrenceName(item.ComponentId, item.BodyOrdinal), entry.OccurrenceName,
                    StringComparison.Ordinal));
            BridgeOccurrenceSnapshot? occurrence = null;
            if (entry.Classification is BridgeOccurrenceClassification.Changed
                or BridgeOccurrenceClassification.Added)
            {
                // ReplaceComponents may rename the occurrence to the new part name. Identity is the proven
                // component mapping, not the occurrence name; the replaced instance is found by its part
                // reference and must be unique.
                var expectedNewPath = replacementPaths.TryGetValue(entry.OccurrenceName, out var replacedPath)
                    ? replacedPath
                    : component.NewPartPath;
                var candidates = snapshot
                    .Where(item => !consumed.Contains(item.OccurrenceName)
                                   && string.Equals(item.PartPath, expectedNewPath,
                                       StringComparison.OrdinalIgnoreCase))
                    .ToArray();
                if (candidates.Length != 1)
                {
                    deviations.Add("The updated occurrence for " + entry.OccurrenceName +
                                   " is missing or ambiguous (found " + candidates.Length + ").");
                    status = BridgeInPlaceUpdateStatus.IdentityMismatch;
                    continue;
                }

                occurrence = candidates[0];
                consumed.Add(occurrence.OccurrenceName);
            }
            else if (!byName.TryGetValue(entry.OccurrenceName, out occurrence))
            {
                deviations.Add("Expected occurrence is missing: " + entry.OccurrenceName + ".");
                status = BridgeInPlaceUpdateStatus.IdentityMismatch;
                continue;
            }
            else
            {
                consumed.Add(occurrence.OccurrenceName);
            }

            if (occurrence is null)
            {
                deviations.Add("Expected occurrence could not be resolved: " + entry.OccurrenceName + ".");
                status = BridgeInPlaceUpdateStatus.IdentityMismatch;
                continue;
            }

            if (entry.Classification == BridgeOccurrenceClassification.Changed
                && baseline.TryGetValue(entry.OccurrenceName, out var targetBefore)
                && !string.Equals(targetBefore.Transform, occurrence.Transform, StringComparison.Ordinal))
            {
                deviations.Add("The updated occurrence moved: " + entry.OccurrenceName + ".");
                status = BridgeInPlaceUpdateStatus.GeometryMismatch;
            }

            var expectedFingerprint = component.GeometryFingerprint;
            var actualFingerprint = occurrence.SolidBodyCount.ToString(CultureInfo.InvariantCulture) + "|" +
                                    occurrence.BoundingBox;
            if (!string.Equals(expectedFingerprint, actualFingerprint, StringComparison.Ordinal))
            {
                deviations.Add("Geometry mismatch for " + entry.OccurrenceName + ".");
                status = BridgeInPlaceUpdateStatus.GeometryMismatch;
            }

            if (entry.Classification == BridgeOccurrenceClassification.Unchanged
                && baseline.TryGetValue(entry.OccurrenceName, out var before))
            {
                if (!string.Equals(before.PartPath, occurrence.PartPath, StringComparison.OrdinalIgnoreCase))
                {
                    deviations.Add("Unchanged occurrence part reference changed: " + entry.OccurrenceName + ".");
                    status = BridgeInPlaceUpdateStatus.GeometryMismatch;
                }

                if (!string.Equals(before.Transform, occurrence.Transform, StringComparison.Ordinal))
                {
                    deviations.Add("Unchanged occurrence transform changed: " + entry.OccurrenceName + ".");
                    status = BridgeInPlaceUpdateStatus.GeometryMismatch;
                }
            }
        }

        if (snapshot.Count != expected.Count)
        {
            deviations.Add("Assembly occurrence count differs from the expected plan.");
            status = BridgeInPlaceUpdateStatus.GeometryMismatch;
        }

        return status;
    }

    private static BridgeInPlaceUpdateResult Result(
        BridgeInPlaceUpdateStatus status,
        string assemblyPath,
        BridgeAssemblyReconciliationResult reconciliation,
        IReadOnlyList<string> diagnostics,
        IReadOnlyList<string> deviations,
        bool saved,
        bool reopened,
        string reason) =>
        new(status, assemblyPath, reconciliation.Entries, diagnostics, deviations, saved, reopened, reason);
}

/// <summary>
/// Production CAD boundary for in-place updates. Selection + ReplaceComponents is the documented
/// SOLIDWORKS single-occurrence replacement path; success is never accepted without reading the
/// assembly back (the service verifies composition, references and transforms).
/// </summary>
public sealed class SolidWorksAssemblyAccess : IBridgeAssemblyAccess
{
    private readonly ISldWorks _solidWorks;

    public SolidWorksAssemblyAccess(ISldWorks solidWorks)
    {
        _solidWorks = solidWorks ?? throw new ArgumentNullException(nameof(solidWorks));
    }

    public IReadOnlyList<BridgeOccurrenceSnapshot>? Read(string assemblyPath, bool reopen)
    {
        var errors = 0;
        var warnings = 0;
        var document = _solidWorks.OpenDoc6(
            assemblyPath,
            (int)swDocumentTypes_e.swDocASSEMBLY,
            (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
            string.Empty,
            ref errors,
            ref warnings) as ModelDoc2;
        if (document is not AssemblyDoc assembly)
        {
            CloseDocument(document);
            return null;
        }

        var result = new List<BridgeOccurrenceSnapshot>();
        foreach (var entry in assembly.GetComponents(false) as object[] ?? Array.Empty<object>())
        {
            if (entry is not IComponent2 component)
                continue;
            var part = component.GetModelDoc2() as PartDoc;
            var (solid, box) = ReadGeometry(part);
            result.Add(new BridgeOccurrenceSnapshot(
                component.Name2,
                component.GetPathName(),
                ReadTransform(component),
                solid,
                box,
                component.IsSuppressed()));
        }

        _solidWorks.CloseDoc(document.GetTitle());
        return result;
    }

    public (int Solid, string Box) ReadPartGeometry(string partPath)
    {
        var errors = 0;
        var warnings = 0;
        var document = _solidWorks.OpenDoc6(
            partPath,
            (int)swDocumentTypes_e.swDocPART,
            (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
            string.Empty,
            ref errors,
            ref warnings) as ModelDoc2;
        try
        {
            return ReadGeometry(document as PartDoc);
        }
        finally
        {
            CloseDocument(document);
        }
    }

    public bool ReplaceOccurrence(string assemblyPath, string occurrenceName, string newPartPath)
    {
        var document = OpenAssembly(assemblyPath);
        try
        {
            if (document is not ModelDoc2 model || model is not AssemblyDoc assembly)
                return false;

            // Load the replacement part so ReplaceComponents can resolve the document, then re-activate
            // the assembly before selecting the occurrence.
            var openErrors = 0;
            var openWarnings = 0;
            var newPartDocument = _solidWorks.OpenDoc6(
                newPartPath,
                (int)swDocumentTypes_e.swDocPART,
                (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
                string.Empty,
                ref openErrors,
                ref openWarnings) as ModelDoc2;
            try
            {
                var activateErrors = 0;
                _solidWorks.ActivateDoc3(model.GetTitle(), false, 0, ref activateErrors);
                model.ClearSelection2(true);
                var component = FindComponent(assembly, occurrenceName);
                if (component is null || !component.Select4(false, null, false))
                    return false;
                var replaced = assembly.ReplaceComponents(newPartPath, string.Empty, false, false);
                model.ClearSelection2(true);
                return replaced && SaveDocument(model, assemblyPath);
            }
            finally
            {
                if (newPartDocument is not null)
                    CloseDocument(newPartDocument);
            }
        }
        finally
        {
            CloseDocument(document);
        }
    }

    public bool AddOccurrence(string assemblyPath, string occurrenceName, string partPath)
    {
        var document = OpenAssembly(assemblyPath);
        try
        {
            if (document is not AssemblyDoc assembly)
                return false;
            var added = assembly.AddComponent5(
                partPath,
                (int)swAddComponentConfigOptions_e.swAddComponentConfigOptions_CurrentSelectedConfig,
                string.Empty,
                false,
                string.Empty,
                0,
                0,
                0) is not null;
            return added && document is ModelDoc2 addedModel && SaveDocument(addedModel, assemblyPath);
        }
        finally
        {
            CloseDocument(document);
        }
    }

    public bool RemoveOccurrence(string assemblyPath, string occurrenceName)
    {
        var document = OpenAssembly(assemblyPath);
        try
        {
            if (document is not ModelDoc2 model || model is not AssemblyDoc assembly)
                return false;
            model.ClearSelection2(true);
            var component = FindComponent(assembly, occurrenceName);
            if (component is null || !component.Select4(false, null, false))
                return false;
            model.EditDelete();
            model.ClearSelection2(true);
            return SaveDocument(model, assemblyPath);
        }
        finally
        {
            CloseDocument(document);
        }
    }

    public bool Save(string assemblyPath)
    {
        var document = OpenAssembly(assemblyPath);
        try
        {
            if (document is not ModelDoc2 model)
                return false;
            var errors = 0;
            var warnings = 0;
            return model.Extension.SaveAs3(
                assemblyPath,
                (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
                (int)swSaveAsOptions_e.swSaveAsOptions_Silent,
                null,
                null,
                ref errors,
                ref warnings);
        }
        finally
        {
            CloseDocument(document);
        }
    }

    private ModelDoc2? OpenAssembly(string assemblyPath)
    {
        var errors = 0;
        var warnings = 0;
        var document = _solidWorks.OpenDoc6(
            assemblyPath,
            (int)swDocumentTypes_e.swDocASSEMBLY,
            (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
            string.Empty,
            ref errors,
            ref warnings) as ModelDoc2;
        if (document is not null)
        {
            var activateErrors = 0;
            _solidWorks.ActivateDoc3(document.GetTitle(), false, 0, ref activateErrors);
        }

        return document;
    }

    private static bool SaveDocument(ModelDoc2 document, string assemblyPath)
    {
        var errors = 0;
        var warnings = 0;
        return document.Extension.SaveAs3(
            assemblyPath,
            (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
            (int)swSaveAsOptions_e.swSaveAsOptions_Silent,
            null,
            null,
            ref errors,
            ref warnings);
    }

    private static IComponent2? FindComponent(AssemblyDoc assembly, string occurrenceName) =>
        (assembly.GetComponents(false) as object[] ?? Array.Empty<object>())
        .OfType<IComponent2>()
        .FirstOrDefault(item => string.Equals(item.Name2, occurrenceName, StringComparison.Ordinal));

    private void CloseDocument(ModelDoc2? document)
    {
        if (document is null)
            return;
        try
        {
            _solidWorks.CloseDoc(document.GetTitle());
        }
        catch
        {
            // Closing an already closed document is not an error here.
        }
    }

    private static (int Solid, string Box) ReadGeometry(PartDoc? part)
    {
        if (part is null)
            return (0, string.Empty);
        var solid = part.GetBodies2((int)swBodyType_e.swSolidBody, false) as object[] ?? Array.Empty<object>();
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity, minZ = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity, maxZ = double.NegativeInfinity;
        foreach (var entry in solid)
        {
            if (entry is not IBody2 body || body.GetBodyBox() is not double[] { Length: >= 6 } box)
                continue;
            minX = Math.Min(minX, box[0] * 1000.0);
            minY = Math.Min(minY, box[1] * 1000.0);
            minZ = Math.Min(minZ, box[2] * 1000.0);
            maxX = Math.Max(maxX, box[3] * 1000.0);
            maxY = Math.Max(maxY, box[4] * 1000.0);
            maxZ = Math.Max(maxZ, box[5] * 1000.0);
        }

        return (solid.Length, double.IsInfinity(minX)
            ? string.Empty
            : string.Join(",", new[] { minX, minY, minZ, maxX, maxY, maxZ }
                .Select(value => value.ToString("R", CultureInfo.InvariantCulture))));
    }

    private static string ReadTransform(IComponent2 component)
    {
        try
        {
            return component.Transform2?.ArrayData is double[] values
                ? string.Join(",", values.Select(value => value.ToString("R", CultureInfo.InvariantCulture)))
                : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}
