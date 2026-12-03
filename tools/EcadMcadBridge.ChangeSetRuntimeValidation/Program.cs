using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Interop;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace EcadMcadBridge.ChangeSetRuntimeValidation;

/// <summary>
/// BRIDGE-000086 Stage B runtime harness. It refuses to touch SOLIDWORKS unless invoked with
/// --confirm-run, which requires explicit operator authorization. Stage A does not run this harness.
///
/// Fixture: A1 and A2 share PartA; B1 references PartB; C1 references PartC. The change set replaces A1
/// with PartA2, adds D1, removes C1 and keeps A2/B1. It validates the multi-operation execution,
/// Save/Reopen, repeat NoOp, and recovery after an interruption following the first successful Replace.
/// </summary>
internal static class Program
{
    private const string ApiDirectory = @"E:\Program Files\SOLIDWORKS Corp\SOLIDWORKS";

    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void RegisterInteropResolver()
    {
        AppDomain.CurrentDomain.AssemblyResolve += (_, eventArgs) =>
        {
            var name = new System.Reflection.AssemblyName(eventArgs.Name).Name;
            if (name is "SolidWorks.Interop.sldworks" or "SolidWorks.Interop.swconst")
            {
                var path = Path.Combine(ApiDirectory, name + ".dll");
                return File.Exists(path) ? System.Reflection.Assembly.LoadFrom(path) : null;
            }

            return null;
        };
    }

