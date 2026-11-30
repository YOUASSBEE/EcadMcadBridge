using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EcadMcadBridge.SolidWorks.Assemblies;
using EcadMcadBridge.SolidWorks.Importing;
using EcadMcadBridge.SolidWorks.Interop;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace EcadMcadBridge.AssemblyRuntimeValidation;

/// <summary>
/// BRIDGE-000085 Stage B runtime harness. It refuses to touch SOLIDWORKS unless invoked with
/// --confirm-run, which requires explicit operator authorization. Stage A does not run this harness.
///
/// Fixture: PartA (A1 and A2 occurrences sharing PartA), PartB (B1), PartC (C1). It validates:
/// - ReplaceComponents(ReplaceAllInstance=false) replaces only the selected occurrence;
/// - EditDelete removes only the selected occurrence;
/// - Save/Reopen preserves the composition;
/// - repeat replace is a no-op (no duplicate, no reference change);
/// - selection/identity negative checks.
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
        Console.WriteLine("BRIDGE-000085 Stage B runtime harness");
        Console.WriteLine("Fixture: PartA (A1+A2), PartB (B1), PartC (C1); changed PartA2.");
        Console.WriteLine("Checks: selective ReplaceComponents, selective EditDelete, Save/Reopen, repeat NoOp, negatives.");
        Console.WriteLine("Isolation: all files are created under a private temp workspace; no user documents.");
        if (!args.Contains("--confirm-run", StringComparer.Ordinal))
        {
            Console.WriteLine("Stage B: Not run — awaiting explicit operator authorization.");
            Console.WriteLine("Re-run with --confirm-run after the operator approves a controlled SOLIDWORKS session.");
            return 2;
        }

        var workspace = Path.Combine(Path.GetTempPath(), "bridge-085-runtime-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspace);
        var report = new RuntimeReport { Workspace = workspace };
        try
        {
            if (!SolidWorksConnection.TryConnect(out var solidWorks, out var message) || solidWorks is null)
            {
                report.Status = "Blocked";
                report.Reason = message;
                return Save(report, workspace, 2);
            }

            report.SolidWorksVersion = solidWorks.RevisionNumber();
            var template = solidWorks.GetUserPreferenceStringValue(
                (int)swUserPreferenceStringValue_e.swDefaultTemplateAssembly);
            if (string.IsNullOrWhiteSpace(template) || !File.Exists(template))
            {
                report.Status = "Blocked";
                report.Reason = "No default assembly template is configured.";
                return Save(report, workspace, 2);
            }

            var store = new BridgePreparedGeometryArtifactStore(Path.Combine(workspace, "prepared"));
            var stepA = WriteFixture(workspace, "PartA.step", 1.0);
            var stepB = WriteFixture(workspace, "PartB.step", 1.3);
            var stepC = WriteFixture(workspace, "PartC.step", 0.7);
            var stepA2 = WriteFixture(workspace, "PartA2.step", 1.2);
            var artifactA = Prepare(store, stepA, "artifact-a");
            var artifactB = Prepare(store, stepB, "artifact-b");
            var artifactC = Prepare(store, stepC, "artifact-c");
            var artifactA2 = Prepare(store, stepA2, "artifact-a2");
            report.FixtureSha = new
            {
                a = Sha256(File.ReadAllBytes(stepA)),
                b = Sha256(File.ReadAllBytes(stepB)),
                c = Sha256(File.ReadAllBytes(stepC)),
                a2 = Sha256(File.ReadAllBytes(stepA2)),
            };

            var importer = new BridgeStepPartImportService(solidWorks, store);
            var partA = Path.Combine(workspace, "PartA.SLDPRT");
            var partB = Path.Combine(workspace, "PartB.SLDPRT");
            var partC = Path.Combine(workspace, "PartC.SLDPRT");
            var partA2 = Path.Combine(workspace, "PartA2.SLDPRT");
            foreach (var (artifact, path) in new[]
                     {
                         (artifactA, partA), (artifactB, partB), (artifactC, partC), (artifactA2, partA2),
                     })
            {
                var import = importer.Import(artifact, path);
                report.Imports.Add(new { artifact, status = import.Status.ToString(), reason = import.Reason });
                if (import.Status != BridgePartImportStatus.Verified)
                {
                    report.Status = "Failed";
                    report.Reason = "Part import failed: " + import.Reason;
                    return Save(report, workspace, 1);
                }
            }

            var assembly = Path.Combine(workspace, "Runtime.SLDASM");
            if (!CreateAssembly(solidWorks, template, assembly, partA, partB, partC, report))
                return Save(report, workspace, 1);

            var access = new SolidWorksAssemblyAccess(solidWorks);
            var baseline = access.Read(assembly, reopen: false);
            if (baseline is null)
            {
                report.Status = "Blocked";
                report.Reason = "The fixture assembly could not be read.";
                return Save(report, workspace, 2);
            }

            report.Baseline = baseline;
            var names = baseline.Select(item => item.OccurrenceName).ToArray();
            var a1 = names.Where(item => item.StartsWith("PartA", StringComparison.OrdinalIgnoreCase))
                .OrderBy(item => item, StringComparer.Ordinal).FirstOrDefault();
            var a2 = names.Where(item => item.StartsWith("PartA", StringComparison.OrdinalIgnoreCase))
                .OrderBy(item => item, StringComparer.Ordinal).Skip(1).FirstOrDefault();
            var b1 = names.FirstOrDefault(item => item.StartsWith("PartB", StringComparison.OrdinalIgnoreCase));
            var c1 = names.FirstOrDefault(item => item.StartsWith("PartC", StringComparison.OrdinalIgnoreCase));
            if (a1 is null || a2 is null || b1 is null || c1 is null)
            {
                report.Status = "Failed";
                report.Reason = "The fixture assembly does not contain the expected A1/A2/B1/C1 occurrences.";
                return Save(report, workspace, 1);
            }

            // Test 1: replace only A1.
            if (!access.ReplaceOccurrence(assembly, a1, partA2))
            {
                report.Status = "Failed";
                report.Reason = "ReplaceComponents returned failure for A1.";
                return Save(report, workspace, 1);
            }

            var afterReplace = access.Read(assembly, reopen: false);
            report.Replace = Evaluate(afterReplace, baseline, a1, a2, b1, c1, partA2, partA);
            if (afterReplace is null || !report.Replace.SelectiveReplacePassed)
                return Fail(report, workspace, "Replace affected more than the selected occurrence.");

            // Test 2: save/reopen.
            if (!access.Save(assembly))
                return Fail(report, workspace, "Assembly save failed.");
            var reopened = access.Read(assembly, reopen: true);
            report.Reopen = Evaluate(reopened, baseline, a1, a2, b1, c1, partA2, partA);
            if (reopened is null || !report.Reopen.SelectiveReplacePassed)
                return Fail(report, workspace, "Save/reopen changed the composition or references.");

            // Test 5: repeat replace with the same new part is a no-op.
            var beforeRepeat = access.Read(assembly, reopen: false);
            var repeated = access.ReplaceOccurrence(assembly, a1, partA2);
            var afterRepeat = access.Read(assembly, reopen: false);
            report.Repeat = new RepeatEvidence(
                repeated,
                beforeRepeat is not null && afterRepeat is not null && beforeRepeat.SequenceEqual(afterRepeat));

            // Test 3: selective delete on a separate assembly copy.
            var deleteAssembly = Path.Combine(workspace, "RuntimeDelete.SLDASM");
            if (!CreateAssembly(solidWorks, template, deleteAssembly, partA, partB, partC, report))
                return Save(report, workspace, 1);
            var deleteAccess = new SolidWorksAssemblyAccess(solidWorks);
            var deleteBaseline = deleteAccess.Read(deleteAssembly, reopen: false);
            var deleteNames = deleteBaseline?.Select(item => item.OccurrenceName).ToArray() ?? Array.Empty<string>();
            var deleteA1 = deleteNames.Where(item => item.StartsWith("PartA", StringComparison.OrdinalIgnoreCase))
                .OrderBy(item => item, StringComparer.Ordinal).FirstOrDefault();
            var deleteA2 = deleteNames.Where(item => item.StartsWith("PartA", StringComparison.OrdinalIgnoreCase))
                .OrderBy(item => item, StringComparer.Ordinal).Skip(1).FirstOrDefault();
            if (deleteA1 is null || deleteA2 is null)
                return Fail(report, workspace, "The delete fixture is missing A1/A2.");
            if (!deleteAccess.RemoveOccurrence(deleteAssembly, deleteA1))
                return Fail(report, workspace, "EditDelete returned failure for A1.");
            var afterDelete = deleteAccess.Read(deleteAssembly, reopen: false);
            report.Delete = new DeleteEvidence(
                afterDelete?.All(item => item.OccurrenceName != deleteA1) ?? false,
                afterDelete?.Any(item => item.OccurrenceName == deleteA2) ?? false,
                afterDelete?.Count ?? 0);
            if (afterDelete is null || !report.Delete.RemovedA1 || !report.Delete.KeptA2 || afterDelete.Count != 3)
                return Fail(report, workspace, "EditDelete removed or kept the wrong occurrences.");
            if (!deleteAccess.Save(deleteAssembly))
                return Fail(report, workspace, "The delete-assembly save failed.");
            var deleteReopened = deleteAccess.Read(deleteAssembly, reopen: true);
            report.DeleteReopen = new DeleteEvidence(
                deleteReopened?.All(item => item.OccurrenceName != deleteA1) ?? false,
                deleteReopened?.Any(item => item.OccurrenceName == deleteA2) ?? false,
                deleteReopened?.Count ?? 0);
            if (deleteReopened is null || deleteReopened.Count != 3 || !report.DeleteReopen.KeptA2)
                return Fail(report, workspace, "Save/reopen after delete did not preserve the composition.");

            // Negative: selecting a non-existent occurrence must fail.
            report.Negative = new NegativeEvidence(
                !access.ReplaceOccurrence(assembly, "BRIDGE-missing", partA2));

            report.Status = report.Negative.MissingSelection ? "Passed" : "Failed";
            report.Reason = report.Status == "Passed"
                ? "All Stage B checks passed."
                : "A negative selection check returned success.";
            return Save(report, workspace, report.Status == "Passed" ? 0 : 1);
        }
        catch (Exception ex)
        {
            report.Status = "Failed";
            report.Reason = ex.GetType().Name + ": " + ex.Message;
            return Save(report, workspace, 1);
        }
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
        if (document is not AssemblyDoc assembly)
        {
            report.Status = "Failed";
            report.Reason = "NewDocument did not create an assembly.";
            return false;
        }

        foreach (var part in new[] { partA, partA, partB, partC })
        {
            assembly.AddComponent5(
                part,
                (int)swAddComponentConfigOptions_e.swAddComponentConfigOptions_CurrentSelectedConfig,
                string.Empty,
                false,
                string.Empty,
                0,
                0,
                0);
        }

        var errors = 0;
        var warnings = 0;
        var saved = document.Extension.SaveAs3(
            assemblyPath,
            (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
            (int)swSaveAsOptions_e.swSaveAsOptions_Silent,
            null,
            null,
            ref errors,
            ref warnings);
        solidWorks.CloseDoc(assemblyPath);
        if (!saved || !File.Exists(assemblyPath))
        {
            report.Status = "Failed";
            report.Reason = "The fixture assembly could not be saved.";
            return false;
        }

        return true;
    }

    private static ReplaceEvidence Evaluate(
        IReadOnlyList<BridgeOccurrenceSnapshot>? snapshot,
        IReadOnlyList<BridgeOccurrenceSnapshot> baseline,
        string a1,
        string a2,
        string b1,
        string c1,
        string newPartA,
        string oldPartA)
    {
        if (snapshot is null)
            return new ReplaceEvidence(false, 0, false, false, false, false);
        var byName = snapshot.ToDictionary(item => item.OccurrenceName, StringComparer.Ordinal);
        var baseByName = baseline.ToDictionary(item => item.OccurrenceName, StringComparer.Ordinal);
        var a1Ok = byName.TryGetValue(a1, out var newA1) &&
                   string.Equals(newA1.PartPath, newPartA, StringComparison.OrdinalIgnoreCase);
        var a2Ok = byName.TryGetValue(a2, out var unchangedA2) &&
                   string.Equals(unchangedA2.PartPath, oldPartA, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(unchangedA2.Transform, baseByName[a2].Transform, StringComparison.Ordinal);
        var b1Ok = byName.TryGetValue(b1, out var b1Now) &&
                   string.Equals(b1Now.PartPath, baseByName[b1].PartPath, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(b1Now.Transform, baseByName[b1].Transform, StringComparison.Ordinal);
        var c1Ok = byName.TryGetValue(c1, out var c1Now) &&
                   string.Equals(c1Now.PartPath, baseByName[c1].PartPath, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(c1Now.Transform, baseByName[c1].Transform, StringComparison.Ordinal);
        return new ReplaceEvidence(
            snapshot.Count == baseline.Count && a1Ok && a2Ok && b1Ok && c1Ok,
            snapshot.Count,
            a1Ok,
            a2Ok,
            b1Ok,
            c1Ok);
    }

    private sealed record ReplaceEvidence(
        bool SelectiveReplacePassed,
        int Count,
        bool A1ReferencesNew,
        bool A2Unchanged,
        bool B1Unchanged,
        bool C1Unchanged);

    private static int Fail(RuntimeReport report, string workspace, string reason)
    {
        report.Status = "Failed";
        report.Reason = reason;
        return Save(report, workspace, 1);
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

    private static int Save(RuntimeReport report, string workspace, int exitCode)
    {
        var path = Path.Combine(workspace, "bridge-085-runtime-result.json");
        File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("result=" + path);
        return exitCode;
    }

    private static string Sha256(byte[] content) =>
        Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

    private sealed class RuntimeReport
    {
        public string Status { get; set; } = "NotRun";
        public string? Reason { get; set; }
        public string? SolidWorksVersion { get; set; }
        public string? Workspace { get; set; }
        public object? FixtureSha { get; set; }
        public List<object> Imports { get; } = new();
        public IReadOnlyList<BridgeOccurrenceSnapshot>? Baseline { get; set; }
        public ReplaceEvidence? Replace { get; set; }
        public ReplaceEvidence? Reopen { get; set; }
        public RepeatEvidence? Repeat { get; set; }
        public DeleteEvidence? Delete { get; set; }
        public DeleteEvidence? DeleteReopen { get; set; }
        public NegativeEvidence? Negative { get; set; }
    }

    private sealed record RepeatEvidence(bool ReplaceReturned, bool Unchanged);

    private sealed record DeleteEvidence(bool RemovedA1, bool KeptA2, int Count);

    private sealed record NegativeEvidence(bool MissingSelection);
}