    [STAThread]
    private static int Main(string[] args)
    {
        Console.WriteLine("BRIDGE-000086 Stage B runtime harness");
        Console.WriteLine("Fixture: A1/A2 -> PartA, B1 -> PartB, C1 -> PartC; change set: Replace A1, Add D1, Remove C1.");
        Console.WriteLine("Checks: global preflight, prepare, selective multi-operation apply, Save/Reopen, repeat NoOp, recovery.");
        Console.WriteLine("Isolation: all files are created under a private temp workspace; no user documents.");
        if (!args.Contains("--confirm-run", StringComparer.Ordinal))
        {
            Console.WriteLine("Stage B: Not run — awaiting explicit operator authorization.");
            Console.WriteLine("Re-run with --confirm-run after the operator approves a controlled SOLIDWORKS session.");
            return 2;
        }

        var workspace = Path.Combine(Path.GetTempPath(), "bridge-086-runtime-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspace);
        var report = new RuntimeReport { Workspace = workspace };
        try
        {
            ISldWorks? solidWorks = null;
            var connectMessage = string.Empty;
            var connectTimer = System.Diagnostics.Stopwatch.StartNew();
            while (connectTimer.Elapsed < TimeSpan.FromMinutes(4))
            {
                if (SolidWorksConnection.TryConnect(out solidWorks, out connectMessage)
                    && solidWorks is not null)
                    break;
                Thread.Sleep(3000);
            }

            if (solidWorks is null)
                return Fail(report, workspace, "Blocked", connectMessage, 2);

            report.SolidWorksVersion = solidWorks.RevisionNumber();
            var template = solidWorks.GetUserPreferenceStringValue(
                (int)swUserPreferenceStringValue_e.swDefaultTemplateAssembly);
            if (string.IsNullOrWhiteSpace(template) || !File.Exists(template))
                return Fail(report, workspace, "Blocked", "No default assembly template is configured.", 2);

            var store = new BridgePreparedGeometryArtifactStore(Path.Combine(workspace, "prepared"));
            var stepA = WriteFixture(workspace, "PartA.step", 1.0);
            var stepB = WriteFixture(workspace, "PartB.step", 1.3);
            var stepC = WriteFixture(workspace, "PartC.step", 0.7);
            var stepA2 = WriteFixture(workspace, "PartA2.step", 1.2);
            var stepD = WriteFixture(workspace, "PartD.step", 0.55);
            var artifactA = Prepare(store, stepA, "artifact-a");
            var artifactB = Prepare(store, stepB, "artifact-b");
            var artifactC = Prepare(store, stepC, "artifact-c");
            var artifactA2 = Prepare(store, stepA2, "artifact-a2");
            var artifactD = Prepare(store, stepD, "artifact-d");
            report.FixtureSha = new FixtureHashes(
                Sha256(File.ReadAllBytes(stepA)),
                Sha256(File.ReadAllBytes(stepB)),
                Sha256(File.ReadAllBytes(stepC)),
                Sha256(File.ReadAllBytes(stepA2)),
                Sha256(File.ReadAllBytes(stepD)));

            var importer = new BridgeStepPartImportService(solidWorks, store);
            var partA = Path.Combine(workspace, "PartA.SLDPRT");
            var partB = Path.Combine(workspace, "PartB.SLDPRT");
            var partC = Path.Combine(workspace, "PartC.SLDPRT");
            var partA2 = Path.Combine(workspace, "PartA2.SLDPRT");
            var partD = Path.Combine(workspace, "PartD.SLDPRT");
            foreach (var (artifact, path) in new[]
                     {
                         (artifactA, partA), (artifactB, partB), (artifactC, partC),
                         (artifactA2, partA2), (artifactD, partD),
                     })
            {
                var import = importer.Import(artifact, path);
                report.Imports.Add(new ImportEvidence(artifact, import.Status.ToString(), import.Reason));
                if (import.Status != BridgePartImportStatus.Verified)
                    return Fail(report, workspace, "Failed", "Part import failed: " + import.Reason, 1);
            }

            var main = Path.Combine(workspace, "Runtime.SLDASM");
            if (!CreateAssembly(solidWorks, template, main, partA, partB, partC, report))
                return Save(report, workspace, 1);

            var access = new SolidWorksAssemblyAccess(solidWorks);
            var baseline = access.Read(main, reopen: false);
            if (baseline is null)
                return Fail(report, workspace, "Blocked", "The fixture assembly could not be read.", 2);
            report.Baseline = baseline;

            var plan = BuildPlan(access, main, baseline, partA, partB, partC, partA2, partD,
                artifactA2, artifactD, report);
            if (plan is null)
                return Save(report, workspace, 1);
            report.Operations = plan.Operations.Select(item => new OperationEvidence(
                item.OperationId, item.Type.ToString(), item.ComponentId, item.BodyOrdinal,
                item.PreviousPartPath, item.NewPartPath, item.ExpectedGeometryFingerprint,
                item.ExpectedTransform, item.OccurrenceName)).ToArray();

            var journalPath = Path.Combine(workspace, "bridge-086-journal.jsonl");
            var journal = new BridgeChangeSetJournal(journalPath);
            var result = new BridgeChangeSetExecutionService().Execute(
                main, plan.Operations, access, prepare: item => item.NewPartPath,
                artifactAvailable: _ => true, journal: journal);
            report.ChangeSet = result;
            report.Journal = journal.Entries;

            var after = access.Read(main, reopen: false);
            report.After = after;
            report.ChangeSetEvidence = Evaluate(after, baseline, plan, partA, partA2, partB, partC, partD);
            if (result.Status != BridgeInPlaceUpdateStatus.Verified
                || !report.ChangeSetEvidence.AllPassed)
                return Fail(report, workspace, "Failed",
                    "The change set did not produce the expected verified composition.", 1);

            var repeat = new BridgeChangeSetExecutionService().Execute(
                main, plan.Operations, access, prepare: item => item.NewPartPath,
                artifactAvailable: _ => true);
            report.RepeatStatus = repeat.Status.ToString();
            if (repeat.Status != BridgeInPlaceUpdateStatus.NoOp)
                return Fail(report, workspace, "Failed", "Repeat change set was not NoOp.", 1);

            // Recovery: perform the first Replace outside the change set (simulated interruption), then
            // let reconciliation discover it and finish only the remaining operations.
            var recovery = Path.Combine(workspace, "Recovery.SLDASM");
            if (!CreateAssembly(solidWorks, template, recovery, partA, partB, partC, report))
                return Save(report, workspace, 1);
            var recoveryAccess = new SolidWorksAssemblyAccess(solidWorks);
            var recoveryBaseline = recoveryAccess.Read(recovery, reopen: false);
            if (recoveryBaseline is null)
                return Fail(report, workspace, "Blocked", "The recovery assembly could not be read.", 2);
            var recoveryPlan = BuildPlan(recoveryAccess, recovery, recoveryBaseline, partA, partB, partC,
                partA2, partD, artifactA2, artifactD, report);
            if (recoveryPlan is null)
                return Save(report, workspace, 1);
            if (!recoveryAccess.ReplaceOccurrence(recovery, recoveryPlan.A1, partA2))
                return Fail(report, workspace, "Failed", "The simulated first Replace failed.", 1);

            var recovered = new BridgeChangeSetExecutionService().Execute(
                recovery, recoveryPlan.Operations, recoveryAccess,
                prepare: item => item.NewPartPath, artifactAvailable: _ => true);
            report.Recovery = recovered;
            var recoveryAfter = recoveryAccess.Read(recovery, reopen: false);
            report.RecoveryAfter = recoveryAfter;
            report.RecoveryEvidence = Evaluate(recoveryAfter, recoveryBaseline, recoveryPlan,
                partA, partA2, partB, partC, partD);
            if (recovered.Status != BridgeInPlaceUpdateStatus.Updated
                || !report.RecoveryEvidence.AllPassed)
                return Fail(report, workspace, "Failed",
                    "Recovery did not finish the change set without duplicates.", 1);

            try
            {
                report.OpenDocumentsAfter = (solidWorks.GetDocuments() as object[])?.Length ?? 0;
            }
            catch
            {
                report.OpenDocumentsAfter = -1;
            }

            Cleanup(workspace);
            report.Cleanup = "completed";
            return Save(report, workspace, 0);
        }
        catch (Exception ex)
        {
            return Fail(report, workspace, "Failed", ex.GetType().Name + ": " + ex.Message, 1);
        }
    }

    private static ChangeSetPlan? BuildPlan(
        IBridgeAssemblyAccess access,
        string assembly,
        IReadOnlyList<BridgeOccurrenceSnapshot> baseline,
        string partA,
        string partB,
        string partC,
        string partA2,
        string partD,
        string artifactA2,
        string artifactD,
        RuntimeReport report)
    {
        var names = baseline.Select(item => item.OccurrenceName).ToArray();
        var a = names.Where(item => item.StartsWith("PartA", StringComparison.OrdinalIgnoreCase))
            .OrderBy(item => item, StringComparer.Ordinal).ToArray();
        var a1 = a.FirstOrDefault();
        var a2 = a.Skip(1).FirstOrDefault();
        var b1 = names.FirstOrDefault(item => item.StartsWith("PartB", StringComparison.OrdinalIgnoreCase));
        var c1 = names.FirstOrDefault(item => item.StartsWith("PartC", StringComparison.OrdinalIgnoreCase));
        if (a1 is null || a2 is null || b1 is null || c1 is null)
        {
            report.Status = "Failed";
            report.Reason = "The fixture assembly does not contain A1/A2/B1/C1.";
            return null;
        }

        var baselineByName = baseline.ToDictionary(item => item.OccurrenceName, StringComparer.Ordinal);

        // Probe the placement and occurrence name AddComponent5 will produce for D, then remove it again
        // so the change set starts from the four-occurrence baseline.
        if (!access.AddOccurrence(assembly, "BRIDGE-D-probe", partD))
        {
            report.Status = "Failed";
            report.Reason = "The Add probe could not insert PartD.";
            return null;
        }

        var probe = access.Read(assembly, reopen: false);
        var added = probe?.FirstOrDefault(item =>
            string.Equals(item.PartPath, partD, StringComparison.OrdinalIgnoreCase));
        if (added is null)
        {
            report.Status = "Failed";
            report.Reason = "The Add probe did not produce a PartD occurrence.";
            return null;
        }

        if (!access.RemoveOccurrence(assembly, added.OccurrenceName) || !access.Save(assembly))
        {
            report.Status = "Failed";
            report.Reason = "The Add probe could not be removed.";
            return null;
        }

        var clean = access.Read(assembly, reopen: false);
        if (clean is null || clean.Count != 4
            || clean.Any(item => string.Equals(item.PartPath, partD, StringComparison.OrdinalIgnoreCase)))
        {
            report.Status = "Failed";
            report.Reason = "The Add probe did not restore the four-occurrence baseline.";
            return null;
        }

        var (newSolid, newBox) = access.ReadPartGeometry(partA2);
        var (dSolid, dBox) = access.ReadPartGeometry(partD);
        var operations = new[]
        {
            Operation("op-a1", BridgeChangeSetOperationType.ReplaceOccurrence, "component-a1", 0,
                partA, artifactA2, partA2, Fingerprint(baselineByName[a1]), GeometryFingerprint(newSolid, newBox),
                baselineByName[a1].Transform, a1),
            Operation("op-a2", BridgeChangeSetOperationType.KeepUnchanged, "component-a2", 0,
                partA, null, null, Fingerprint(baselineByName[a2]), Fingerprint(baselineByName[a2]),
                baselineByName[a2].Transform, a2),
            Operation("op-b1", BridgeChangeSetOperationType.KeepUnchanged, "component-b1", 0,
                partB, null, null, Fingerprint(baselineByName[b1]), Fingerprint(baselineByName[b1]),
                baselineByName[b1].Transform, b1),
            Operation("op-c1", BridgeChangeSetOperationType.RemoveOccurrence, "component-c1", 0,
                partC, null, null, Fingerprint(baselineByName[c1]), null,
                baselineByName[c1].Transform, c1),
            Operation("op-d1", BridgeChangeSetOperationType.AddOccurrence, "component-d1", 0,
                null, artifactD, partD, null, GeometryFingerprint(dSolid, dBox), added.Transform,
                added.OccurrenceName),
        };

        return new ChangeSetPlan(operations, a1, a2, b1, c1, added.OccurrenceName, added.Transform);
    }

    private static BridgeChangeSetOperation Operation(
        string id,
        BridgeChangeSetOperationType type,
        string componentId,
        int bodyOrdinal,
        string? previousPart,
        string? artifact,
        string? newPart,
        string? previousFingerprint,
        string? expectedFingerprint,
        string transform,
        string occurrenceName) =>
        new(id, type, componentId, bodyOrdinal, previousPart, artifact, newPart, previousFingerprint,
            expectedFingerprint, transform, OccurrenceName: occurrenceName);

    private static ChangeSetEvidence Evaluate(
        IReadOnlyList<BridgeOccurrenceSnapshot>? snapshot,
        IReadOnlyList<BridgeOccurrenceSnapshot> baseline,
        ChangeSetPlan plan,
        string partA,
        string partA2,
        string partB,
        string partC,
        string partD)
    {
        if (snapshot is null)
            return new ChangeSetEvidence(false, 0, false, false, false, false, false, false, false);
        var baselineByName = baseline.ToDictionary(item => item.OccurrenceName, StringComparer.Ordinal);
        var a1Replaced = snapshot.Count(item =>
            string.Equals(item.PartPath, partA2, StringComparison.OrdinalIgnoreCase)) == 1
            && snapshot.Any(item =>
                string.Equals(item.PartPath, partA2, StringComparison.OrdinalIgnoreCase)
                && string.Equals(item.Transform, baselineByName[plan.A1].Transform, StringComparison.Ordinal));
        var a2 = snapshot.FirstOrDefault(item => string.Equals(item.OccurrenceName, plan.A2, StringComparison.Ordinal));
        var b1 = snapshot.FirstOrDefault(item => string.Equals(item.OccurrenceName, plan.B1, StringComparison.Ordinal));
        var c1Removed = snapshot.All(item =>
            !string.Equals(item.OccurrenceName, plan.C1, StringComparison.Ordinal));
        var d1Present = snapshot.Count(item =>
            string.Equals(item.PartPath, partD, StringComparison.OrdinalIgnoreCase)) == 1;
        var a2Ok = a2 is not null
                   && string.Equals(a2.PartPath, partA, StringComparison.OrdinalIgnoreCase)
                   && string.Equals(a2.Transform, baselineByName[plan.A2].Transform, StringComparison.Ordinal);
        var b1Ok = b1 is not null
                   && string.Equals(b1.PartPath, partB, StringComparison.OrdinalIgnoreCase)
                   && string.Equals(b1.Transform, baselineByName[plan.B1].Transform, StringComparison.Ordinal);
        var a1NotOld = snapshot.All(item =>
            !string.Equals(item.OccurrenceName, plan.A1, StringComparison.Ordinal)
            || !string.Equals(item.PartPath, partA, StringComparison.OrdinalIgnoreCase));
        var count = snapshot.Count == 4;
        return new ChangeSetEvidence(a1Replaced, snapshot.Count, a2Ok, b1Ok, c1Removed, d1Present, count,
            a1NotOld, a1Replaced && a2Ok && b1Ok && c1Removed && d1Present && count && a1NotOld);
    }

    private static bool CreateAssembly(
        ISldWorks solidWorks,
        string template,
        string assemblyPath,
        string partA,
        string partB,
        string partC,
        RuntimeReport report)
    {
        var document = solidWorks.NewDocument(template, 0, 0, 0) as ModelDoc2;
        if (document is null || document.GetType() != (int)swDocumentTypes_e.swDocASSEMBLY
            || document is not AssemblyDoc assembly)
        {
            report.Status = "Failed";
            report.Reason = "NewDocument did not create an assembly.";
            return false;
        }

        var activateErrors = 0;
        solidWorks.ActivateDoc3(document.GetTitle(), false, 0, ref activateErrors);
        var openedPartTitles = new List<string>();
        foreach (var part in new[] { partA, partB, partC }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var openErrors = 0;
            var openWarnings = 0;
            var partDocument = solidWorks.OpenDoc6(
                part, (int)swDocumentTypes_e.swDocPART, (int)swOpenDocOptions_e.swOpenDocOptions_Silent,
                string.Empty, ref openErrors, ref openWarnings);
            if (partDocument is not ModelDoc2 partModel)
            {
                report.Status = "Failed";
                report.Reason = "A fixture part could not be opened: " + Path.GetFileName(part);
                return false;
            }

            openedPartTitles.Add(partModel.GetTitle());
        }

        activateErrors = 0;
        solidWorks.ActivateDoc3(document.GetTitle(), false, 0, ref activateErrors);
        var index = 0;
        foreach (var part in new[] { partA, partA, partB, partC })
        {
            var component = assembly.AddComponent5(
                part, (int)swAddComponentConfigOptions_e.swAddComponentConfigOptions_CurrentSelectedConfig,
                string.Empty, false, string.Empty, 0, 0, 0);
            if (component is null)
            {
                report.Status = "Failed";
                report.Reason = "AddComponent5 returned null at insertion " +
                                index.ToString(CultureInfo.InvariantCulture) + ".";
                return false;
            }

            index++;
        }

        var errors = 0;
        var warnings = 0;
        var saved = document.Extension.SaveAs3(
            assemblyPath, (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
            (int)swSaveAsOptions_e.swSaveAsOptions_Silent, null, null, ref errors, ref warnings);
        solidWorks.CloseDoc(document.GetTitle());
        foreach (var title in openedPartTitles)
            solidWorks.CloseDoc(title);
        if (!saved || !File.Exists(assemblyPath))
        {
            report.Status = "Failed";
            report.Reason = "The fixture assembly could not be saved.";
            return false;
        }

        return true;
    }

    private static string Prepare(BridgePreparedGeometryArtifactStore store, string stepPath, string id)
    {
        var hash = Sha256(File.ReadAllBytes(stepPath));
        var artifact = new StepGeometryPreparationPipeline(store).Prepare(
            new BridgePreparationTask(id, hash, "geometry", "runtime", true, hash, stepPath));
        if (artifact.Status != BridgePreparationStatus.Prepared)
            throw new InvalidOperationException("Preparation failed: " + artifact.Diagnostic);
        return artifact.ArtifactId;
    }

    private static string WriteFixture(string directory, string name, double scale)
    {
        var path = Path.Combine(directory, name);
        File.WriteAllText(path, TetrahedronStep.Build(scale), new UTF8Encoding(false));
        return path;
    }

    private static string Fingerprint(BridgeOccurrenceSnapshot occurrence) =>
        occurrence.SolidBodyCount.ToString(CultureInfo.InvariantCulture) + "|" + occurrence.BoundingBox;

    private static string GeometryFingerprint(int solid, string box) =>
        solid.ToString(CultureInfo.InvariantCulture) + "|" + box;

    private static int Fail(RuntimeReport report, string workspace, string status, string reason, int exitCode)
    {
        report.Status = status;
        report.Reason = reason;
        return Save(report, workspace, exitCode);
    }

    private static int Save(RuntimeReport report, string workspace, int exitCode)
    {
        report.Status ??= exitCode == 0 ? "Passed" : "Failed";
        if (report.Status == "Passed" && string.IsNullOrWhiteSpace(report.Reason))
            report.Reason = "All Stage B checks passed.";
        var path = Path.Combine(workspace, "bridge-086-runtime-result.json");
        File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
        }));
        Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
        }));
        Console.WriteLine("result=" + path);
        return exitCode;
    }

    private static void Cleanup(string workspace)
    {
        foreach (var file in Directory.EnumerateFiles(workspace))
        {
            var name = Path.GetFileName(file);
            if (name.StartsWith("bridge-086-", StringComparison.Ordinal))
                continue;
            File.Delete(file);
        }

        foreach (var directory in Directory.EnumerateDirectories(workspace))
            Directory.Delete(directory, recursive: true);
    }

    private static string Sha256(byte[] content) =>
        Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

    private sealed record ChangeSetPlan(
        IReadOnlyList<BridgeChangeSetOperation> Operations,
        string A1,
        string A2,
        string B1,
        string C1,
        string D1,
        string DTransform);

    internal sealed record ChangeSetEvidence(
        bool A1ReferencesNew,
        int Count,
        bool A2Unchanged,
        bool B1Unchanged,
        bool C1Removed,
        bool D1Present,
        bool CountMatches,
        bool A1OldReferenceRemoved,
        bool AllPassed);

    internal sealed class RuntimeReport
    {
        public string? Status { get; set; }
        public string? Reason { get; set; }
        public string? SolidWorksVersion { get; set; }
        public string Workspace { get; set; } = string.Empty;
        public FixtureHashes? FixtureSha { get; set; }
        public List<ImportEvidence> Imports { get; } = new();
        public IReadOnlyList<BridgeOccurrenceSnapshot>? Baseline { get; set; }
        public OperationEvidence[]? Operations { get; set; }
        public BridgeChangeSetResult? ChangeSet { get; set; }
        public IReadOnlyList<BridgeChangeSetJournalEntry>? Journal { get; set; }
        public IReadOnlyList<BridgeOccurrenceSnapshot>? After { get; set; }
        public ChangeSetEvidence? ChangeSetEvidence { get; set; }
        public string? RepeatStatus { get; set; }
        public BridgeChangeSetResult? Recovery { get; set; }
        public IReadOnlyList<BridgeOccurrenceSnapshot>? RecoveryAfter { get; set; }
        public ChangeSetEvidence? RecoveryEvidence { get; set; }
        public int OpenDocumentsAfter { get; set; }
        public string? Cleanup { get; set; }
    }

    internal sealed record FixtureHashes(string A, string B, string C, string A2, string D);

    internal sealed record ImportEvidence(string Artifact, string Status, string Reason);

    internal sealed record OperationEvidence(
        string OperationId,
        string Type,
        string ComponentId,
        int BodyOrdinal,
        string? PreviousPartPath,
        string? NewPartPath,
        string? ExpectedGeometryFingerprint,
        string? ExpectedTransform,
        string? OccurrenceName);
}
